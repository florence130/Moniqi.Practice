using System;
using System.Collections.Generic;
using AnoMech.Scenarios.Fru.P2DiamondDust;
using AnoMech.Scenarios.Fru.P2LightRampant;
using AnoMech.Scenarios.Fru.P3Apocalypse;
using AnoMech.Scenarios.Fru.P3UltimateRelativity;
using AnoMech.Scenarios.Fru.P4CrystallizeTime;
using AnoMech.Scenarios.Fru.P4DarklitDragonsong;
using AnoMech.Scenarios.Fru.P5FulgentBlade;
using AnoMech.Scenarios.Fru.P5ParadiseRegained;
using AnoMech.Scenarios.Fru.Encounter;
using AnoMech.Multiplayer;

namespace AnoMech.Scenarios.Fru;

internal static class FruRegistration
{
    internal static LocalDutyRegistration Local => new("fru", game => new FruControlDuty(game),
        RequiresEquipped100: phase => phase?.StartsWith(nameof(FruEncounterScenario), StringComparison.Ordinal) == true);

    private static readonly (int WireOffset, string Id, Func<IScenario> Create)[] Openings =
    [
        (1, nameof(FruP2DiamondDustScenario), static () => new FruP2DiamondDustScenario()),
        (2, nameof(FruP2LightRampantScenario), static () => new FruP2LightRampantScenario()),
        (3, nameof(FruP3UltimateRelativityScenario), static () => new FruP3UltimateRelativityScenario()),
        (4, nameof(FruP3ApocalypseScenario), static () => new FruP3ApocalypseScenario()),
        (5, nameof(FruP4DarklitDragonsongScenario), static () => new FruP4DarklitDragonsongScenario()),
        (6, nameof(FruP4CrystallizeTimeScenario), static () => new FruP4CrystallizeTimeScenario()),
        (7, nameof(FruP5FulgentBladeScenario), static () => new FruP5FulgentBladeScenario()),
        (8, nameof(FruP5ParadiseRegainedScenario), static () => new FruP5ParadiseRegainedScenario()),
    ];

    internal static IEnumerable<IScenario> Scenarios()
    {
        foreach (var opening in Openings) yield return opening.Create();
    }

    internal static ProjectRoomDuty Full =>
        new(0x10021, "fru.full", "伊甸绝境战 · P1–P5 全程实战 (Lv.100)", () => new FruEncounterScenario());

    internal static ProjectRoomDuty[] Stages() =>
    [
        new(0x10022, "fru.p2",   "伊甸绝境战 · P2 希瓦·米特隆起 (Lv.100)", () => FruEncounterScenario.FromStage(EdenPhase.Usurper)),
        new(0x10023, "fru.p25",  "伊甸绝境战 · P2.5 永久冰晶起 (Lv.100)", () => FruEncounterScenario.FromStage(EdenPhase.Ice)),
        new(0x10024, "fru.p3",   "伊甸绝境战 · P3 暗之巫女起 (Lv.100)", () => FruEncounterScenario.FromStage(EdenPhase.Oracle)),
        new(0x10025, "fru.p4",   "伊甸绝境战 · P4 双首领起 (Lv.100)", () => FruEncounterScenario.FromStage(EdenPhase.Both)),
        new(0x10026, "fru.p5",   "伊甸绝境战 · P5 潘多拉起 (Lv.100)", () => FruEncounterScenario.FromStage(EdenPhase.Pandora)),
    ];

    internal static IEnumerable<ProjectRoomDuty> Drills()
    {
        foreach (var opening in Openings)
        {
            yield return new(0x10500 + opening.WireOffset, "fru.drill." + opening.Id,
                "伊甸 · 专项 · " + opening.Create().DisplayName(), opening.Create);
        }
    }
}
