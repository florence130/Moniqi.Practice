using System;
using System.Collections.Generic;
using AnoMech.Scenarios.Top.P2PartySynergy;
using AnoMech.Scenarios.Top.P5Delta;
using AnoMech.Scenarios.Top.P5Omega;
using AnoMech.Scenarios.Top.P5Sigma;
using AnoMech.Scenarios.Top.P6WaveCannon2;
using AnoMech.Multiplayer;

namespace AnoMech.Scenarios.Top;

internal static class TopRegistration
{
    internal static LocalDutyRegistration Local => new("top", game => new TopControlDuty(game, TopRun.BeetleHealth));

    internal static IScenario[] Scenarios() =>
    [
        new TopP2PartySynergyScenario(),
        new TopP5DeltaScenario(),
        new TopP5SigmaScenario(),
        new TopP5OmegaScenario(),
        new TopP6WaveCannon2Scenario(),
    ];

    internal static IScenario[] LocalExercises() =>
    [
        new TopRun(),
        new TopP1StackChasesFire(),
        new TopP1FireChasesStack(),
        new TopPantokratorStackChasesFire(),
        new TopPantokratorFireChasesStack(),
        new TopTwinsOpening(),
        new TopIntermissionOpening(),
        new TopHelloWorldOpening(),
        new TopMonitorOpening(),
        new TopP4Opening(),
        new TopP5Opening(),
        new TopP6Opening(),
    ];

    internal static IEnumerable<ProjectRoomDuty> Rooms()
    {
        foreach (var entry in TopControlDuty.Entries(""))
        {
            var wire = entry.id switch
            {
                TopControlDuty.Opening => 1, TopControlDuty.StackChasesFire => 2, TopControlDuty.FireChasesStack => 3,
                TopControlDuty.PantokratorStack => 4, TopControlDuty.PantokratorFire => 5, TopControlDuty.Twins => 6,
                TopControlDuty.Intermission => 7, TopControlDuty.HelloWorld => 8, TopControlDuty.Monitors => 9,
                TopControlDuty.P4 => 10, TopControlDuty.P5 => 11, TopControlDuty.P6 => 12,
                "TopRun.P5.Delta" => 13, "TopRun.P5.Sigma" => 14, "TopRun.P5.Omega" => 15,
                _ => throw new InvalidOperationException($"Missing room ID for {entry.id}")
            };
            yield return new(0x10100 + wire, "top." + entry.id, "绝欧 · " + entry.name + " (Lv.90)",
                () => TopControlDuty.CreateRun(entry.id, TopRun.BeetleHealth, room: true)!);
        }
    }
}
