#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace Moniqi.Control.Protocol
{
    // Both pickers project the runtime's available IDs. Mechanic blocks remain addressable by
    // development tools without turning into duplicate or mid-phase player entry points.
    internal sealed class PracticeEntry
    {
        internal const string OpeningGroup = "阶段开场";
        internal const string ResumeGroup = "继续上次进度";
        internal string Id { get; }
        internal string Label { get; }
        internal string Group { get; }
        private string Stage { get; }

        private PracticeEntry(string id, string label, string stage = "", string group = OpeningGroup)
        {
            Id = id;
            Label = label;
            Stage = stage;
            Group = group;
        }

        private static readonly PracticeEntry[] Dragonsong =
        {
            new("DragonsongRun", "P1 双骑士", "P1"),
            new("DragonsongP1PureOfHeartScenario", "P1.5 纯洁心灵", "P1.5"),
            new("DragonsongThordanCheckpoint", "P2 骑神托尔丹", "P2"),
            new("DragonsongP3DiveFromGraceScenario", "P3 尼德霍格", "P3"),
            new("DragonsongP4EyesScenario", "P4 双眼", "P4"),
            new("DragonsongP45RescueScenario", "P4.5 救援", "P4.5"),
            new("DragonsongP5WrathOfTheHeavensScenario", "P5 骑神再临", "P5"),
            new("DragonsongP6WyrmsbreathScenario", "P6 双龙", "P6"),
            new("DragonsongP7Scenario", "P7 龙神托尔丹", "P7")
        };

        private static readonly PracticeEntry[] Eden =
        {
            new("FruEncounterScenario", "P1 绝命战士", "Fatebreaker"),
            new("FruEncounterScenario.P2", "P2 希瓦·米特隆", "Usurper"),
            new("FruEncounterScenario.Ice", "P2.5 冰晶转场", "Ice"),
            new("FruEncounterScenario.P3", "P3 暗之巫女", "Oracle"),
            new("FruEncounterScenario.P4", "P4 双首领", "Both"),
            new("FruEncounterScenario.P5", "P5 潘多拉", "Pandora")
        };

        internal const string UmadThanks = "感谢ulab妖星项目作者阪鈴对塔塔露的支持！";
        internal const string UmadCredit = "本妖星副本由阪鈴制作。";
        internal const string UmadEquipment = "Lv.100 · i790 防具和首饰 · i795 武器";
        internal const string UmadProfile = "绝妖星练习使用 i790 防具和首饰、i795 武器，含 5% 满队加成、满镶嵌和食物。";
        internal const string UmadAuthorPage = "https://space.bilibili.com/12090746/?spm_id_from=333.788.upinfo.detail.click";
        internal static readonly PracticeEntry[] Umad =
        {
            new("UmadRun", "P1 凯夫卡 · 神像", "P1"),
            new("UmadRun.P2", "P2 神之凯夫卡", "P2"),
            new("UmadRun.P3", "P3 卡奥斯与艾克斯迪司", "P3"),
            new("UmadRun.P4", "P4 凯夫卡的恶作剧", "P4"),
            new("UmadRun.P5", "P5 最终决战", "P5")
        };

        private static readonly PracticeEntry[] Tea =
        {
            new("Tea.P1.LivingLiquid", "P1 有生命活水 · 阶段入口", "P1"),
            new("Tea.P2.BjCc", "P2 残暴正义号 / 巡航驱逐者 · 阶段入口", "P2"),
            // A plain meter stage cannot identify which strategy owns a restart.
            // Leave P3 ambiguous so the picker uses the full active phase id.
            new("Tea.P3.AlexanderPrime.NA", "P3 至尊亚历山大 · NAUR", "P3.NA"),
            new("Tea.P3.AlexanderPrime.CN", "P3 至尊亚历山大 · CN 鱼子酱", "P3.CN"),
            new("Tea.P4.PerfectAlexander", "P4 完美亚历山大 · 阶段入口", "P4"),
        };

        private static PracticeEntry[]? Catalog(string duty)
            => duty == "dragonsong" ? Dragonsong : duty == "fru" ? Eden : duty == "umad" ? Umad : duty == "tea" ? Tea : null;

        internal static PracticeEntry? ForStage(string duty, string? stage)
            => Catalog(duty)?.FirstOrDefault(entry => entry.Stage ==
                (duty == "fru" && stage?.Contains("Oracle") == true ? "Oracle" : stage));

        internal static PracticeEntry? Selected(PracticeEntry[] available, string? phaseId)
        {
            // Earlier plugins reported the first block instead of the whole run.
            if (phaseId == "DragonsongP1KnightsScenario") phaseId = Dragonsong[0].Id;
            return Array.Find(available, entry => entry.Id == phaseId);
        }

        // A custom seed needs the same opening without loading the bookmark's saved seed.
        internal static string WithCustomSeed(DutyInfo? duty, string id)
        {
            if (duty?.available != true || Catalog(duty.id) is not { } catalog ||
                id != catalog[0].Id + ".ResumePractice") return id;
            var resume = duty.phases?.FirstOrDefault(p => p.available && p.id == id);
            if (resume == null) return id;
            var concrete = resume.resumePhaseId;
            if (string.IsNullOrEmpty(concrete))
            {
                // Older plugins only published a display name. Match a complete phase token,
                // including the half-phase suffix, without guessing from an unknown label.
                var words = (resume.name ?? "").Split(new[] { ' ', '·' }, StringSplitOptions.RemoveEmptyEntries);
                concrete = catalog.Skip(1).FirstOrDefault(p => words.Contains(p.Label.Split(' ')[0]))?.Id;
            }
            return Available(duty).FirstOrDefault(e => e.Group == OpeningGroup && e.Id == concrete)?.Id ?? id;
        }

        internal static PracticeEntry[] Available(DutyInfo? duty)
        {
            if (duty?.available != true || duty.phases == null) return Array.Empty<PracticeEntry>();
            var phases = duty.phases.Where(p => p.available).ToArray();
            var catalog = Catalog(duty.id);
            if (catalog == null)
                return phases.Select(p => new PracticeEntry(p.id, p.name)).ToArray();

            var ids = new HashSet<string>(phases.Select(p => p.id), StringComparer.Ordinal);
            var entries = catalog.Where(entry => ids.Contains(entry.Id)).ToList();
            var resumeId = catalog[0].Id + ".ResumePractice";
            var resume = phases.FirstOrDefault(p => p.id == resumeId);
            if (resume != null)
            {
                var label = resume.name.Replace("·阶段验证", "").Replace("·阶段练习", "");
                entries.Add(new PracticeEntry(resume.id, label, group: ResumeGroup));
            }
            return entries.ToArray();
        }
    }

    // Only a changed runtime selection should replace an unsubmitted choice in the desktop picker.
    internal sealed class PracticeEntrySelection
    {
        private string? runtime, duty, phase;

        internal bool Observe(RuntimeSnapshot? snapshot)
        {
            if (snapshot?.runtimeId == runtime && snapshot?.dutyId == duty && snapshot?.phaseId == phase) return false;
            runtime = snapshot?.runtimeId;
            duty = snapshot?.dutyId;
            phase = snapshot?.phaseId;
            return !string.IsNullOrEmpty(duty) && !string.IsNullOrEmpty(phase);
        }
    }
}
