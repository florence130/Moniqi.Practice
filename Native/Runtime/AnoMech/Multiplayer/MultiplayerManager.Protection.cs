using System;
using System.Collections.Generic;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Multiplayer;

public sealed partial class MultiplayerManager
{
    private sealed record ProtectionWindow(Guid Lease, long Life, SimStatus Status, bool Triggered);
    private readonly Dictionary<SimCharacter, ProtectionWindow> roomProtection = [];
    private readonly HashSet<Guid> protectionLeases = [];
    private readonly List<RoomProtectionEvent> pendingProtection = [];
    private readonly HashSet<(Guid Lease, Guid Execution)> receivedProtection = [];

    private void ResetRoomProtection()
    {
        roomProtection.Clear();
        protectionLeases.Clear();
        pendingProtection.Clear();
        receivedProtection.Clear();
    }

    private void ReportRoomDeathExpiry(CombatEffectLeaseIdentity identity)
    {
        if (!PeerOwnsLocalCombat || !peerRunStarted || Session.PullId == Guid.Empty ||
            Plugin.Game.Player is not { } player || player.Role != MyClaimedRole ||
            player.EntityId != identity.EntityId || player.GameObjectId.Id != identity.GameObjectId) return;
        var address = PacketActor.Seat(player.Role);
        _ = Send(new PeerStatusResultMessage(MyPeerId, Session.PullId,
        [
            new(address, address, CombatDeathProtectionRule.Embedded.WalkingStatus, 0, 0, false, false)
            {
                SourceLife = player.LifeRevision, TargetLife = player.LifeRevision,
                ProtectionLease = identity.LeaseId, ProtectionFailed = true
            }
        ]));
    }

    private void ApplyRoomProtection(SimCharacter actor, PeerStatusResultEntry change, CombatDeathProtectionRule rule)
    {
        if (actor.Proxy is not { } proxy || CombatJobCatalog.Find(proxy.ClassJob)?.Key != rule.Job ||
            change.ProtectionLease is not { } lease || lease == Guid.Empty) return;
        roomProtection.TryGetValue(actor, out var prior);
        var same = prior != null && prior.Lease == lease && prior.Life == actor.LifeRevision;
        if (!change.Active)
        {
            if (!same || prior!.Status.StatusId != change.StatusId) return;
            if (change.ProtectionFailed && (!prior.Triggered || change.StatusId != rule.WalkingStatus)) return;
            roomProtection.Remove(actor);
            if (prior.Status.IsActive) prior.Status.Despawn();
            if (change.ProtectionFailed)
                actor.ApplyDamage(actor.Health, rule.ActionId, "Walking Dead expired before its confirmed recovery threshold.");
            return;
        }
        if (change.Hidden || change.ProtectionFailed || change.RemainingTime is <= 0 or > 60) return;
        var initial = change.StatusId == rule.LivingStatus;
        if (initial)
        {
            if (prior is { Status.IsActive: true } && prior.Life == actor.LifeRevision || !protectionLeases.Add(lease)) return;
        }
        else
        {
            if (!same || !prior!.Triggered ||
                change.StatusId == rule.WalkingStatus && prior.Status.StatusId != rule.LivingStatus ||
                change.StatusId == rule.RebirthStatus && prior.Status.StatusId != rule.WalkingStatus) return;
            if (prior.Status.IsActive) prior.Status.Despawn();
        }
        if (actor.GrantFrom(change.StatusId, change.RemainingTime, change.Stacks, actor.GameObjectId) is not { } status) return;
        status.RoomProviderLife = actor.LifeRevision;
        status.ProtectionLease = lease;
        roomProtection[actor] = new(lease, actor.LifeRevision, status, !initial);
        if (rule.CapHealthAtHalf) actor.ApplySuperbolideCost();
    }

    // This is the post-shield hit that actually stopped at 1 HP. Record it
    // even at 1 HP, where there is no damage delta to drive ordinary reactions.
    private void RecordRoomFloor(SimCharacter actor, PartyRole role, CombatConfirmedIncomingDamage hit)
    {
        if (hit.HealthAfter != 1 || hit.NominalHealthDamage < hit.HealthBefore ||
            !roomProtection.TryGetValue(actor, out var window) || window.Life != actor.LifeRevision ||
            window.Triggered || !window.Status.IsActive || window.Status.StatusId != CombatDeathProtectionRule.Embedded.LivingStatus)
            return;
        roomProtection[actor] = window with { Triggered = true };
        pendingProtection.Add(new(window.Lease, hit.ExecutionId, role, window.Life, hit.ActionId, hit.GlobalSequence,
            hit.HealthBefore, hit.HealthAfter, hit.MaxHealth, hit.NominalHealthDamage));
    }

    private void OnRoomHealing(CombatConfirmedHealing healing)
    {
        if (!IsHost || !running || roomProtection.Count == 0) return;
        var party = Plugin.Game.World.Party;
        foreach (var (role, provider) in party.FilledSlots())
        {
            if (provider.GameObjectId.Id != healing.Source.GameObjectId) continue;
            foreach (var actor in roomProtection.Keys)
                if (actor.GameObjectId.Id == healing.Target.GameObjectId)
                    RecordRoomRecovery(actor, role, healing.ExecutionId, healing.ActionId, healing.HealthBefore,
                        healing.HealthAfter, healing.Nominal, healing.FullRestoreMaximum);
            return;
        }
    }

    private void RecordRoomRecovery(SimCharacter target, PartyRole healer, Guid execution, uint action,
        uint before, uint after, uint nominal, uint fullRestore)
    {
        if (target is not ISimPartyMember seat || !roomProtection.TryGetValue(target, out var window) ||
            !window.Triggered || window.Life != target.LifeRevision || !target.IsAlive() ||
            window.Status.StatusId == CombatDeathProtectionRule.Embedded.RebirthStatus ||
            before > after || after - before > nominal || nominal == 0 && fullRestore == 0) return;
        pendingProtection.Add(new(window.Lease, execution, seat.Role, window.Life, action, 0,
            before, after, target.MaxHealth, nominal, healer, fullRestore));
    }

    private void ReceiveRoomProtection(RoomProtectionEvent row, OwnedWorldCombatTransport transport)
    {
        if (row.Lease == Guid.Empty || row.Execution == Guid.Empty || row.Target != MyClaimedRole ||
            row.Action == 0 || row.Before == 0 || row.After == 0 || row.Before > row.Maximum ||
            row.After > row.Maximum || row.Maximum > NetGuard.MaxHp || row.Nominal == 0 && row.FullRestoreMaximum == 0 ||
            Plugin.Game.Player is not { } player || player.LifeRevision != row.Life || player.Role != row.Target ||
            !transport.TryBind(player, out var target) || receivedProtection.Contains((row.Lease, row.Execution))) return;
        var model = Plugin.Game.PartyCombat?.ExistingPlayerModel(player) ?? PeerCombatRuntime?.RoomPlayerModel;
        if (model == null || model.SourceActor != target) return;
        CombatConfirmedHealing? healing = null;
        if (row.Healer is { } healer)
        {
            if (!Enum.IsDefined(healer) || row.After < row.Before || row.After - row.Before > row.Nominal ||
                Plugin.Game.World.Party.Get(healer) is not { } provider || !transport.TryBind(provider, out var source)) return;
            healing = new(row.Execution, row.Execution, source!, target!, row.Action, 0, 0, row.Nominal,
                row.After - row.Before, row.Before, row.After, Plugin.Game.World.Events.Elapsed, row.FullRestoreMaximum);
        }
        if (!transport.ObserveRoomProtection(target!, row.Lease, row.Execution, row.Sequence,
            row.Before, row.After, row.Maximum, row.Nominal, healing)) return;
        receivedProtection.Add((row.Lease, row.Execution));
        model.ProjectRoomProtection();
        // A lethal hit and enough healing to trigger Rebirth can arrive in one
        // batch. Publish Walking Dead before processing the next receipt.
        PeerCombatRuntime?.ReportPeerStatusChanges();
    }
}
