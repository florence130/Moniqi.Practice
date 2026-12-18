using System.Text.Json;
using AnoMech.Multiplayer;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    [Test]
    public void SeatDispatchHostReuseChecksLateAdviceAndRestoresFullOrderOnDisconnect()
    {
        var model = PriorityCacheModel("WAR", out var queries);
        string[] order = ["FELL_CLEAVE", "HEAVY_SWING", "MAIM"];
        var feed = new MultiplayerManager.SeatFeed(Guid.NewGuid(), Guid.NewGuid(), "priority-cache-WAR-90") { Sent = 100 };
        var connected = true;
        model.SeatCandidates = state => feed.Candidates(state, 150, connected);
        var full = model.RotationActions(null, order);
        Assert.That(full.Single(a => a.Key == "FELL_CLEAVE").Ready, Is.False);
        var before = model.Snapshot.GetRawText();
        var reply = new SeatChoicesMessage(feed.Owner, feed.Pull, feed.Stream, feed.TakeBatch().Serial,
            SeatRotation.Fingerprint(model.Snapshot), ["FELL_CLEAVE", "RAMPART"]);
        // A matching fingerprint cannot grant gauge or add a button outside the host's order.
        Assert.That(feed.Accept(reply, 120), Is.True);
        Assert.That(JsonSerializer.Serialize(model.RotationActions(null, order)), Is.EqualTo(JsonSerializer.Serialize(full)));
        Assert.That(feed.Accept(reply with { Serial = feed.TakeBatch().Serial, Keys = ["HEAVY_SWING"] }, 140), Is.True);
        Assert.That(model.RotationActions(null, order).Single().Key, Is.EqualTo("HEAVY_SWING"));
        connected = false;
        Assert.That(JsonSerializer.Serialize(model.RotationActions(null, order)), Is.EqualTo(JsonSerializer.Serialize(full)));
        Assert.That(queries.Select(PriorityQueryKind), Is.EqualTo(new[] { "batch:FELL_CLEAVE,HEAVY_SWING,MAIM" }));
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
    }

    [Test]
    public void SeatDispatchHostReuseExpandsOnlyTheSelectedDanceButton()
    {
        var model = PriorityCacheModel("DNC", out var queries);
        Assert.That(engine.Dispatch(new { op = "press", id = "priority-cache-DNC-90", action = "STANDARD_STEP", sequence = "start" })
            .GetProperty("accepted").GetBoolean(), Is.True);
        model.Advance(1.6);
        string[] order = ["CASCADE", "FOUNTAIN"];
        var full = model.ActionsForPriority(PriorityProfile, order);
        model.SeatCandidates = _ => ["CASCADE"];
        var narrowed = model.RotationActions(null, order);
        Assert.That(narrowed.Select(a => a.Key), Is.EquivalentTo(new[] { "CASCADE", "EMBOITE" }));
        Assert.That(JsonSerializer.Serialize(narrowed), Is.EqualTo(JsonSerializer.Serialize(OriginalPriorityProjection(full, ["CASCADE"]))));
        Assert.That(queries.Select(PriorityQueryKind), Is.EqualTo(new[] { "batch:CASCADE,FOUNTAIN" }));
    }

    [Test]
    public void SeatDispatchHostReuseRequiresCoverageAndCurrentRevision()
    {
        var model = PriorityCacheModel("WAR", out var queries);
        string[] order = ["HEAVY_SWING", "MAIM"];
        model.ActionsForPriority(PriorityProfile, ["MAIM"]);
        model.SeatCandidates = _ => ["HEAVY_SWING"];
        Assert.That(model.RotationActions(null, order).Single().Key, Is.EqualTo("HEAVY_SWING"));
        model.ActionsForPriority(PriorityProfile, order);
        model.Advance(.1);
        Assert.That(model.RotationActions(null, order).Single().Key, Is.EqualTo("HEAVY_SWING"));
        model.SeatCandidates = null;
        Assert.That(model.RotationActions(null, order).Select(a => a.Key), Is.EquivalentTo(order));
        Assert.That(queries.Select(PriorityQueryKind), Is.EqualTo(new[] {
            "batch:MAIM", "batch:HEAVY_SWING", "batch:HEAVY_SWING,MAIM", "batch:HEAVY_SWING", "batch:HEAVY_SWING,MAIM" }));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void SeatDispatchHostReuseProjectsLiveMetadataAndNeedsRevision(bool cached)
    {
        var area = false;
        var model = PriorityCacheModel("WHM", out var queries, cached: cached, metadata: action => new(action, 30, 5,
            CanTargetSelf: true, CanTargetParty: true, CanTargetHostile: false, CastType: area ? (byte)2 : (byte)1,
            EffectRange: 10, HasTargetPermissions: true));
        string[] order = ["CURE_II", "CURE"];
        Assert.That(model.ActionsForPriority(PriorityProfile, order).Single(a => a.Key == "CURE_II").AoeHeal, Is.False);
        model.SeatCandidates = _ => ["CURE_II"];
        area = true;
        Assert.That(model.RotationActions(null, order).Single().AoeHeal, Is.True);
        area = false;
        Assert.That(model.RotationActions(null, order).Single().AoeHeal, Is.False);
        Assert.That(queries, Has.Count.EqualTo(cached ? 1 : 3));
    }
}
