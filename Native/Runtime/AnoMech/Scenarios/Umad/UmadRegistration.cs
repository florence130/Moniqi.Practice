using AnoMech.Scenarios.Umad.P1TeleTrouncing;
using AnoMech.Scenarios.Umad.P2Forsaken;
using AnoMech.Scenarios.Umad.P3BlackHole;
using AnoMech.Scenarios.Umad.P3LimitCut;
using AnoMech.Scenarios.Umad.P4KefkaSays;
using AnoMech.Scenarios.Umad.P5Celestriad;
using AnoMech.Scenarios.Umad.P5Exaflares;
using AnoMech.Scenarios.Umad.P5Flood;
using AnoMech.Multiplayer;

namespace AnoMech.Scenarios.Umad;

internal static class UmadRegistration
{
    internal static LocalDutyRegistration Local => new("umad", game => new UmadControlDuty(game), RequiresEquipped100: _ => true);

    internal static IScenario[] Scenarios() =>
    [
        new UmadP1TeleTrouncingScenario(),
        new UmadP2ForsakenScenario(),
        new UmadP3LimitCutScenario(),
        new UmadP3BlackHoleScenario(),
        new UmadP4KefkaSaysScenario(),
        new UmadP5FloodScenario(),
        new UmadP5CelestriadScenario(),
        new UmadP5ExaflaresScenario(),
        new UmadP5ForsakenNull(),
    ];

    internal static ProjectRoomDuty[] Rooms() =>
    [
        new(0x10031, "umad.full", "绝妖星乱舞 · P1–P5 全程实战 (Lv.100)", () => new UmadRun()),
        new(0x10032, "umad.p2", "绝妖星乱舞 · P2 神之凯夫卡起 (Lv.100)", () => new UmadRun(2)),
        new(0x10033, "umad.p3", "绝妖星乱舞 · P3 双神起 (Lv.100)", () => new UmadRun(3)),
        new(0x10034, "umad.p4", "绝妖星乱舞 · P4 凯夫卡的恶作剧起 (Lv.100)", () => new UmadRun(4)),
        new(0x10035, "umad.p5", "绝妖星乱舞 · P5 最终决战起 (Lv.100)", () => new UmadRun(5)),
    ];
}
