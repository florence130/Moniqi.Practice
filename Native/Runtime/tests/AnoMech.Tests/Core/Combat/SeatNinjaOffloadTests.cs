using System.Text.Json;
using AnoMech.Core.Combat;
using AnoMech.Multiplayer;
using AnoMech.Scenarios.Dragonsong;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    [Test, Category("PriorityExactKey")]
    public void LocalNinjaUsesTheSameOpenerAndSignRowsAsTheCompleteCatalog()
    {
        var model = PriorityCacheModel("NIN", out var queries);
        string[] expected = ["TEN", "CHI", "JIN", "SUITON"];
        for (var i = 0; i < expected.Length; ++i)
        {
            queries.Clear();
            model.SeatCandidates = null;
            var selected = PlayerPolicyAction(model);
            Assert.That(selected?.Key, Is.EqualTo(expected[i]));
            var query = i == 0 ? "batch:BUNSHIN,TEN" : "key:" + expected[i];
            Assert.That(queries.Select(PriorityQueryKind), Is.EqualTo(new[] { query }));
            model.SeatCandidates = _ => null;
            var reference = PlayerPolicyAction(model);
            Assert.That(queries.Select(PriorityQueryKind), Is.EqualTo(new[] { query, "full" }));
            Assert.That(JsonSerializer.Serialize(selected), Is.EqualTo(JsonSerializer.Serialize(reference)));
            if (i == expected.Length - 1) break;
            var sign = expected[i];
            Assert.That(model.Press(sign, sign, [model.SourceActor], true, true, [model.SourceActor], (ushort)(i + 1)), Is.True);
            Assert.That(model.CompleteInput(sign), Is.True);
            model.Advance(.8, false);
        }
    }

    [Test, Category("SeatNinjaOffload")]
    public void SeatNinjaOffloadReplaysOwnerSignsAndMatchesFullHostRows()
    {
        const string id = "seat-ninja-90";
        var feed = new MultiplayerManager.SeatFeed(Guid.NewGuid(), Guid.NewGuid(), id);
        using var peer = new SeatRotation();
        var reads = new List<(string Query, int Rows, int Characters)>();
        JsonElement Dispatch(object request)
        {
            var input = JsonSerializer.SerializeToElement(request);
            var result = feed.Dispatch(engine, input);
            if (input.GetProperty("op").ValueEquals("actions"))
                reads.Add((PriorityQueryKind(input), result.GetProperty("actions").GetArrayLength(), result.GetRawText().Length));
            return result;
        }
        fake.BattleCharas.Player.ClassJob = 30;
        Assert.That(transport.TryBind(game.Player!, out var source), Is.True);
        Assert.That(NpcCombatPresets.TryGet(30, out var preset), Is.True);
        var model = new CombatJobModelBridge(Dispatch, transport, action => new(action, 100, 1, CanTargetSelf: true), results.Add,
            id, "NIN", source!, preset!.Profile, preset.Action.Formula, new { procMode = "Never" },
            localPlayer: true, sourceRevision: () => engine.SessionRevision(id));
        bridges.Add(model);
        model.SetFriendlyParty([source!]);
        string[] expected = ["TEN", "CHI", "JIN", "SUITON"];
        for (var step = 0; step < expected.Length; step++)
        {
            feed.Sent = 100 + step * 800;
            var reply = peer.Apply(feed.TakeBatch(), feed.Owner, feed.Sent + 10);
            Assert.That(reply, Is.Not.Null, expected[step]);
            Assert.That(reply!.Keys, Does.Contain(expected[step]));
            Assert.That(feed.Accept(reply, feed.Sent + 20), Is.True);
            model.SeatCandidates = state => feed.Candidates(state, feed.Sent + 30, true);
            reads.Clear();
            var chosen = PlayerPolicyAction(model);
            Assert.That(chosen?.Key, Is.EqualTo(expected[step]));
            var narrow = reads.Single();
            Assert.That(narrow.Query, Is.EqualTo(step == 0 ? "batch:BUNSHIN,TEN" : "key:" + expected[step]));
            Assert.That(narrow.Rows, Is.EqualTo(step == 0 ? 2 : 1));

            // A disconnected seat must always execute the complete host fallback.
            model.SeatCandidates = _ => null;
            var baseline = PlayerPolicyAction(model);
            Assert.That(JsonSerializer.Serialize(chosen), Is.EqualTo(JsonSerializer.Serialize(baseline)));
            Assert.That(reads, Has.Count.EqualTo(2));
            var full = reads.Last();
            Assert.That(full.Query, Is.EqualTo("full"));
            Assert.That(narrow.Characters, Is.LessThan(full.Characters));
            TestContext.Out.WriteLine($"{expected[step]} rows {full.Rows}->{narrow.Rows}, JSON chars {full.Characters}->{narrow.Characters}");
            if (step == expected.Length - 1) break;
            Assert.That(model.Press(expected[step], expected[step], [source!], true, true, [source!], (ushort)(step + 1)), Is.True);
            Assert.That(model.CompleteInput(expected[step]), Is.True);
            model.Advance(.8, false);
        }
    }

    [Category("SeatNinjaOffload")]
    [TestCase("disconnect")]
    [TestCase("expired")]
    [TestCase("mismatch")]
    [TestCase("omitted")]
    [TestCase("unavailable")]
    public void SeatNinjaOffloadInvalidOrPartialAdviceCannotReplaceHostOpener(string reason)
    {
        var model = PriorityCacheModel("NIN", out var queries);
        var feed = new MultiplayerManager.SeatFeed(Guid.NewGuid(), Guid.NewGuid(), "priority-cache-NIN-90") { Sent = 100 };
        var hash = SeatRotation.Fingerprint(model.Snapshot);
        string[] keys = reason switch { "omitted" => ["SPINNING_EDGE"], "unavailable" => ["BUNSHIN"], _ => ["TEN"] };
        var reply = new SeatChoicesMessage(feed.Owner, feed.Pull, feed.Stream, feed.TakeBatch().Serial,
            reason == "mismatch" ? hash ^ 1UL : hash, keys);
        Assert.That(feed.Accept(reply, 120), Is.True);
        model.SeatCandidates = state => feed.Candidates(state, reason == "expired" ? 651 : 140, reason != "disconnect");
        Assert.That(PlayerPolicyAction(model)?.Key, Is.EqualTo("TEN"));
        Assert.That(queries.Select(PriorityQueryKind), Is.EqualTo(reason == "unavailable"
            ? new[] { "key:BUNSHIN", "full" } : new[] { "full" }));
    }

    [Test, Category("SeatNinjaOffload")]
    public void SeatNinjaOffloadRechecksLiveMetadataAndDisconnectRestoresFullRead()
    {
        var model = PriorityCacheModel("NIN", out var queries);
        var feed = new MultiplayerManager.SeatFeed(Guid.NewGuid(), Guid.NewGuid(), "priority-cache-NIN-90") { Sent = 100 };
        var reply = new SeatChoicesMessage(feed.Owner, feed.Pull, feed.Stream, feed.TakeBatch().Serial,
            SeatRotation.Fingerprint(model.Snapshot), ["TEN"]);
        Assert.That(feed.Accept(reply, 120), Is.True);
        bool connected = true;
        model.SeatCandidates = state => feed.Candidates(state, 140, connected);
        var first = PlayerPolicyAction(model);
        Assert.That(first?.Key, Is.EqualTo("TEN"));
        Assert.That(queries.Select(PriorityQueryKind), Is.EqualTo(new[] { "batch:BUNSHIN,TEN" }));
        connected = false;
        Assert.That(JsonSerializer.Serialize(PlayerPolicyAction(model)), Is.EqualTo(JsonSerializer.Serialize(first)));
        Assert.That(queries.Select(PriorityQueryKind), Is.EqualTo(new[] { "batch:BUNSHIN,TEN", "full" }));
        connected = true;
        Assert.That(feed.Candidates(model.Snapshot, 150, connected), Is.Null);
        model.SeatCandidates = _ => ["TEN"];
        CombatJobActionMetadata? Metadata(uint action) => action == first!.ActionId ? null : model.NativeMetadata(action);
        CombatJobModelAction? Choose() => CombatNinja90Rotation.Select(CombatNinja90Rotation.Profile90, model, target, Metadata);
        var denied = Choose();
        Assert.That(denied?.Key, Is.Not.EqualTo("TEN"));
        model.SeatCandidates = null;
        Assert.That(JsonSerializer.Serialize(denied), Is.EqualTo(JsonSerializer.Serialize(Choose())));
    }

    [Test, Category("SeatNinjaOffload")]
    public void SeatNinjaOffloadP3HeldSignFallsBackOnceWithoutReplayingAdmission()
    {
        var model = PriorityCacheModel("NIN", out var queries);
        model.BossModWindow = DragonsongCombatWindows.Apply(new(Phase: "P3"));
        Assert.That(model.Press("TEN", "sign", [model.SourceActor], true, true, [model.SourceActor], 1), Is.True);
        Assert.That(model.CompleteInput("sign"), Is.True);
        model.Advance(2.4, false);
        queries.Clear();
        model.SeatCandidates = _ => ["CHI"];
        var checkedKeys = new List<string>();
        bool Held(CombatJobModelAction a) { checkedKeys.Add(a.Key); return a.Key == "CHI"; }
        var selected = PlayerPolicyAction(model, Held);
        Assert.That(selected?.Key, Is.EqualTo("FUMA_SHURIKEN"));
        Assert.That(checkedKeys, Is.EqualTo(new[] { "CHI", "FUMA_SHURIKEN" }));
        Assert.That(queries.Select(PriorityQueryKind), Is.EqualTo(new[] { "key:CHI", "full" }));
        model.SeatCandidates = null;
        Assert.That(JsonSerializer.Serialize(selected), Is.EqualTo(JsonSerializer.Serialize(PlayerPolicyAction(model, Held))));
    }
}
