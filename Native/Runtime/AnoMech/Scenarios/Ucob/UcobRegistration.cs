using AnoMech.Scenarios.Ucob.P5Exaflares;

namespace AnoMech.Scenarios.Ucob;

internal static class UcobRegistration
{
    internal static IScenario[] Scenarios() =>
    [
        new UcobP5ExaflaresScenario(),
    ];
}
