using System.Text.Json;
using AnoMech.Control;
using AnoMech.Multiplayer;

namespace AnoMech.Tests;

public sealed class SeatDispatchRegressionTests
{
    [Test]
    public void EncodedRequestsSurviveDocumentDisposalAndReplayOnlyWrites()
    {
        using var engine = new EmbeddedJobEngine();
        var feed = new MultiplayerManager.SeatFeed(Guid.NewGuid(), Guid.NewGuid(), "seat");
        using (var doc = JsonDocument.Parse("""{"op":"create","id":"seat","job":"WAR","level":90}"""))
            feed.Dispatch(engine, doc.RootElement);
        feed.Dispatch(engine, new { op = "actions", id = "seat" });
        var state = feed.Dispatch(engine, new { op = "advance", id = "seat", seconds = .25 });
        Assert.That(engine.DispatchRevision, Is.EqualTo(3));
        var batch = feed.TakeBatch();
        Assert.That(batch.Inputs.Select(i => i.GetProperty("op").GetString()), Is.EqualTo(new[] { "create", "advance" }));
        using var peer = new SeatRotation();
        Assert.That(peer.Apply(batch, feed.Owner, 100, assisted: false), Is.Null);
        Assert.That(peer.Snapshot.GetProperty("time").GetDouble(), Is.EqualTo(state.GetProperty("time").GetDouble()));
        Assert.That(SeatRotation.Fingerprint(peer.Snapshot), Is.EqualTo(SeatRotation.Fingerprint(state)));
    }

    [Test]
    public void GapSuspendsAdviceUntilCatchUpEvenInsideAnswerThrottle()
    {
        var feed = new MultiplayerManager.SeatFeed(Guid.NewGuid(), Guid.NewGuid(), "seat");
        using var peer = new SeatRotation();
        feed.Sent = 1000;
        feed.Inputs.Add(JsonSerializer.SerializeToElement(new { op = "create", id = "seat", job = "WAR", level = 90 }));
        var first = peer.Apply(feed.TakeBatch(), feed.Owner, 1010)!;
        Assert.That(feed.Accept(first, 1020), Is.True);
        Assert.That(feed.Candidates(peer.Snapshot, 1030, true), Is.Not.Empty);
        for (int i = 0; i < 2; i++)
        {
            feed.Sent += 100;
            feed.Inputs.Add(JsonSerializer.SerializeToElement(new { op = "advance", id = "seat", seconds = .1 }));
            var batch = feed.TakeBatch();
            if (i == 1) Assert.That(peer.RequestGap(batch, 1210), Is.True);
        }
        var replay = feed.Replay(peer.Expected(feed.Stream), 1220).ToArray();
        Assert.That(feed.Candidates(peer.Snapshot, 1221, true), Is.Null);
        Assert.That(feed.Accept(first with { Serial = 2 }, 1222), Is.False);
        Assert.That(peer.Apply(replay[0], feed.Owner, 1230), Is.Null);
        var recovered = peer.Apply(replay[1], feed.Owner, 1231)!;
        Assert.That(feed.Accept(recovered, 1240), Is.True);
        Assert.That(feed.Candidates(peer.Snapshot, 1241, true), Is.Not.Empty);
        Assert.That(feed.Candidates(peer.Snapshot, 1242, false), Is.Null);
        Assert.That(feed.Accept(recovered, 1243), Is.False);
        Assert.That(feed.Candidates(peer.Snapshot, 1244, true), Is.Null);
    }

    [Test]
    public void StaleRepliesCannotRefreshAdviceAfterReconnectOrSerialDrift()
    {
        var feed = new MultiplayerManager.SeatFeed(Guid.NewGuid(), Guid.NewGuid(), "seat") { Sent = 100 };
        var state = JsonSerializer.SerializeToElement(new { sourceCanAct = true, resources = Array.Empty<int>(), cooldowns = Array.Empty<int>() });
        var reply = new SeatChoicesMessage(feed.Owner, feed.Pull, feed.Stream, feed.TakeBatch().Serial,
            SeatRotation.Fingerprint(state), ["HEAVY_SWING"]);
        Assert.That(feed.Accept(reply, 110, lastHello: 105), Is.False);
        Assert.That(feed.Accept(reply with { Stream = Guid.NewGuid() }, 110), Is.False);
        Assert.That(feed.Accept(reply, 110), Is.True);
        Assert.That(feed.Candidates(state, 120, true, lastHello: 115), Is.Null);
        Assert.That(feed.Candidates(state, 651, true), Is.Null);
        feed.Sent = 700;
        var late = reply with { Serial = feed.TakeBatch().Serial };
        Assert.That(feed.Accept(late, 1251), Is.False);
        feed.Sent = 1300;
        var fresh = reply with { Serial = feed.TakeBatch().Serial };
        Assert.That(feed.Accept(fresh, 1310), Is.True);
        Assert.That(feed.Candidates(state, 1320, true), Is.Not.Empty);
        var changed = JsonSerializer.SerializeToElement(new { sourceCanAct = false, resources = Array.Empty<int>(), cooldowns = Array.Empty<int>() });
        Assert.That(feed.Candidates(changed, 1321, true), Is.Null);
        for (int i = 0; i < 6; i++) feed.TakeBatch();
        Assert.That(feed.Candidates(state, 1330, true), Is.Null);
    }
}
