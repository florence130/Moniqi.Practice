#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Multiplayer;

public sealed partial class MultiplayerManager
{
    private sealed class HostedResurrection(MultiplayerManager manager, ResurrectionOfferMessage message,
        SimNetworkPuppet target, Func<float> remaining, Action<bool> decide) : IDisposable
    {
        internal readonly ResurrectionOfferMessage Message = message;
        internal readonly SimNetworkPuppet Target = target;
        internal readonly long Death = target.LifeRevision;
        internal readonly Func<float> Remaining = remaining;
        internal readonly Action<bool> Decide = decide;
        public void Dispose() => manager.CloseResurrection(this, null);
    }

    private sealed class LocalResurrection
    {
        internal readonly ResurrectionOfferMessage Message;
        internal readonly SimPlayer Player;
        internal readonly long Death;
        internal readonly Func<float> Remaining;
        internal readonly ResurrectionPrompt Prompt;
        internal int Choice;

        internal LocalResurrection(ResurrectionOfferMessage message, SimPlayer player, Func<float> remaining)
        {
            Message = message;
            Player = player;
            Death = player.LifeRevision;
            Remaining = remaining;
            Prompt = new ResurrectionPrompt(NetGuard.Clean(message.Caster), NetGuard.Clean(message.Spell),
                remaining, accepted => Interlocked.CompareExchange(ref Choice, accepted ? 1 : -1, 0));
        }
    }

    private readonly Dictionary<Guid, HostedResurrection> hostedResurrections = [];
    private readonly HashSet<Guid> resurrectionIds = [];
    private LocalResurrection? localResurrection;

    private bool ResurrectionLink(Guid pull) => pull != Guid.Empty && pull == Session.PullId && Session.Started &&
        running && stream != null && IsConnected && !IsReconnecting;

    private bool CanOfferResurrection(Guid owner, PartyRole role, Guid pull, SimNetworkPuppet target) =>
        IsHost && hostScenarioStarted && ResurrectionLink(pull) && owner != Guid.Empty && owner != MyPeerId &&
        Session.RoleOf(owner) == role && peerConnectionIds.ContainsKey(owner) && !deferredLeaveMs.ContainsKey(owner) &&
        !IsPeerStale(owner) && target.Role == role && target.IsActive && target.Dead &&
        Plugin.Game.World.Map.IsInInstance && ReferenceEquals(Plugin.Game.World.Party.Get(role), target);

    internal IDisposable? OfferResurrection(SimNetworkPuppet target, Guid id, string caster, string spell,
        Func<float> remaining, Action<bool> decide)
    {
        var pull = Session.PullId;
        if (id == Guid.Empty || !Session.ClaimedBy.TryGetValue(target.Role, out var owner) ||
            hostedResurrections.ContainsKey(owner) || !CanOfferResurrection(owner, target.Role, pull, target)) return null;
        var seconds = NetGuard.Clamp(remaining(), 0, CombatResurrectionRules.Embedded.Data.OfferSeconds);
        if (seconds <= 0 || !resurrectionIds.Add(id)) return null;
        var message = new ResurrectionOfferMessage(owner, target.Role, pull, id, NetGuard.Clean(caster), NetGuard.Clean(spell), seconds);
        var offer = new HostedResurrection(this, message, target, remaining, decide);
        hostedResurrections.Add(owner, offer);
        // Deliver pending death mode and HP before the invitation on the same ordered stream.
        FlushPackets(force: true);
        _ = Send(message);
        return offer;
    }

    private bool StillOffered(HostedResurrection offer)
    {
        var m = offer.Message;
        return CanOfferResurrection(m.Owner, m.Role, m.Pull, offer.Target) && offer.Target.LifeRevision == offer.Death &&
            offer.Remaining() is > 0 and < float.PositiveInfinity;
    }

    private void ReceiveResurrectionReply(ClaimRoleMessage reply)
    {
        if (reply.Seq <= 0 || reply.AcceptResurrection is not bool accepted || reply.SeatAi != null ||
            reply.SeatAiRequest != Guid.Empty || !hostedResurrections.TryGetValue(reply.PeerId, out var offer)) return;
        var m = offer.Message;
        if (reply.ResurrectionId != m.Id || reply.Pull != m.Pull || reply.Role != m.Role || !StillOffered(offer)) return;
        CloseResurrection(offer, accepted);
    }

    // Detach before notifying combat. Disposing an accepted prompt during the rise delay is a no-op.
    private void CloseResurrection(HostedResurrection offer, bool? choice)
    {
        var m = offer.Message;
        if (!ReferenceEquals(hostedResurrections.GetValueOrDefault(m.Owner), offer)) return;
        hostedResurrections.Remove(m.Owner);
        if (choice is bool accepted) offer.Decide(accepted);
        else if (stream != null && m.Pull == Session.PullId)
            _ = Send(m with { Seconds = 0 });
    }

    private void DropResurrectionOffer(Guid owner)
    {
        if (!hostedResurrections.TryGetValue(owner, out var offer)) return;
        offer.Dispose();
        offer.Decide(false);
    }

    private SimPlayer? ResurrectionRecipient(ResurrectionOfferMessage message) =>
        message.Owner == MyPeerId && ResurrectionLink(message.Pull) && PeerInRun && peerRunStarted &&
        !peerRunStartPending && !IsHostStale && MyClaimedRole == message.Role &&
        Plugin.Game.World.Party.Player is { } player && player.Role == message.Role &&
        replay?.IsResurrectionTarget(player) == true ? player : null;

    private void ReceiveResurrectionOffer(ResurrectionOfferMessage message)
    {
        if (message.Seq <= 0 || message.Owner != MyPeerId || message.Pull != Session.PullId || message.Id == Guid.Empty) return;
        if (message.Seconds == 0)
        {
            if (localResurrection?.Message is { } m && m.Id == message.Id && m.Pull == message.Pull && m.Role == message.Role)
                CloseLocalResurrection();
            return;
        }
        if (ResurrectionRecipient(message) is not { } player || !float.IsFinite(message.Seconds) || message.Seconds < 0 ||
            message.Seconds > CombatResurrectionRules.Embedded.Data.OfferSeconds || !resurrectionIds.Add(message.Id)) return;
        CloseLocalResurrection();
        var clock = Plugin.Game.World.Events;
        var expires = clock.Elapsed + message.Seconds;
        localResurrection = new LocalResurrection(message, player, () => expires - clock.Elapsed);
    }

    private void CloseLocalResurrection()
    {
        localResurrection?.Prompt.Dispose();
        localResurrection = null;
    }

    private void TickResurrectionOffers()
    {
        if (hostedResurrections.Count != 0)
            foreach (var offer in hostedResurrections.Values.ToArray())
                if (!StillOffered(offer)) DropResurrectionOffer(offer.Message.Owner);

        if (localResurrection is not { } local) return;
        var m = local.Message;
        if (!ReferenceEquals(ResurrectionRecipient(m), local.Player) || local.Player.LifeRevision != local.Death || local.Remaining() <= 0)
        {
            CloseLocalResurrection();
            return;
        }
        var choice = Volatile.Read(ref local.Choice);
        if (choice == 0) return;
        CloseLocalResurrection();
        if (choice > 0)
        {
            var events = Plugin.Game.World.Events;
            ResurrectionPresentation.BeginFade(local.Player, () => events.Elapsed,
                events.Elapsed + CombatResurrectionRules.Embedded.Data.RiseSeconds, () => ResurrectionLink(m.Pull));
        }
        _ = Send(new ClaimRoleMessage(MyPeerId, m.Role) { Pull = m.Pull, ResurrectionId = m.Id, AcceptResurrection = choice > 0 });
    }

    private void ClearResurrectionOffers(bool endPull = false)
    {
        foreach (var owner in hostedResurrections.Keys.ToArray()) DropResurrectionOffer(owner);
        CloseLocalResurrection();
        replay?.ClearResurrectionProtection();
        if (endPull) resurrectionIds.Clear();
    }
}
