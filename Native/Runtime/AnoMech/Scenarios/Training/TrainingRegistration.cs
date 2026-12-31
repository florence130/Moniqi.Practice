using System.Collections.Generic;
using AnoMech.Multiplayer;

namespace AnoMech.Scenarios.Training;

internal static class TrainingRegistration
{
    internal static LocalDutyRegistration Local => new("training", game => new TrainingControlDuty(game), Last: true);

    internal static IEnumerable<ProjectRoomDuty> Rooms()
    {
        foreach (byte level in new byte[] { 100, 90, 80 })
        foreach (var layout in TrainingLayout.All(level, TrainingScenario.Counts))
            yield return new(0x10300 + level * 8 + layout.RoomId, $"training.{level}.{layout.RoomId}",
                $"木人 · {level} 级 · {layout.Name}", () => CreateRoomScenario(layout));
    }

    private static TrainingScenario CreateRoomScenario(TrainingLayout layout) => layout.Level == 80
        ? new RoomTraining80Scenario(layout.Count, layout.Movement) { UsesSelectedProfile = true, CloseRange = layout.CloseRange }
        : new RoomTrainingScenario(layout.Count, checked((byte)layout.Level), layout.Movement)
            { UsesSelectedProfile = true, CloseRange = layout.CloseRange };
}
