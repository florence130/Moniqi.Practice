using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;

namespace AnoMech.Multiplayer;

public sealed partial class MultiplayerManager
{
    private bool HandlePeerDamageLimitBreak(ActedMessage acted, SimCharacter member, PartyRole seat, SimEnemy? target)
    {
        if (!LimitBreakHandler.IsDamageLimitBreak(acted.ActionId)) return false;
        if (Plugin.Game.World.Party.LimitBreakEncounter != null)
        {
            DispatchPeerDamageLimitBreak(member, seat, acted, target);
            return true;
        }
        // A meteor cast cannot hit the returning boss after the original window closes.
        return peerButtons.GetValueOrDefault(member)?.DamageLimitBreak?.Cast.Matches(acted) == true;
    }

    private void ResolvePeerLimitBreak(ActedMessage acted, SimCharacter caster, SimCharacter? target)
    {
        var world = Plugin.Game.World;
        var party = world.Party;
        if (party.LimitBreak.FilledBars <= 0 ||
            caster is not SimNetworkPuppet && !DelegatedSeat(acted.PeerId) && !UsesLiveSeat(acted.PeerId))
        {
            party.LimitBreak.Spend();
            return;
        }

        // Only the host owns the shared gauge. Each peer has already emptied its local display.
        var id = acted.ActionId;
        LimitBreakHandler.Resolve(party, caster, id);
        if (TankLimitBreak.Actions.TryGetValue(id, out var effect))
        {
            foreach (var member in party.ActiveMembers()) Grant(member);
            if (world.Numbers?.LimitBreakAlly is { } ally) Grant(ally);
            return;
        }
        if (LimitBreakHandler.IsMeleeThree(id) && target is SimEnemy enemy &&
            world.Numbers?.MeleeLimitBreakDamage(caster, enemy, id) is { } calibrated)
            enemy.ApplyDamage(calibrated, id, "Limit Break", caster);
        else
            LimitBreakHandler.ApplyFallbackLimitBreakEffect(world, party, caster, id, target?.GameObjectId.Id ?? 0);

        void Grant(SimCharacter recipient)
        {
            if (Vector3.Distance(caster.Position, recipient.Position) <= 30f + recipient.HitboxRadius)
                recipient.AddStatus(effect.Status, effect.Duration, sourceObject: caster.GameObjectId);
        }
    }

    // The host keeps the accepted target or point and gauge revision and confirms one release through
    // the encounter's own area, gauge and delayed damage handler.
    private void DispatchPeerDamageLimitBreak(SimCharacter member, PartyRole seat, ActedMessage acted, SimEnemy? target)
    {
        var world = Plugin.Game.World;
        var party = world.Party;
        if (acted.Input == 0 || acted.Pull != Session.PullId || acted.Pull == Guid.Empty) return;
        var buttons = peerButtons.GetValueOrDefault(member);
        if (acted.Step == PlayerActionStep.CastStarted)
        {
            var ground = LimitBreakHandler.IsCasterDamage(acted.ActionId);
            var aimed = ground || target == null ? null : ActionActorSnapshot.Capture(target);
            if ((ground ? acted.Ground == null : aimed == null || acted.Ground != null) ||
                !LimitBreakHandler.CanUse(party, member, acted.ActionId) ||
                Natives.Data.Action(acted.ActionId) is not { CastSeconds: > 0 } row ||
                ActionActorSnapshot.Capture(member) is not { } source) return;
            if (buttons == null || buttons.Owner != acted.PeerId || buttons.Pull != acted.Pull)
                peerButtons[member] = buttons = new(acted.PeerId, acted.Pull);
            buttons.DamageLimitBreak = (PeerCast.Start(world, acted, row.CastSeconds), source, party.LimitBreak.CastRevision,
                aimed, aimed == null ? null : target!.TargetabilityRevision);
            ShowAction(seat, acted.Step, acted.ActionId, ground ? null : HostObjectOf(acted.Target), row.CastSeconds, acted.Ground);
            return;
        }
        if (buttons?.DamageLimitBreak is not { } pending || !pending.Cast.Matches(acted)) return;
        buttons.DamageLimitBreak = null;
        if (!pending.Cast.IsCurrent(world) || !pending.Source.IsCurrent ||
            pending.GaugeRevision != party.LimitBreak.CastRevision) return;
        if (acted.Step == PlayerActionStep.Interrupted)
            ShowAction(seat, acted.Step, acted.ActionId, null, 0);
        else if (pending.Target is { IsCurrent: true } original && ReferenceEquals(original.Actor, target) &&
            target != null && target.TargetabilityRevision == pending.Window)
            party.ReleasePeerTargetLimitBreak(member, target, acted.ActionId, acted.Input);
        else if (pending.Target == null)
            party.ReleasePeerGroundLimitBreak(member, PeerButton(pending.Cast.Request) with { Step = PlayerActionStep.Resolved });
    }
}
