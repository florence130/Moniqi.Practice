using System.Text.Json;
using AnoMech.Multiplayer;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    [Test]
    public void SeatDispatchColdFallbackRejectsUnavailableAdviceAndRestoresEveryHostKey()
    {
        var model = PriorityCacheModel("WAR", out var queries);
        string[] order = ["FELL_CLEAVE", "HEAVY_SWING", "MAIM"];
        var feed = new MultiplayerManager.SeatFeed(Guid.NewGuid(), Guid.NewGuid(), "priority-cache-WAR-90") { Sent = 100 };
        var reply = new SeatChoicesMessage(feed.Owner, feed.Pull, feed.Stream, feed.TakeBatch().Serial,
            SeatRotation.Fingerprint(model.Snapshot), ["FELL_CLEAVE", "RAMPART"]);
        Assert.That(feed.Accept(reply, 120), Is.True);
        model.SeatCandidates = state => feed.Candidates(state, 140, connected: true);

        var restored = model.RotationActions(null, order);
        Assert.That(queries.Select(PriorityQueryKind), Is.EqualTo(new[] {
            "batch:FELL_CLEAVE", "batch:FELL_CLEAVE,HEAVY_SWING,MAIM" }));
        Assert.That(restored.Select(action => action.Key), Is.EquivalentTo(order));
        Assert.That(restored.Single(action => action.Key == "FELL_CLEAVE").Ready, Is.False);
        Assert.That(restored.Single(action => action.Key == "HEAVY_SWING").Ready, Is.True);
        Assert.That(model.RemoteRowsSaved, Is.Zero);

        model.SeatCandidates = state => feed.Candidates(state, 150, connected: false);
        Assert.That(JsonSerializer.Serialize(model.RotationActions(null, order)), Is.EqualTo(JsonSerializer.Serialize(restored)));
        Assert.That(queries, Has.Count.EqualTo(2));
        model.Advance(.1);
        Assert.That(model.RotationActions(null, order).Select(action => action.Key), Is.EquivalentTo(order));
        Assert.That(queries, Has.Count.EqualTo(3));
        Assert.That(PriorityQueryKind(queries.Last()), Is.EqualTo("batch:FELL_CLEAVE,HEAVY_SWING,MAIM"));
    }
}
