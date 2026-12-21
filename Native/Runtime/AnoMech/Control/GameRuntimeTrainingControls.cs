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
        TrainingControlDuty.RequiresLevel90(next) || selected90 && !TrainingControlDuty.RequiresLevel90(current);

    private bool PrepareTrainingEquipment(ControlCommand command, string? current, string? entryId, Action<ControlOutcome> done)
    {
        if (string.IsNullOrEmpty(entryId)) return false;
        var level90 = TrainingControlDuty.RequiresLevel90(entryId);
        var running = game.ActiveScenario is TrainingScenario { UsesSelectedProfile: true };
        if (!running && (!level90 || practiceJob.ConfirmedProfile is { Level: 90 })) return false;
        if (running && !level90 && !practiceJob.Active) return false;
        var job = practiceJob.EffectiveJob;
        if (level90 && (job <= 0 || CombatJobCatalog.Find((uint)job) == null))
            throw new InvalidOperationException("请先选择支持的战斗职业。");
        var reuse90 = KeepTrainingLevel90(current, entryId, practiceJob.ConfirmedProfile is { Level: 90 });
        var useActual = reuse90 && practiceJob.OwnsActualDsr;
        var withParty = useActual && practiceJob.ConfirmedActualDsr?.ConfiguredPartyJobs != null;
        var reuseMonk = !reuse90 && practiceJob.OwnsActualMnk100;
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
                if (reuse90 && (practiceJob.ConfirmedProfile?.JobId != job || practiceJob.EffectiveLevel != 90))
                    throw new InvalidOperationException("未能确认木人练习的职业与 90 级配装。");
                Begin(next, FinishStart);
            }
            catch (InvalidOperationException error) { FinishStart(new(false, error.Message)); }
        }
        void Prepare(ControlOutcome result)
        {
            if (!result.Succeeded || !reuse90 && !reuseMonk) { Start(result); return; }
            try
            {
                Begin(new() { action = withParty ? "setActualDsrPartyAttributes" : useActual ? "setActualDsrAttributes" : "setPracticeJob",
                    dutyId = "training", playerJob = job, playerLevel = reuseMonk ? 100 : 90 }, Start);
            }
            catch (InvalidOperationException error) { done(new(false, error.Message)); }
        }
        if (running) Begin(new() { action = "reset", dutyId = "training" }, Prepare);
        else Prepare(new(true, ""));
        return true;
    }
}
