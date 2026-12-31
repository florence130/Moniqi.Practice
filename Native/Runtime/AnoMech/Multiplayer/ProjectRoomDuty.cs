using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Scenarios;

namespace AnoMech.Multiplayer;

// Stable room IDs occupy their own range, independent of catalog order and translated titles.
internal sealed record ProjectRoomDuty(int WireId, string Id, string Title, Func<IScenario> Create, bool Listed = true)
{
    internal static readonly IReadOnlyList<ProjectRoomDuty> All = ScenarioFamilies.Rooms();
    internal static readonly IReadOnlyList<ProjectRoomDuty> ListedDuties = All.Where(duty => duty.Listed).ToArray();
    private static readonly Dictionary<int, ProjectRoomDuty> ByWire = All.ToDictionary(duty => duty.WireId);

    internal static ProjectRoomDuty? FromWire(int value) => ByWire.GetValueOrDefault(value);
}
