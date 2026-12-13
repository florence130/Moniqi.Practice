#nullable enable
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.SimObjects;
using System.Runtime.CompilerServices;
using AnoMech.Scenarios.Training;
using AnoMech.Core.Native.Interfaces;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private sealed class NativeBlmCast { internal bool Casting; internal uint Action; internal double NextGateLog; }
    private readonly ConditionalWeakTable<CombatJobModelBridge, NativeBlmCast> nativeBlmCasts = new();
    internal static bool SelectBossModTraining(bool trainingWorld, bool numerical, string job, int level)
        => trainingWorld && numerical && job == "BLM" && level == 90;

    private bool BossModTrainingSelected => game.Zone == TrainingZone.Instance &&
        ConfirmedPracticeProfile is { } profile &&
        SelectBossModTraining(true, true, CombatJobCatalog.Find(profile.JobId)?.Key ?? "", profile.Level);

    private bool BossModTrainingRun => BossModTrainingSelected && PlayerAiEnabled &&
        game.Mode == SessionMode.Local && game.ActiveScenario is TrainingScenario;

    private bool BossModTrainingActive => BossModTrainingRun && playerModel is { Faulted: false,
            DsrLeyLinesProfile: CombatDsrLeyLinesRules.Profile90 } && playerModelJob == 25;

    private SimEnemy? BossModTrainingTarget() => !BossModTrainingActive ? null :
        game.World.Children.OfType<SimEnemy>().Where(e => e is { IsActive: true, Dead: false, Targetable: true } &&
            e.BNpcBaseId == 11744 && e.Proxy is { Exists: true }).OrderBy(e => e.EntityId).FirstOrDefault();

    private void UpdateBossModTrainingWindow()
    {
        if (!BossModTrainingActive) return;
        var time = playerModel!.Snapshot.GetProperty("time").GetDouble();
        var departureIn = playerModelActor?.PlannedDepartureAt is { } departure
            ? System.Math.Max(0, departure - game.World.Events.Elapsed - .2f) : float.MaxValue;
        playerModel.BossModWindow = new(Countdown: time < 5 ? (float)(5 - time) : null,
            MaxCastTime: playerModelActor != null && !CombatCastMovement.CanWalkDuringCast(playerModelActor) && playerModelActor.IsMoving ? 0 : departureIn, Dummy: true);
        if (playerModelActor?.Proxy is { Exists: true } native)
        {
            var prior = nativeBlmCasts.GetValue(playerModel, _ => new());
            if (native.IsCasting && (!prior.Casting || prior.Action != native.CastActionId))
                Core.DiagnosticLog.Info($"[BossModNativeCast] sourceTime={time:F4} action={native.CastActionId} nativeTotal={native.TotalCastTime:F4} nativeCurrent={native.CurrentCastTime:F4} sourceGcdLeft={CombatDragonsongP1Offense.GcdRemaining(playerModel):F4}.");
            prior.Casting = native.IsCasting; prior.Action = native.CastActionId;
        }
    }

    private unsafe void DiagnoseBossModTrainingGate(bool ready)
    {
        if (!BossModTrainingActive || playerModelActor?.Proxy is not { Exists: true } player) return;
        var state = nativeBlmCasts.GetValue(playerModel!, _ => new());
        var time = playerModel!.Snapshot.GetProperty("time").GetDouble();
        if (time < state.NextGateLog) return;
        state.NextGateLog = time + 2;
        var am = ActionManager.Instance();
        if (am == null) return;
        var rejection = PracticeJobOverride.PendingInputRejection(player.IsCasting, am->ActionQueued, am->AnimationLock,
            am->CastActionId != 0 && am->CastTimeTotal > am->CastTimeElapsed, am->AreaTargetingActionId != 0,
            am->LastUsedActionSequence, am->LastHandledActionSequence);
        var target = BossModTrainingTarget();
        var f4 = target == null || ActionManager.Addresses.GetActionStatus.Value == 0 ? uint.MaxValue :
            am->GetActionStatus(ActionType.Action, 3577, target.GameObjectId.Id);
        var statuses = (player as ICombatStatusReadback)?.ReadCombatStatuses()?.Where(s =>
            s.StatusId is 165 or 167 or 1211 or 3870 or 3169 or 737 or 738).Select(s => $"{s.StatusId}:{s.Param}:{s.RemainingTime:F2}");
        Core.DiagnosticLog.Info($"[BossModNativeGate] sourceTime={time:F4} ready={ready} sourceReady={CombatDragonsong90ActionPolicy.SourceCanAct(playerModel)} sourceGcdLeft={CombatDragonsongP1Offense.GcdRemaining(playerModel):F4} nativeCasting={player.IsCasting} managedCast={am->CastActionId}/{am->CastTimeElapsed:F3}/{am->CastTimeTotal:F3} queued={am->ActionQueued} lock={am->AnimationLock:F3} sequence={am->LastUsedActionSequence}/{am->LastHandledActionSequence} f4={f4} pending={rejection ?? "none"} statuses={string.Join(",", statuses ?? [])}.");
    }

    public object BossModSnapshot => new
    {
        Profile = CombatBossModBlm90.Profile90,
        TrainingSelected = BossModTrainingSelected,
        TrainingActive = BossModTrainingActive,
        Player = playerModel == null ? null : CombatBossModBlm90.Snapshot(playerModel),
        Npcs = liveJobModels.Where(p => CombatBossModBlm90.Snapshot(p.Value) != null)
            .Select(p => new { p.Key.EntityId, Decision = CombatBossModBlm90.Snapshot(p.Value) }).ToArray()
    };
}
