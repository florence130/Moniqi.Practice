#nullable enable
using System;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Scenarios.Training;
using Moniqi.Control.Protocol;

namespace AnoMech.Control;

public sealed partial class GameRuntimeControlAdapter
{
    private void RetireTrainingEquipment(ScenarioSession ending)
    {
        if (ending.Scenario is TrainingScenario { UsesSelectedProfile: true } &&
            game.Mode == SessionMode.Local && practiceJob.Active) practiceJob.Restore();
    }

    // A reset retires the current combat model and restores the original native job.
    // Keep the requested job and layout across that boundary, including a restart.
    internal static bool KeepTrainingLevel90(string? current, string next, bool selected90) =>
        TrainingLevelAfterSwitch(current, next, selected90 ? 90 : 0) == 90;

    internal static int TrainingLevelAfterSwitch(string? current, string next, int selected)
        => TrainingControlDuty.RequestedLevel(next) is > 0 and var requested ? requested :
            TrainingControlDuty.RequestedLevel(current) == 0 ? selected : 0;

    private bool PrepareTrainingEquipment(ControlCommand command, string? current, string? entryId, Action<ControlOutcome> done)
    {
        if (string.IsNullOrEmpty(entryId)) return false;
        var requested = TrainingControlDuty.RequestedLevel(entryId);
        var running = game.ActiveScenario is TrainingScenario { UsesSelectedProfile: true };
        if (!running && (requested == 0 || practiceJob.ConfirmedProfile?.Level == requested)) return false;
        if (running && requested == 0 && !practiceJob.Active) return false;
        var job = practiceJob.EffectiveJob;
        if (requested > 0 && (job <= 0 || CombatJobCatalog.Find((uint)job) == null))
            throw new InvalidOperationException("请先选择支持的战斗职业。");
        var level = TrainingLevelAfterSwitch(current, entryId, practiceJob.ConfirmedProfile?.Level ?? 0);
        var useActual = level == 90 && practiceJob.OwnsActualDsr;
        var withParty = useActual && practiceJob.ConfirmedActualDsr?.ConfiguredPartyJobs != null;
        var reuseMonk = level == 0 && practiceJob.OwnsActualMnk100;
        var next = new ControlCommand { action = "start", dutyId = "training", phaseId = entryId, seed = command.seed };

        void Start(ControlOutcome result)
        {
            if (!result.Succeeded) { done(result); return; }
            void FinishStart(ControlOutcome outcome)
            {
                if (!outcome.Succeeded)
                {
                    if (game.ActiveScenario is TrainingScenario { UsesSelectedProfile: true }) game.Reset();
                    else if (game.ActiveScenario == null && practiceJob.Active) practiceJob.Restore();
                }
                done(outcome);
            }
            try
            {
                if (level > 0 && (practiceJob.ConfirmedProfile?.JobId != job || practiceJob.EffectiveLevel != level))
                    throw new InvalidOperationException($"未能确认木人练习的职业与 {level} 级配装。");
                Begin(next, FinishStart);
            }
            catch (InvalidOperationException error) { FinishStart(new(false, error.Message)); }
        }
        void Prepare(ControlOutcome result)
        {
            if (!result.Succeeded || level == 0 && !reuseMonk) { Start(result); return; }
            try
            {
                Begin(new() { action = withParty ? "setActualDsrPartyAttributes" : useActual ? "setActualDsrAttributes" : "setPracticeJob",
                    dutyId = "training", playerJob = job, playerLevel = reuseMonk ? 100 : level }, Start);
            }
            catch (InvalidOperationException error) { done(new(false, error.Message)); }
        }
        if (running) Begin(new() { action = "reset", dutyId = "training" }, Prepare);
        else if (level > 0 && !useActual && (practiceJob.OwnsActualMnk100 || practiceJob.OwnsActualDsr))
            Begin(new() { action = "setPracticeJob", dutyId = "training", playerJob = 0, playerLevel = level }, Prepare);
        else Prepare(new(true, ""));
        return true;
    }
}
