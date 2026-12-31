using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Multiplayer;
using AnoMech.Scenarios.Dragonsong.P1Knights;
using AnoMech.Scenarios.Dragonsong.P1PureOfHeart;
using AnoMech.Scenarios.Dragonsong.P2StrengthOfTheWard;
using AnoMech.Scenarios.Dragonsong.P2SanctityOfTheWard;
using AnoMech.Scenarios.Dragonsong.P2SanctityMeteors;
using AnoMech.Scenarios.Dragonsong.P2UltimateEnd;
using AnoMech.Scenarios.Dragonsong.P3DiveFromGrace;
using AnoMech.Scenarios.Dragonsong.P4Eyes;
using AnoMech.Scenarios.Dragonsong.P45Rescue;
using AnoMech.Scenarios.Dragonsong.P5WrathOfTheHeavens;
using AnoMech.Scenarios.Dragonsong.P5DeathOfTheHeavens;
using AnoMech.Scenarios.Dragonsong.P6Dragons;
using AnoMech.Scenarios.Dragonsong.P7DragonKing;

namespace AnoMech.Scenarios.Dragonsong;

internal static class DragonsongRegistration
{
    internal static LocalDutyRegistration Local => new("dragonsong", game => new DragonsongControlDuty(game), PanelName: "龙诗绝境战");

    private static readonly (int WireOffset, string Id, Func<IScenario> Create)[] Openings =
    [
        (0, nameof(DragonsongP1KnightsScenario), static () => new DragonsongP1KnightsScenario()),
        (1, nameof(DragonsongP1PureOfHeartScenario), static () => new DragonsongP1PureOfHeartScenario()),
        (2, nameof(DragonsongP2StrengthOfTheWardScenario), static () => new DragonsongP2StrengthOfTheWardScenario()),
        (3, nameof(DragonsongP2SanctityOfTheWardScenario), static () => new DragonsongP2SanctityOfTheWardScenario()),
        (4, nameof(DragonsongP2SanctityMeteorsScenario), static () => new DragonsongP2SanctityMeteorsScenario()),
        (5, nameof(DragonsongP2UltimateEndScenario), static () => new DragonsongP2UltimateEndScenario()),
        (0, nameof(DragonsongP3DiveFromGraceScenario), static () => new DragonsongP3DiveFromGraceScenario()),
        (0, nameof(DragonsongP4EyesScenario), static () => new DragonsongP4EyesScenario()),
        (0, nameof(DragonsongP45RescueScenario), static () => new DragonsongP45RescueScenario()),
        (0, nameof(DragonsongP5WrathOfTheHeavensScenario), static () => new DragonsongP5WrathOfTheHeavensScenario()),
        (6, nameof(DragonsongP5DeathOfTheHeavensScenario), static () => new DragonsongP5DeathOfTheHeavensScenario()),
        (0, nameof(DragonsongP6WyrmsbreathScenario), static () => new DragonsongP6WyrmsbreathScenario()),
        (7, nameof(DragonsongP6WrothFlamesScenario), static () => new DragonsongP6WrothFlamesScenario()),
        (8, nameof(DragonsongP6TouchdownScenario), static () => new DragonsongP6TouchdownScenario()),
        (0, nameof(DragonsongP7Scenario), static () => new DragonsongP7Scenario()),
    ];

    internal static IEnumerable<IScenario> Scenarios()
    {
        foreach (var opening in Openings) yield return opening.Create();
    }

    internal static IReadOnlyList<IScenario> FromPhase(IPhase phase) =>
        Scenarios().SkipWhile(scenario => scenario.Phase != phase).ToArray();

    internal static IReadOnlyList<IScenario> RescueThroughReturns() =>
        Scenarios().Where(scenario => scenario.Phase == DragonsongZone.Rescue ||
                                     scenario.Phase == DragonsongZone.ThordanReturns).ToArray();

    internal static ProjectRoomDuty Full =>
        new(0x10003, "dragonsong.combat90", "龙诗绝境战 · P1–P7 全程实战 (Lv.90)", () => new RoomDragonsongCombatRun());

    internal static ProjectRoomDuty[] Stages() =>
    [
        new(0x10012, "dragonsong.p2",  "龙诗绝境战 · P2 骑神托尔丹起 (Lv.90)", () => RoomDragonsongCombatRun.FromPhase(DragonsongZone.Thordan, fullThordanOpening: true)),
        new(0x10013, "dragonsong.p3",  "龙诗绝境战 · P3 尼德霍格起 (Lv.90)", () => RoomDragonsongCombatRun.FromPhase(DragonsongZone.Nidhogg)),
        new(0x10014, "dragonsong.p4",  "龙诗绝境战 · P4 双龙眼起 (Lv.90)", () => RoomDragonsongCombatRun.FromPhase(DragonsongZone.Eyes)),
        new(0x10015, "dragonsong.p45", "龙诗绝境战 · P4.5 救援奥尔什方起 (Lv.90)", () => RoomDragonsongCombatRun.FromPhase(DragonsongZone.Rescue)),
        new(0x10016, "dragonsong.p5",  "龙诗绝境战 · P5 伪典托尔丹起 (Lv.90)", () => RoomDragonsongCombatRun.FromPhase(DragonsongZone.ThordanReturns)),
        new(0x10017, "dragonsong.p6",  "龙诗绝境战 · P6 邪龙与圣龙起 (Lv.90)", () => RoomDragonsongCombatRun.FromPhase(DragonsongZone.Dragons)),
        new(0x10018, "dragonsong.p7",  "龙诗绝境战 · P7 龙威骑神起 (Lv.90)", () => RoomDragonsongCombatRun.FromPhase(DragonsongZone.DragonKing)),
    ];

    internal static ProjectRoomDuty Mechanics =>
        new(0x10000, "dragonsong.full", "龙诗绝境战 · P1–P7 纯机制练习", () => new RoomDragonsongRun());

    internal static ProjectRoomDuty Rescue =>
        new(0x10409, "dragonsong.rescueToP5", "龙诗 · P4.5–P5 练习", RoomDragonsongCombatRun.RescueToP5);

    internal static IEnumerable<ProjectRoomDuty> Drills()
    {
        foreach (var opening in Openings)
        {
            if (opening.WireOffset == 0) continue;
            yield return new(0x10400 + opening.WireOffset, "dragonsong.block." + opening.Id,
                "龙诗 · " + opening.Create().DisplayName(), () => RoomDragonsongCombatRun.FromBlock(opening.Create()));
        }
    }
}
