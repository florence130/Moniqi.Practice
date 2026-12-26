#nullable enable
using System;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private CombatPlayerModelClock? playerModelClock;

    private void AdvanceForPlayerInput(double now)
    {
        if (playerModelClock != null) { AdvanceSelectedPlayerClock(now); return; }
        if (playerModel is not { Faulted: false } model || playerModelFailure != null ||
            !PlayerDragonsong && LocalEncounter90 == null && !(SelectedTrainingRun &&
                (model.Snapshot.GetProperty("level").GetInt32() == 90 || DefaultSelectedTraining100))) return;
        var last = incomingModelWorldTimes.TryGetValue(model, out var advanced) ? advanced : previousModelTime;
        // Reserve elapsed time before callbacks, leaving only the remainder for the next batch.
        if (now <= last || !double.IsFinite(now) || now - last > 30) return;
        incomingModelWorldTimes[model] = now;
        try { AdvancePlayerTime(now - last, null); }
        catch (Exception error) { playerModelFailure = error.Message; }
    }

    private void AdvanceSelectedPlayerClock(double now)
    {
        if (playerModelClock == null || playerModel is not { Faulted: false } || playerModelFailure != null) return;
        try
        {
            TickSelectedIncomingFeedback();
            playerModelClock.AdvanceTo(now, AdvancePlayerModel);
        }
        catch (Exception error) { playerModelFailure = error.Message; }
    }

    private double ModelSourceEventTime(CombatJobModelBridge model, double worldTime)
    {
        var sourceTime = model.Snapshot.GetProperty("time").GetDouble();
        return ReferenceEquals(model, playerModel) && playerModelClock != null
            ? playerModelClock.SourceEventTime(worldTime, sourceTime)
            : sourceTime + (worldTime - (incomingModelWorldTimes.TryGetValue(model, out var advanced) ? advanced : previousModelTime));
    }

    private void AdvanceBatchedPlayerModel(double now, double fallbackElapsed, Action<double> advance)
    {
        if (playerModel == null) return;
        var elapsed = incomingModelWorldTimes.TryGetValue(playerModel, out var advanced) ? now - advanced : fallbackElapsed;
        if (!double.IsFinite(elapsed) || elapsed < 0 || elapsed > 30)
            throw new InvalidOperationException("Player source time changed after incoming confirmation.");
        // Damage feedback may have advanced this source between batches. Reserve only the
        // remainder before callbacks, then retire the ledger just as the NPC batch does.
        incomingModelWorldTimes[playerModel] = now;
        try { if (elapsed > 0) advance(elapsed); }
        finally { incomingModelWorldTimes.Remove(playerModel); }
    }

    private bool DragonsongPartyEngaged => PlayerDragonsong &&
        Scenarios.Dragonsong.DragonsongFight.Of(game.World) is
            { P1Preparing: false, P2Preparing: false, OpeningPrecast: false } fight && fight.LogTime(game.World) is >= 0;

    private void AdvancePlayerModel(double seconds) => AdvancePlayerTime(seconds, SynchronizePlayerModel);

    private void AdvancePlayerTime(double seconds, Action? synchronize)
    {
        if (playerModel is not { Faulted: false } || playerModelActor is not { } actor || playerModelFailure != null) return;
        if (playerModel.Snapshot.GetProperty("level").GetInt32() == 100 &&
            Core.Native.Implementations.PracticeJobOverride.Current?.ConfirmedMnk100 == null && !DefaultSelectedTraining100)
            throw new InvalidOperationException("Actual MNK100 context changed; stop source progression before native projection.");
        if (Core.Native.Implementations.PracticeJobOverride.Current is { OwnsActualDsr: true, ConfirmedActualDsr: null })
            throw new InvalidOperationException("Actual DSR attributes changed; stop source progression before native projection.");
        var targetId = Plugin.TargetManager?.Target?.GameObjectId ?? 0UL;
        var autoEnabled = Core.Native.Interfaces.Natives.PlayerInput.IsAutoAttacking;
        if (LocalEncounter90 is { } encounter)
        {
            var available = encounter.TargetsFor(actor);
            if (PlayerAiEnabled && ModelAiInput)
            {
                targetId = available.FirstOrDefault()?.GameObjectId.Id ?? 0;
                autoEnabled = available.Count > 0;
            }
            else if (autoEnabled) targetId = Core.Native.Interfaces.Natives.PlayerInput.AutoAttackTargetId;
            if (PlayerAiEnabled && encounter.HoldsOffense(actor) ||
                !available.Any(enemy => enemy.GameObjectId.Id == targetId))
            {
                autoEnabled = false;
                targetId = 0;
            }
        }
        else if (RoomCombatPeer)
        {
            if (PlayerAiEnabled)
            {
                var selected = Scenarios.Dragonsong.DragonsongPartyCombat.Target(game.World, actor,
                    CombatJobActionPolicy.RequiresMeleeTarget(playerModel));
                targetId = selected?.GameObjectId.Id ?? 0;
                autoEnabled = selected != null && !IsP1Preparing &&
                    Scenarios.Dragonsong.DragonsongFight.Of(game.World)?.OpeningPrecast != true;
            }
            else if (autoEnabled) targetId = Core.Native.Interfaces.Natives.PlayerInput.AutoAttackTargetId;
        }
        var target = game.World.Children.OfType<SimEnemy>().FirstOrDefault(e => !e.Dead && e.Targetable &&
            (ulong)e.GameObjectId == targetId);
        playerModel.SetAutoTarget(target != null && transport!.TryBind(target, out var token) ? token : null);
        playerModel.Advance(seconds, !actor.Dead && !actor.ResurrectionActionLocked && autoEnabled &&
            !(PlayerAiEnabled && (Scenarios.Dragonsong.DragonsongPartyCombat.CeaseFire(game.World) ||
                game.World.Party.AutoStop.Holding(game.World))),
            partyEngaged: !actor.Dead && DragonsongPartyEngaged);
        if (!actor.Dead) synchronize?.Invoke();
    }
}
