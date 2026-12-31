using System;
using System.Collections.Generic;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru.Encounter;

namespace AnoMech.Multiplayer;

public sealed partial class MultiplayerManager
{
    private readonly List<RoomPartyAction> pendingPartyActions = [];
    private readonly List<RoomIncomingHit> pendingIncomingHits = [];
    private readonly Queue<RoomCombatFeedbackMessage> pendingFeedback = [];
    private readonly Queue<(RoomIncomingHit Hit, long Generation, long Deadline)> waitingHits = [];
    private readonly HashSet<Guid> receivedPartyActions = [];
    private readonly HashSet<(Guid Execution, PartyRole Target)> receivedIncomingHits = [];
    internal FruRoomPlan? EdenPlan { get; private set; }
    internal SimEnemy? RoomEnemy(uint id) => replay?.MirrorOfHost(id) as SimEnemy;

    private void ResetRoomFeedback()
    {
        pendingPartyActions.Clear();
        pendingIncomingHits.Clear();
        pendingFeedback.Clear();
        waitingHits.Clear();
        receivedPartyActions.Clear();
        receivedIncomingHits.Clear();
        ResetRoomProtection();
        EdenPlan = null;
    }

    private RoomPartyAction? DescribePartyAction(CombatJobConfirmedAction action)
    {
        if (!action.DirectDamage || action.DirectHealing || action.Kind is not ("weaponskill" or "spell" or "ability")) return null;
        var world = Plugin.Game.World;
        foreach (var (role, member) in world.Party.FilledSlots())
        {
            if (member.EntityId != action.Caster.EntityId || member.GameObjectId.Id != action.Caster.GameObjectId ||
                member.Proxy?.ClassJob != action.CasterJob) continue;
            var offset = world.Events.Elapsed - action.SourceClock;
            return new(action.ReceiptId, role, member.LifeRevision, action.CasterJob, action.ActionId, action.Kind,
                action.GlobalSequence, offset + action.InputConfirmTime, offset + action.ApplicationTime);
        }
        return null;
    }

    // Host jobs already notified their own router. A guest's matching direct
    // hit travels with its HP result, so no second input or hit is synthesized.
    internal void ReportPartyAction(CombatJobConfirmedAction action)
    {
        if (!IsHost || !hostScenarioStarted || !running || ownerCombatPeers.Count == 0 || Session.PullId == Guid.Empty) return;
        if (DescribePartyAction(action) is { } row) pendingPartyActions.Add(row);
    }

    private void AcceptRoomPartyAction(RoomPartyAction action)
    {
        if (action.Receipt == Guid.Empty || action.Sequence == 0 || action.Action == 0 || !Enum.IsDefined(action.Caster) ||
            action.Kind is not ("weaponskill" or "spell" or "ability") || !double.IsFinite(action.ConfirmedAt) ||
            !double.IsFinite(action.AppliedAt) || action.ConfirmedAt > action.AppliedAt ||
            !IsHost && action.Caster == MyClaimedRole || receivedPartyActions.Contains(action.Receipt)) return;
        var world = Plugin.Game.World;
        if (world.Party.Get(action.Caster) is not { } actor || actor.LifeRevision != action.Life ||
            actor.Proxy?.ClassJob != action.Job || !actor.IsAlive() || ActiveRoomTransport() is not { } transport ||
            !transport.TryBind(actor, out var caster)) return;
        receivedPartyActions.Add(action.Receipt);
        if (IsHost) pendingPartyActions.Add(action);
        var router = currentRoomRun is ICombatEncounter100 ? Plugin.Game.PartyCombat?.RoomResources : PeerCombatRuntime?.RoomResources;
        // This input is already in world seconds. Only the receiving model
        // knows whether its window was open for this particular participant.
        var now = world.Events.Elapsed;
        router?.Enqueue(new(action.Receipt, caster!, action.Receipt.ToString("N"), action.Action, action.Kind,
            action.Job, action.ConfirmedAt, action.AppliedAt, now, action.Sequence, true, false), now);
    }

    private void OnRoomIncomingHit(CombatConfirmedIncomingDamage hit)
    {
        if (!IsHost || !running || !hostScenarioStarted || ownerCombatPeers.Count == 0 ||
            hit.Protected || hit.HealthAfter == 0 ||
            hit.DamageBasis is not (OwnedWorldCombatTransport.EncounterHealthDamageBasis or OwnedWorldCombatTransport.PeriodicHealthDamageBasis))
            return;
        foreach (var (role, target) in Plugin.Game.World.Party.FilledSlots())
        {
            if (target.EntityId != hit.Target.EntityId || target.GameObjectId.Id != hit.Target.GameObjectId) continue;
            RecordRoomFloor(target, role, hit);
            if (hit.HealthDamage == 0) return;
            pendingIncomingHits.Add(new(hit.ReceiptId, hit.ExecutionId, hit.Source.EntityId, role, target.LifeRevision,
                hit.ActionId, hit.GlobalSequence, hit.TargetIndex, hit.HealthBefore, hit.HealthAfter, hit.MaxHealth,
                hit.NominalHealthDamage, hit.ShieldAbsorbed, hit.DamageType, hit.ShieldAbsorbedKnown,
                hit.DamageBasis == OwnedWorldCombatTransport.PeriodicHealthDamageBasis)
            {
                ResolvedAt = hit.DamageBasis == OwnedWorldCombatTransport.EncounterHealthDamageBasis &&
                    hit.ResolvedAt is { } resolved && double.IsFinite(resolved) && resolved >= 0 && resolved <= hit.WorldTime
                    ? resolved : null
            });
            break;
        }
    }

    private void FlushRoomFeedback()
    {
        FruRoomPlan? changed = null;
        if (ownerCombatPeers.Count != 0 && currentRoomRun is FruEncounterScenario scenario)
        {
            var current = scenario.RoomPlan();
            if (refreshRoomPlan || !current.SameAs(EdenPlan)) changed = EdenPlan = current;
            refreshRoomPlan = false;
        }
        if (changed == null && pendingPartyActions.Count == 0 && pendingIncomingHits.Count == 0 && pendingProtection.Count == 0) return;
        if (changed != null || pendingIncomingHits.Count != 0 || pendingProtection.Count != 0) FlushPackets(force: true);
        _ = Send(new RoomCombatFeedbackMessage(Session.PullId, [.. pendingPartyActions], [.. pendingIncomingHits])
            { Eden = changed, Protection = pendingProtection.Count == 0 ? null : [.. pendingProtection] });
        pendingProtection.Clear();
        pendingPartyActions.Clear();
        pendingIncomingHits.Clear();
    }

    private void ReceiveRoomFeedback(RoomCombatFeedbackMessage feedback)
    {
        if (!running || feedback.Pull == Guid.Empty || feedback.Pull != Session.PullId ||
            PeerCombatRuntime == null && !(IsLan && localSeatReserved) ||
            feedback.Actions is not { Count: <= 256 } || feedback.Hits is not { Count: <= 256 } ||
            feedback.Protection is { Count: > 256 }) return;
        if (pendingFeedback.Count < NetGuard.MaxQueuedMessages) pendingFeedback.Enqueue(feedback);
        TickRoomFeedback();
    }

    private void TickRoomFeedback()
    {
        if (pendingFeedback.Count == 0 && waitingHits.Count == 0 || !peerRunStarted || peerRunStartPending || !PeerOwnsLocalCombat ||
            replay == null || ActiveRoomTransport() is not { } transport) return;
        for (var left = waitingHits.Count; left > 0; --left)
        {
            var queued = waitingHits.Dequeue();
            if (queued.Deadline < NowMs || replay.GenerationOf(queued.Hit.Enemy) != queued.Generation) continue;
            if (replay.AwaitingActor(queued.Hit.Enemy)) waitingHits.Enqueue(queued);
            else ApplyIncomingHit(queued.Hit, transport);
        }
        while (pendingFeedback.TryDequeue(out var feedback))
            if (feedback.Pull == Session.PullId) ApplyRoomFeedback(feedback, transport);
    }

    private void ApplyRoomFeedback(RoomCombatFeedbackMessage feedback, OwnedWorldCombatTransport transport)
    {
        var world = Plugin.Game.World;
        if (currentRoomRun is FruEncounterScenario && feedback.Eden is { } plan && Enum.IsDefined(plan.Phase) &&
            float.IsFinite(plan.Entered) && plan.Generation >= (EdenPlan?.Generation ?? 0) &&
            (EdenPlan?.Generation != plan.Generation || plan.Phase == EdenPlan.Phase &&
                plan.Entered >= EdenPlan.Entered && (EdenPlan.Preparing || !plan.Preparing)) &&
            plan.Targets is { Length: <= 32 } &&
            plan.RayDamage is { Length: 0 or 8 } && Array.TrueForAll(plan.Targets, row => row != null && PacketActor.IsSpawned(row.Enemy)))
        {
            if (EdenPlan?.Generation != plan.Generation) world.SimEvents.SetDamageContext(plan.Phase.ToString());
            EdenPlan = plan;
            foreach (var row in plan.Targets)
                if (RoomEnemy(row.Enemy) is { } enemy) enemy.HealthFloor = row.HealthFloor;
        }
        foreach (var action in feedback.Actions)
            if (action != null) AcceptRoomPartyAction(action);
        if (feedback.Protection != null)
            foreach (var receipt in feedback.Protection)
                if (receipt != null) ReceiveRoomProtection(receipt, transport);
        foreach (var hit in feedback.Hits)
        {
            if (hit == null) continue;
            if (IsLan && replay != null && replay.AwaitingActor(hit.Enemy) && replay.GenerationOf(hit.Enemy) is > 0 and var generation)
            {
                if (waitingHits.Count < 256) waitingHits.Enqueue((hit, generation, NowMs + 5000));
                continue;
            }
            ApplyIncomingHit(hit, transport);
        }
    }

    private void ApplyIncomingHit(RoomIncomingHit hit, OwnedWorldCombatTransport transport)
    {
        var world = Plugin.Game.World;
        // Keep the host's pull timestamp through replay waits. The receiving
        // model maps it from world seconds into its own clock at observation.
        var now = world.Events.Elapsed;
        if (hit.Receipt == Guid.Empty || hit.Execution == Guid.Empty || hit.Action == 0 ||
            hit.ResolvedAt is { } resolved && (hit.Periodic || !double.IsFinite(resolved) || resolved < 0 || resolved > now) ||
            hit.Sequence == 0 || hit.Index >= 32 || hit.Type is { } type && !Enum.IsDefined(type) ||
            hit.After == 0 || hit.After >= hit.Before || hit.Before > hit.Maximum || hit.Before - hit.After > hit.Nominal ||
            !Enum.IsDefined(hit.Target) || world.Party.Get(hit.Target) is not { } recipient ||
            recipient.LifeRevision != hit.Life || !recipient.IsAlive() || !transport.TryBind(recipient, out var target) ||
            RoomEnemy(hit.Enemy) is not { } enemy || !transport.TryBind(enemy, out var source) ||
            !receivedIncomingHits.Add((hit.Execution, hit.Target))) return;
        // Only the reaction belongs here. The ordered event already owns the HP change.
        var receipt = new CombatConfirmedIncomingDamage(hit.Receipt, hit.Execution, source!, target!, hit.Action,
            hit.Sequence, hit.Index, hit.Before, hit.After, hit.Nominal, hit.Absorbed, false, now,
            hit.Maximum, hit.Type, hit.AbsorptionKnown, hit.Periodic ? OwnedWorldCombatTransport.PeriodicHealthDamageBasis :
                OwnedWorldCombatTransport.EncounterHealthDamageBasis) { ResolvedAt = hit.ResolvedAt };
        if (currentRoomRun is not ICombatEncounter100) PeerCombatRuntime?.ReceiveRoomHit(receipt);
        else Plugin.Game.PartyCombat?.ObserveIncomingHit(receipt);
    }
}
