using System.Text.Json;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    [Test]
    public void SeatDispatchRegressionAlternatingAdviceKeepsCompleteHostRows()
    {
        var model = PriorityCacheModel("WAR", out var queries);
        string[] order = ["HEAVY_SWING", "MAIM"];
        string[]? ready = ["HEAVY_SWING"];
        model.SeatCandidates = _ => ready;
        Assert.That(model.RotationActions(null, order).Single().Key, Is.EqualTo("HEAVY_SWING"));
        Assert.That(model.RemoteRowsSaved, Is.Positive);
        ready = null;
        var complete = model.RotationActions(null, order);
        Assert.That(complete.Select(a => a.Key), Is.EquivalentTo(order));
        ready = ["HEAVY_SWING"];
        Assert.That(model.RotationActions(PriorityProfile, order).Single().Key, Is.EqualTo("HEAVY_SWING"));
        ready = [];
        Assert.That(JsonSerializer.Serialize(model.RotationActions(null, order)), Is.EqualTo(JsonSerializer.Serialize(complete)));
        Assert.That(queries.Select(PriorityQueryKind), Is.EqualTo(new[] { "batch:HEAVY_SWING", "batch:HEAVY_SWING,MAIM" }));
        model.Advance(.1);
        ready = ["HEAVY_SWING"];
        model.RotationActions(null, order);
        ready = null;
        model.RotationActions(null, order);
        Assert.That(queries, Has.Count.EqualTo(4));
    }

    [Test]
    public void SeatDispatchRegressionUnusableCandidateRestoresHostOrder()
    {
        var model = PriorityCacheModel("WAR", out var queries);
        string[] order = ["HEAVY_SWING", "MAIM", "UNKNOWN_PRIORITY_KEY"];
        string[] ready = ["HEAVY_SWING"];
        model.SeatCandidates = _ => ready;
        Assert.That(model.RotationActions(null, order).Single().Key, Is.EqualTo("HEAVY_SWING"));
        ready[0] = "UNKNOWN_PRIORITY_KEY";
        var complete = model.RotationActions(null, order);
        Assert.That(complete.Select(a => a.Key), Is.EquivalentTo(new[] { "HEAVY_SWING", "MAIM" }));
        Assert.That(complete.Single(a => a.Key == "HEAVY_SWING").Ready, Is.True);
        var count = queries.Count;
        model.RotationActions(null, order);
        Assert.That(queries, Has.Count.EqualTo(count));
    }
}
