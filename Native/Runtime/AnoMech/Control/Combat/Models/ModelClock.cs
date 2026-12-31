#nullable enable
using System;
using System.Collections.Generic;
using AnoMech.Core.Combat;
using AnoMech.Core.Combat.Player;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    // True on the frame the job models advanced as a batch (the frame's heavy engine work).
    private bool modelsAdvancedThisFrame;
    // Model callbacks may replace a seat. Preserve snapshot semantics without allocating an array every batch.
    private readonly List<KeyValuePair<SimPartyNpc, CombatJobModelBridge>> modelBatch = new(8);

    private void TickModels(double now)
    {
        modelsAdvancedThisFrame = false;
        TickFixedDragoonPlans();
        partyController?.CancelUnavailable(game.World);
        TickShieldFeedback();
        var seconds = now - previousModelTime;
        if (!double.IsFinite(seconds) || seconds < 0 || seconds > 30 && !CanCatchUpPeerClock(seconds))
        {
            HandleModelClockDiscontinuity(now, seconds);
            return;
        }

        AdvanceSelectedPlayerClock(now);
        if (seconds < CombatAutomaticInput.ModelBatchSeconds - 1e-6)
        {
            AdvanceDueManualInputs(now);
            return;
        }
        AdvanceModelBatch(now, seconds);
    }

    private void HandleModelClockDiscontinuity(double now, double seconds)
    {
        if (RoomCombatPeer && Plugin.Multiplayer?.IsLan == true)
        {
            // A short correction keeps the original clock. A longer break must never refill a running job.
            if (!double.IsFinite(seconds) || seconds is < -1 or > 30)
                playerModelFailure ??= "联机战斗时钟中断，请返回准备区重开。";
            return;
        }
        previousModelTime = now;
        if (DragonsongFight && ConfirmedPracticeProfile is { Level: 90 })
            game.World.Fail("Dragonsong combat clock discontinuity; the pull cannot be scored.", freeze: true);
        else ClearModels();
    }

    private void AdvanceDueManualInputs(double now)
    {
        if (playerModelClock == null && playerModelFailure == null && playerModel is { } player && SharedPlayerRun)
        {
            var elapsed = now - ModelWorldTime(player);
            if (player.EventDue(elapsed))
            {
                incomingModelWorldTimes[player] = now;
                try { AdvancePlayerModel(elapsed); }
                catch (Exception error) { playerModelFailure = error.Message; }
            }
        }
        if (DragonsongFight && Plugin.Multiplayer is { IsHost: true })
            AdvanceNpcModels(now, batchSeconds: null);
    }

    private void AdvanceModelBatch(double now, double seconds)
    {
        modelsAdvancedThisFrame = liveJobModels.Count > 0;
        var party = ModelParty();
        if (party.Count > 0)
        {
            foreach (var model in liveJobModels.Values)
                if (!model.Faulted) model.SetFriendlyParty(party);
            if (playerModel is { Faulted: false }) playerModel.SetFriendlyParty(party);
        }
        TickIncomingFeedback();
        previousModelTime = now;
        AdvanceNpcModels(now, seconds);
        if (playerModelClock == null && playerModel is { Faulted: false } && playerModelFailure == null)
        {
            try { AdvanceBatchedPlayerModel(now, seconds, PlayerAdvance); }
            catch (Exception error) { playerModelFailure = error.Message; }
        }
        TickPartyBuffs(now);
        TickPartyResources(now);
    }

    // Between batches only a manual seat with a due event can wake. Both paths
    // use a stable roster because a release or death callback can replace a seat.
    private void AdvanceNpcModels(double now, double? batchSeconds)
    {
        var room = Plugin.Multiplayer;
        var start = modelBatch.Count;
        try
        {
            foreach (var pair in liveJobModels)
                if (batchSeconds.HasValue || room?.IsManualRoomSeat(pair.Key) == true) modelBatch.Add(pair);
            for (var i = start; i < modelBatch.Count; i++)
            {
                var (actor, model) = modelBatch[i];
                if (model.Faulted || !liveJobModels.TryGetValue(actor, out var current) || current != model) continue;
                var elapsed = incomingModelWorldTimes.TryGetValue(model, out var advanced)
                    ? now - advanced : batchSeconds ?? now - previousModelTime;
                if (!batchSeconds.HasValue && !model.EventDue(elapsed)) continue;
                try
                {
                    if (!double.IsFinite(elapsed) || elapsed is < 0 or > 30)
                        throw new InvalidOperationException("NPC source time changed after incoming confirmation.");
                    // A manual cast or hit may have consumed this frame already.
                    // Commit the clock before callbacks and always reconcile MP.
                    if (batchSeconds.HasValue) incomingModelWorldTimes.Remove(model);
                    else incomingModelWorldTimes[model] = now;
                    if (elapsed > 0) AdvanceNpcClock(actor, model, elapsed);
                    SynchronizeNpcModelMana(actor, model);
                }
                catch (Exception error) { ReportNpcGap(actor, actor, 0, "NPC source model stopped: " + error.Message); }
            }
        }
        finally { modelBatch.RemoveRange(start, modelBatch.Count - start); }
    }

    // Seat control may change without replacing the model. The model owns swing timing and range.
    private void AdvanceNpcClock(SimPartyNpc actor, CombatJobModelBridge model, double elapsed)
    {
        if (Plugin.Multiplayer is { } room && room.IsManualRoomSeat(actor))
        {
            var target = ManualAutoTarget(actor, room.ManualRoomAutoTarget(actor));
            model.SetAutoTarget(target);
            model.Advance(elapsed, target != null, remotePlayerAutoInput: true,
                partyEngaged: actor.IsAlive() && DragonsongPartyEngaged);
            return;
        }

        if (LocalEncounter90 is { Sync: CombatJobSync.Level80Item475V1 or CombatJobSync.Level90Item635V1 } encounter &&
            model.AutoApplicationProfile != null && actor.ManualActionUntil <= game.World.Events.Elapsed &&
            !assistedCasts.ContainsKey(actor))
        {
            var enemy = actor.AiEnabled && actor.IsAlive() && !actor.ResurrectionActionLocked &&
                !IsP1Preparing && !encounter.CombatComplete ? encounter.PreferredTarget(actor) : null;
            var target = enemy != null && CombatAttackTarget.Available(enemy) && transport != null &&
                transport.TryBind(enemy, out var token) ? token : null;
            model.SetAutoTarget(target);
            model.Advance(elapsed, target != null, delegatedAutoInput: true);
            return;
        }

        model.Advance(elapsed, !actor.ResurrectionActionLocked && !game.World.Party.AutoStop.Holding(game.World) &&
            !Scenarios.Dragonsong.DragonsongPartyCombat.CeaseFire(game.World));
    }

    private CombatActorToken? ManualAutoTarget(SimPartyNpc actor, uint entityId)
    {
        if (entityId == 0 || transport == null || assistedCasts.ContainsKey(actor)) return null;
        foreach (var child in game.World.Children)
            if (child is SimEnemy { IsActive: true, Targetable: true, Dead: false, SpawnConfig.IsHostile: true } enemy &&
                enemy.EntityId == entityId)
                return transport.TryBind(enemy, out var token) ? token : null;
        return null;
    }

    // Catch up only when input recovery is due. Otherwise an action may wait an extra batch
    // after the GCD becomes ready. Reserve the elapsed time before any model callbacks.
    private void CatchUpNpcModel(SimPartyNpc actor, CombatJobModelBridge model)
    {
        if (!DragonsongFight && LocalEncounter90 == null) return;
        var now = game.World.Events.Elapsed;
        var elapsed = now - ModelWorldTime(model);
        if (!CombatJobActionPolicy.InputRecoveryDue(model, elapsed)) return;
        incomingModelWorldTimes[model] = now;
        AdvanceNpcClock(actor, model, elapsed);
        SynchronizeNpcModelMana(actor, model);
    }
}
