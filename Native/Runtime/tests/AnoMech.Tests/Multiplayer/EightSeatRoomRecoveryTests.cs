using System.Text.Json;
using AnoMech.Control;
using AnoMech.Multiplayer;

namespace AnoMech.Tests;

public sealed class EightSeatRoomRecoveryTests
{
    [Test]
    public void MixedSeatsMatchHostAcrossThirtySecondsAndRecoverLostSkillBatch()
    {
        // Local PLD plus the seven remote jobs from EightSeatRoomSyncTests, in party order.
        string[] jobs = ["PLD", "WAR", "AST", "SGE", "DRG", "NIN", "BRD", "BLM"];
        static bool Assisted(int slot) => slot is 1 or 4 or 6;
        const int lostSlot = 1, lostBatch = 5, seconds = 3;
        using var host = new EmbeddedJobEngine();
        var probes = host.Dispatch(new { op = "catalog" }).GetProperty("jobs").EnumerateArray()
            .ToDictionary(row => row.GetProperty("job").GetString()!, row => row.GetProperty("probeAction").GetString()!);
        var pull = Guid.NewGuid();
        var feeds = jobs.Skip(1).Select(job => new MultiplayerManager.SeatFeed(Guid.NewGuid(), pull, job)).ToArray();
        var peers = feeds.Select(_ => new SeatRotation()).ToArray();
        JsonElement missedState = default;
        try
        {
            // Interleave all seats on one host engine. Only the owner clocks run independently.
            for (int round = 1; round <= 10; round++)
            for (int slot = 0; slot < jobs.Length; slot++)
            {
                var id = jobs[slot];
                var context = $"{id} batch {round}";
                var feed = slot == 0 ? null : feeds[slot - 1];
                JsonElement Dispatch(object input) => feed == null ? host.Dispatch(input) : feed.Dispatch(host, input);
                if (round == 1) Dispatch(new { op = "create", id, job = id, level = 90 });
                if (round is 2 or lostBatch or 8)
                {
                    var result = Dispatch(new { op = "press", id, action = probes[id], sequence = context });
                    Assert.That(result.GetProperty("accepted").GetBoolean(), Is.True, context);
                }
                var state = Dispatch(new { op = "advance", id, seconds });
                Assert.That(state.GetProperty("time").GetDouble(), Is.EqualTo(round * seconds).Within(1e-6), context);
                if (feed == null) continue;

                var peer = peers[slot - 1];
                var assisted = Assisted(slot);
                var now = feed.Sent = round * seconds * 1000L;
                var batch = feed.TakeBatch();
                Assert.That(batch.Serial, Is.EqualTo(round), context);
                if (slot == lostSlot && round == lostBatch)
                {
                    missedState = state;
                    continue; // Sent and retained by the host, never delivered to this owner.
                }

                var gap = peer.RequestGap(batch, now + 10);
                Assert.That(gap, Is.EqualTo(slot == lostSlot && round == lostBatch + 1), context);
                if (gap)
                {
                    var missing = peer.Expected(batch.Stream);
                    Assert.That(missing, Is.EqualTo(lostBatch));
                    var replay = feed.Replay(missing, now + 20).ToArray();
                    Assert.That(replay.Select(b => b.Serial), Is.EqualTo(new[] { lostBatch, round }));
                    Assert.That(feed.Candidates(state, now + 21, true), Is.Null);
                    Assert.That(peer.Apply(replay[0], feed.Owner, now + 30, assisted), Is.Null);
                    Assert.That(JsonElement.DeepEquals(peer.Snapshot, missedState), Is.True, "Lost skill replay");
                    batch = replay[1];
                }

                var answer = peer.Apply(batch, feed.Owner, now + 40, assisted);
                Assert.That(peer.Expected(feed.Stream), Is.EqualTo(round + 1), context);
                Assert.That(JsonElement.DeepEquals(peer.Snapshot, state), Is.True, context);
                if (!assisted)
                {
                    Assert.That(answer, Is.Null, context);
                    continue;
                }

                Assert.That(answer, Is.Not.Null, context);
                Assert.That(feed.Accept(answer!, now + 50), Is.True, context);
                var candidates = feed.Candidates(state, now + 60, true);
                var reference = host.Dispatch(new { op = "seatCandidates", id }).GetProperty("keys");
                Assert.That(candidates, Is.Not.Null.And.Not.Empty, context);
                Assert.That(candidates, Is.EqualTo(reference.EnumerateArray().Select(key => key.GetString()!)), context);
            }
        }
        finally
        {
            foreach (var peer in peers) peer.Dispose();
        }
    }
}
