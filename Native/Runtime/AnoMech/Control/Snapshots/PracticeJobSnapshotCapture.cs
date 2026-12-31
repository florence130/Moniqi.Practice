#nullable enable
using System;
using System.Collections.Generic;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Implementations;
using Lumina.Excel.Sheets;
using Moniqi.Control.Protocol;

namespace AnoMech.Control;

public sealed partial class GameRuntimeControlAdapter
{
    private PracticeJobSnapshot DescribePracticeJob(InnGearset[] innSets, bool worldReady, IControlDuty? active)
    {
        var ready = !Busy && worldReady && game.Mode == SessionMode.Local && game.ActiveScenario == null;
        var idle = ready && PracticeJobInputIdle();
        var tea = game.Zone == Scenarios.Tea.TeaZone.Instance;
        var jobs = Plugin.DataManager.GetExcelSheet<ClassJob>();
        var options = new List<PracticeJobOption>(48)
        {
            new()
            {
                jobId = 0,
                level = tea ? 80 : 90,
                name = "恢复原职业",
                available = idle,
                reason = ready ? "Restore the captured baseline once native input is idle." : "Wait for the ready local duty.",
            },
        };
        var checks = new PracticeJobOverride.BenchmarkChecks(practiceJob);
        void AddPracticeLevel(ref PracticeJobOverride.BenchmarkChecks checks, int level, string suffix)
        {
            foreach (var identity in CombatJobCatalog.Jobs)
            {
                var row = jobs.GetRow(identity.JobId);
                var available = checks.CanApply(identity.JobId, level, out var explanation, row);
                options.Add(new()
                {
                    jobId = checked((int)identity.JobId),
                    level = level,
                    name = row.Name.ExtractText() + suffix,
                    available = ready && available,
                    reason = explanation,
                });
            }
        }
        if (!tea) AddPracticeLevel(ref checks, 90, " 90");
        if (tea || active is Scenarios.Training.TrainingControlDuty) AddPracticeLevel(ref checks, 80, " 80 · i475");
        foreach (var set in innSets)
            options.Add(new()
            {
                jobId = set.Job,
                level = 100,
                name = $"{set.JobName} 100 · 套装 {set.Slot + 1}",
                available = true,
                reason = "在旅馆穿上已保存的套装。",
            });
        var equipped = EquippedLevel100Job();
        if (equipped > 0)
        {
            var name = jobs.GetRow((uint)equipped).Name.ExtractText();
            options.Insert(0, new()
            {
                jobId = equipped,
                level = 100,
                name = name + (game.Zone == Scenarios.Umad.UmadZone.Instance ? " 100（绝妖星）" : " 100（绝伊甸）"),
                available = idle,
                reason = "使用进场职业与 100 级副本战斗配置。",
            });
        }
        if (!tea && game.Zone != Scenarios.Top.TopZone.Instance)
        {
            var available = practiceJob.CanApplyActualMnk100(out var reason);
            options.Add(new() { jobId = 20, level = 100, name = "武僧 100（当前装备）", available = ready && available, reason = reason });
        }
        var effectiveJob = practiceJob.EffectiveJob;
        var effectiveLevel = practiceJob.EffectiveLevel;
        return new()
        {
            selectedJob = practiceJob.Active ? practiceJob.SelectedJob : 0,
            effectiveJob = effectiveJob,
            effectiveLevel = effectiveLevel,
            originalJob = practiceJob.OriginalJob == 0 ? effectiveJob : practiceJob.OriginalJob,
            originalLevel = practiceJob.OriginalLevel == 0 ? effectiveLevel : practiceJob.OriginalLevel,
            restorationPending = practiceJob.RestorationPending,
            state = practiceJob.State,
            reason = practiceJob.Reason,
            supportedJobs = options.ToArray(),
        };
    }
}
