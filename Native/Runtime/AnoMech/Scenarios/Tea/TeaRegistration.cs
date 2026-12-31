using System;
using System.Collections.Generic;
using AnoMech.Scenarios.Tea.P3AlexanderPrime;
using AnoMech.Multiplayer;

namespace AnoMech.Scenarios.Tea;

internal static class TeaRegistration
{
    internal static LocalDutyRegistration Local => new("tea", game => new TeaControlDuty(game));

    internal static IScenario[] Scenarios() =>
    [
        new TeaP1OpeningScenario(),
        new TeaP2OpeningScenario(),
        new TeaP3AlexanderPrimeScenario(),
        new TeaP4OpeningScenario(),
    ];

    internal static IEnumerable<ProjectRoomDuty> Rooms()
    {
        foreach (var entry in TeaControlDuty.Entries())
        {
            var wire = entry.id switch
            {
                TeaControlDuty.P1 => 1, TeaControlDuty.P2 => 2, TeaControlDuty.P3Na => 3,
                TeaControlDuty.P3Cn => 4, TeaControlDuty.P4 => 5,
                _ => throw new InvalidOperationException($"Missing room ID for {entry.id}")
            };
            yield return new(0x10200 + wire, "tea." + entry.id, "绝亚 · " + entry.name + " (Lv.80)",
                () => entry.id is TeaControlDuty.P3Na or TeaControlDuty.P3Cn
                    ? new RoomTeaPrime { OpeningId = entry.id }
                    : new RoomTeaOpening(entry.id));
        }
    }
}
