using AnoMech.Multiplayer;
using AnoMech.Scenarios.Training;

namespace AnoMech.Tests;

public sealed class TrainingLayoutTests
{
    [TestCase(100)]
    [TestCase(90)]
    [TestCase(80)]
    public void LocalAndRoomLayoutsShareCountsMovementAndRange(int level)
    {
        var rooms = ProjectRoomDuty.All.Where(room => room.Id.StartsWith($"training.{level}.", StringComparison.Ordinal))
            .ToDictionary(room => room.WireId);
        var layouts = TrainingLayout.All(level, TrainingScenario.Counts).ToArray();
        Assert.That(layouts.Length, Is.EqualTo(5));
        Assert.That(rooms.Count, Is.EqualTo(layouts.Length));
        foreach (var layout in layouts)
        {
            var parsed = TrainingLayout.Parse(layout.LocalId, TrainingScenario.Counts);
            Assert.That(parsed, Is.EqualTo(layout with { Level = level == 100 ? 0 : level }));
            var local = layout.CreateScenario((byte)level);
            var room = (TrainingScenario)rooms[0x10300 + level * 8 + layout.RoomId].Create();
            Assert.That((room.Level, room.Name, room.CloseRange, room.UsesSelectedProfile),
                Is.EqualTo((local.Level, local.Name, local.CloseRange, true)), layout.LocalId);
        }
    }

    [TestCase("dummies2")]
    [TestCase("lv100.dummies1")]
    [TestCase("lv90.lv80.close1")]
    [TestCase("lv80.movement3")]
    public void UnknownIdsAreRejected(string id) =>
        Assert.That(TrainingLayout.Parse(id, TrainingScenario.Counts), Is.Null);
}
