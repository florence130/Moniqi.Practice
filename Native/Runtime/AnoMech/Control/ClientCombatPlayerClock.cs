#nullable enable
using System;
using System.Collections.Generic;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private CombatPlayerModelClock? playerModelClock;
    private Action<double>? playerAdvance;
    private Action<double> PlayerAdvance => playerAdvance ??= AdvancePlayerModel;

    private bool CanCatchUpPeerClock(double seconds) =>
        seconds is > 30 and <= Multiplayer.NetGuard.MaxRoomClockSeconds && RoomCombatPeer &&
        OwnsDsrPlayerModel && playerModelActor?.Proxy is { Exists: true } && owner is { Paused: false } &&
        playerModel is { Faulted: false } && playerModelFailure == null;

    // A guest can receive a forward clock correction before its next frame, button or hit.
    // Keep the same job and its recasts. Never infer attacks from the current target during the gap.
    private bool CatchUpPeerClock(double last, double now, bool synchronize)
    {
        if (!CanCatchUpPeerClock(now - last)) return false;
        var model = playerModel!;
        var clock = playerModelClock;
        Core.DiagnosticLog.Info($"[RoomCombat] resuming job={playerModelJob} after forward correction seconds={now - last:F3}");
        void AdvanceTimers(double seconds)
        {
            ValidatePlayerClockOwner(model);
            model.Advance(seconds, autoEnabled: false, holdSwing: true);
        }
        while (last < now)
        {
            var next = Math.Min(last + 30, now);
            if (clock != null) clock.AdvanceTo(next, AdvanceTimers);
            else
            {
                incomingModelWorldTimes[model] = next;
                AdvanceTimers(next - last);
            }
            last = next;
            if (!ReferenceEquals(playerModel, model) || !OwnsDsrPlayerModel) return true;
        }
        if (synchronize && playerModelActor is { Dead: false }) SynchronizePlayerModel();
        return true;
    }

    private void AdvanceForPlayerInput(double now)
    {
        if (playerModelClock != null) { AdvanceSelectedPlayerClock(now); return; }
        if (playerModel is not { Faulted: false } model || playerModelFailure != null ||
            !PlayerDragonsong && LocalEncounter90 == null && !(SelectedTrainingRun &&
                (model.Snapshot.GetProperty("level").GetInt32() == 90 || DefaultSelectedTraining100))) return;
        var last = incomingModelWorldTimes.TryGetValue(model, out var advanced) ? advanced : previousModelTime;
        // Reserve elapsed time before callbacks, leaving only the remainder for the next batch.
        if (now <= last || !double.IsFinite(now)) return;
        try
        {
            if (now - last > 30) { CatchUpPeerClock(last, now, synchronize: false); return; }
            incomingModelWorldTimes[model] = now;
            AdvancePlayerTime(now - last, synchronize: false);
        }
        catch (Exception error) { playerModelFailure = error.Message; }
    }

    private void AdvanceSelectedPlayerClock(double now)
    {
        if (playerModelClock == null || playerModel is not { Faulted: false } || playerModelFailure != null) return;
        try
        {
            TickSelectedIncomingFeedback();
            if (now - playerModelClock.Current <= 30 || !CatchUpPeerClock(playerModelClock.Current, now, synchronize: true))
                playerModelClock.AdvanceTo(now, PlayerAdvance);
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
        if (!double.IsFinite(elapsed) || elapsed < 0 || elapsed > 30 && !CanCatchUpPeerClock(elapsed))
            throw new InvalidOperationException("Player source time changed after incoming confirmation.");
        // Damage feedback may have advanced this source between batches. Reserve only the
        // remainder before callbacks, then retire the ledger just as the NPC batch does.
        var model = playerModel;
        try
        {
            if (elapsed > 30 && CatchUpPeerClock(now - elapsed, now, synchronize: true)) return;
            incomingModelWorldTimes[model] = now;
            if (elapsed > 0) advance(elapsed);
        }
        finally { incomingModelWorldTimes.Remove(model); }
    }

    private bool DragonsongPartyEngaged => PlayerDragonsong &&
        Scenarios.Dragonsong.DragonsongFight.Of(game.World) is
            { P1Preparing: false, P2Preparing: false, OpeningPrecast: false } fight && fight.LogTime(game.World) is >= 0;

    private void AdvancePlayerModel(double seconds) => AdvancePlayerTime(seconds, synchronize: true);

    private void ValidatePlayerClockOwner(CombatJobModelBridge model)
    {
        if (model.Snapshot.GetProperty("level").GetInt32() == 100 &&
            Core.Native.Implementations.PracticeJobOverride.Current?.ConfirmedMnk100 == null && !DefaultSelectedTraining100)
            throw new InvalidOperationException("Actual MNK100 context changed; stop source progression before native projection.");
        if (Core.Native.Implementations.PracticeJobOverride.Current is { OwnsActualDsr: true, ConfirmedActualDsr: null })
            throw new InvalidOperationException("Actual DSR attributes changed; stop source progression before native projection.");
    }

    private void AdvancePlayerTime(double seconds, bool synchronize)
    {
        if (playerModel is not { Faulted: false } || playerModelActor is not { } actor || playerModelFailure != null) return;
        ValidatePlayerClockOwner(playerModel);
        var targetId = Plugin.TargetManager?.Target?.GameObjectId ?? 0UL;
        var autoEnabled = Core.Native.Interfaces.Natives.PlayerInput.IsAutoAttacking;
        if (LocalEncounter90 is { } encounter)
        {
            var available = encounter.TargetsFor(actor);
            if (PlayerAiEnabled && ModelAiInput)
            {
                targetId = available.Count > 0 ? available[0].GameObjectId.Id : 0;
                autoEnabled = available.Count > 0;
            }
            else if (autoEnabled) targetId = Core.Native.Interfaces.Natives.PlayerInput.AutoAttackTargetId;
            if (PlayerAiEnabled && encounter.HoldsOffense(actor) ||
                !IncludesTarget(available, targetId))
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
        var target = FindAutoTarget(targetId);
        playerModel.SetAutoTarget(target != null && transport!.TryBind(target, out var token) ? token : null);
        playerModel.Advance(seconds, !actor.Dead && !actor.ResurrectionActionLocked && autoEnabled &&
            !(PlayerAiEnabled && (Scenarios.Dragonsong.DragonsongPartyCombat.CeaseFire(game.World) ||
                game.World.Party.AutoStop.Holding(game.World))),
            partyEngaged: !actor.Dead && DragonsongPartyEngaged);
        if (synchronize && !actor.Dead) SynchronizePlayerModel();
    }

    private static bool IncludesTarget(IReadOnlyList<SimEnemy> targets, ulong targetId)
    {
        for (var i = 0; i < targets.Count; i++)
            if (targets[i].GameObjectId.Id == targetId) return true;
        return false;
    }

    private SimEnemy? FindAutoTarget(ulong targetId)
    {
        if (targetId == 0) return null;
        foreach (var child in game.World.Children)
            if (child is SimEnemy { Dead: false, Targetable: true } enemy && (ulong)enemy.GameObjectId == targetId)
                return enemy;
        return null;
    }
}
