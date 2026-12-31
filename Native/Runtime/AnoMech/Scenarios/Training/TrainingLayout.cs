using System;
using System.Collections.Generic;

namespace AnoMech.Scenarios.Training;

internal readonly record struct TrainingLayout(int Level, int Count, bool Movement, bool CloseRange)
{
    internal static string Id(int count) => "dummies" + count;
    internal static string Prefix(int level) => level switch { 90 => "lv90.", 80 => "lv80.", _ => "" };
    internal static int RequestedLevel(string? id) => id?.StartsWith(Prefix(90), StringComparison.Ordinal) == true ? 90 :
        id?.StartsWith(Prefix(80), StringComparison.Ordinal) == true ? 80 : 0;

    internal string LocalId => Prefix(Level) + (Movement ? "movement1" : CloseRange ? "close1" : Id(Count));
    internal int RoomId => Movement ? 7 : CloseRange ? 6 : Count;
    internal string Name => Movement ? "移动木人" : CloseRange ? "近距离木人" : $"{Count} 个木人";

    internal static IEnumerable<TrainingLayout> All(int level, IReadOnlyList<int> counts)
    {
        foreach (var count in counts) yield return new(level, count, false, false);
        yield return new(level, 1, false, true);
        yield return new(level, 1, true, false);
    }

    internal static TrainingLayout? Parse(string id, IReadOnlyList<int> counts)
    {
        foreach (var layout in All(RequestedLevel(id), counts))
            if (layout.LocalId == id) return layout;
        return null;
    }

    // An unprefixed entry follows the selected equipment profile, including the i735 default.
    internal TrainingScenario CreateScenario(byte selectedLevel) => selectedLevel == 80
        ? new Training80Scenario(Count, Movement) { UsesSelectedProfile = true, CloseRange = this.CloseRange }
        : new TrainingScenario(Count, selectedLevel, Movement) { UsesSelectedProfile = true, CloseRange = this.CloseRange };
}
