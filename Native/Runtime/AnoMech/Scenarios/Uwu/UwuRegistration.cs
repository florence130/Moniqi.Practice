using AnoMech.Scenarios.Uwu.UltimatePredation;
using AnoMech.Scenarios.Uwu.UltimateSuppression;
using AnoMech.Multiplayer;

namespace AnoMech.Scenarios.Uwu;

internal static class UwuRegistration
{
    internal static IScenario[] Scenarios() =>
    [
        new UwuGarudaOpening(),
        new UwuGarudaThermal(),
        new UltimatePredationScenario(),
        new UltimateSuppressionScenario(),
    ];

    internal static ProjectRoomDuty Legacy =>
        new(0x10002, "uwu.garuda-thermal", "究极神兵 · 迦楼罗觉醒", () => new UwuGarudaThermal(), Listed: false);
}
