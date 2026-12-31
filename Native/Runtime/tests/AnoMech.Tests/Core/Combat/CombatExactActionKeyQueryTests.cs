using System.Diagnostics;
using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class CombatExactActionKeyQueryTests
{
    [TestCase(70)]
    [TestCase(80)]
    [TestCase(90)]
    [TestCase(100)]
    public void ExactKeyRowsMatchTheFullCatalogForEveryJobBeforeDuringAndAfterInput(int level)
    {
        using var engine = new EmbeddedJobEngine();
        foreach (var job in CombatJobCatalog.Jobs)
        {
            var id = "key-" + job.Key + level;
            engine.Dispatch(new { op = "create", id, job = job.Key, level });
            void Compare()
            {
                var all = engine.Dispatch(new { op = "actions", id }).GetProperty("actions").EnumerateArray().ToArray();
                foreach (var row in all)
                {
                    var actionKey = row.GetProperty("key").GetString()!;
                    var keyed = engine.Dispatch(new { op = "actions", id, actionKey }).GetProperty("actions");
                    Assert.That(keyed.EnumerateArray().Select(a => a.GetRawText()),
                        Is.EqualTo(all.Where(a => a.GetProperty("key").GetString() == actionKey).Select(a => a.GetRawText())),
                        $"{job.Key}/{level}/{actionKey}");
                }
                static uint InputId(JsonElement row) => row.GetProperty("id").ValueKind == JsonValueKind.Number
                    ? row.GetProperty("id").GetUInt32()
                    : row.GetProperty("nativeInputActionId").ValueKind == JsonValueKind.Number
                        ? row.GetProperty("nativeInputActionId").GetUInt32() : 0;
                foreach (var aliases in all.Where(a => InputId(a) > 0).GroupBy(InputId).Where(g => g.Count() > 1))
                {
                    var byId = engine.Dispatch(new { op = "actions", id, actionId = aliases.Key }).GetProperty("actions");
                    Assert.That(byId.EnumerateArray().Select(a => a.GetRawText()), Is.EqualTo(aliases.Select(a => a.GetRawText())),
                        "A key query must not collapse or reorder a later native-ID alias query.");
                    foreach (var alias in aliases)
                    {
                        var actionKey = alias.GetProperty("key").GetString();
                        var both = engine.Dispatch(new { op = "actions", id, actionId = aliases.Key, actionKey }).GetProperty("actions");
                        Assert.That(both.EnumerateArray().Select(a => a.GetRawText()), Is.EqualTo(new[] { alias.GetRawText() }));
                    }
                }
            }
            Compare();
            var opener = engine.Dispatch(new { op = "actions", id }).GetProperty("actions").EnumerateArray().First(row =>
                row.GetProperty("damagePotency").GetDecimal() > 0 && row.GetProperty("key").GetString() == row.GetProperty("resolvedAction").GetString() &&
                row.GetProperty("availability").GetProperty("status").GetProperty("unavailableReasons").GetArrayLength() == 0);
            Assert.That(engine.Dispatch(new { op = "press", id, action = opener.GetProperty("key").GetString(), sequence = "opener" })
                .GetProperty("accepted").GetBoolean(), Is.True);
            Compare();
            engine.Dispatch(new { op = "advance", id, seconds = 4 });
            Compare();
            engine.Dispatch(new { op = "dispose", id });
        }
    }

    [Test]
    public void InvalidAndUnknownKeyQueriesPreserveResourcesAndUseExactCase()
    {
        using var engine = new EmbeddedJobEngine();
        const string id = "exact-key";
        engine.Dispatch(new { op = "create", id, job = "WAR", level = 90 });
        var before = engine.Dispatch(new { op = "snapshot", id }).GetRawText();
        foreach (var actionKey in new object?[] { null, 0, true, new[] { "HEAVY_SWING" }, new { key = "HEAVY_SWING" } })
            Assert.Throws<EmbeddedJobEngine.RequestFailure>(() => engine.Dispatch(new { op = "actions", id, actionKey }));
        foreach (var actionKey in new[] { "", "UNKNOWN_ACTION", "heavy_swing", "HEAVY_SWING " })
            Assert.That(engine.Dispatch(new { op = "actions", id, actionKey }).GetProperty("actions").GetArrayLength(), Is.Zero);
        Assert.That(engine.Dispatch(new { op = "actions", id, actionKey = "HEAVY_SWING", actionId = uint.MaxValue })
            .GetProperty("actions").GetArrayLength(), Is.Zero);
        Assert.That(engine.Dispatch(new { op = "snapshot", id }).GetRawText(), Is.EqualTo(before));
    }

    [Test]
    public void ExactKeyQueryReportsItsCostAgainstFullCatalogAndNativeIdQuery()
    {
        using var engine = new EmbeddedJobEngine();
        foreach (var (job, actionKey, actionId) in new[]
        {
            ("WAR", "HEAVY_SWING", 31u), ("PLD", "FAST_BLADE", 9u), ("WHM", "GLARE_III", 25859u),
            ("SCH", "BROIL_IV", 25865u), ("DRG", "TRUE_THRUST", 75u), ("BRD", "BURST_SHOT", 16495u),
            ("BLM", "FIRE_IV", 3577u)
        })
        {
            var id = "key-cost-" + job;
            engine.Dispatch(new { op = "create", id, job, level = 90 });
            var full = new { op = "actions", id };
            var byId = new { op = "actions", id, actionId };
            var byKey = new { op = "actions", id, actionKey };
            engine.Dispatch(full); engine.Dispatch(byId); engine.Dispatch(byKey);
            double Measure(object request)
            {
                var watch = Stopwatch.StartNew();
                for (var i = 0; i < 20; i++) engine.Dispatch(request);
                return watch.Elapsed.TotalMilliseconds / 20;
            }
            TestContext.Out.WriteLine($"{job}: fullCatalogMs={Measure(full):F3}; nativeIdMs={Measure(byId):F3}; exactKeyMs={Measure(byKey):F3}");
        }
    }
}

public sealed partial class CombatJobModelBridgeTests
{
    [Test]
    public void PressQueriesOnlyItsExactKeyAndRefreshesAfterInputAndTime()
    {
        var queries = new List<string>();
        var bridge = Bridge(21, sourceDispatch: request =>
        {
            var row = JsonSerializer.SerializeToElement(request);
            if (row.GetProperty("op").GetString() == "actions")
                queries.Add(row.TryGetProperty("actionKey", out var key) ? key.GetString()! : "FULL_OR_ID");
            return engine.Dispatch(request);
        });
        Assert.That(bridge.Press("HEAVY_SWING", "key-first", [target]), Is.True);
        Assert.That(bridge.Press("HEAVY_SWING", "key-locked", [target]), Is.False);
        Assert.That(bridge.Press("HEAVY_SWING", "key-locked-again", [target]), Is.False);
        Assert.That(queries, Is.EqualTo(new[] { "HEAVY_SWING", "HEAVY_SWING" }));
        bridge.Advance(3);
        Assert.That(bridge.Press("MAIM", "key-combo", [target]), Is.True);
        Assert.That(queries, Is.EqualTo(new[] { "HEAVY_SWING", "HEAVY_SWING", "MAIM" }));
        Assert.That(results.Any(r => r.ActionId == 31 && r.State == "applied" && r.AppliedDelta > 0), Is.True);
    }

    [Test]
    public void ExactKeyPressReusesCurrentFullRowsButGlobalAndFailedDispatchInvalidateThem()
    {
        var queries = new List<string>();
        var bridge = Bridge(21, sourceDispatch: request =>
        {
            var row = JsonSerializer.SerializeToElement(request);
            if (row.GetProperty("op").GetString() == "actions")
                queries.Add(row.TryGetProperty("actionKey", out var key) ? key.GetString()! : "FULL_OR_ID");
            return engine.Dispatch(request);
        });
        _ = bridge.Actions();
        Assert.That(bridge.Press("HEAVY_SWING", "cached-full", [target]), Is.True);
        Assert.That(queries, Is.EqualTo(new[] { "FULL_OR_ID" }));
        Assert.That(bridge.Press("HEAVY_SWING", "locked", [target]), Is.False);
        Assert.That(queries.Last(), Is.EqualTo("HEAVY_SWING"));
        var count = queries.Count;
        engine.Dispatch(new { op = "catalog" });
        Assert.That(bridge.Press("HEAVY_SWING", "global-refresh", [target]), Is.False);
        Assert.That(queries.Count, Is.EqualTo(count + 1));
        Assert.Throws<EmbeddedJobEngine.RequestFailure>(() => engine.Dispatch(new { op = "press", id = "job-21", action = "GLARE_III", sequence = "bad" }));
        Assert.That(bridge.Press("HEAVY_SWING", "failed-refresh", [target]), Is.False);
        Assert.That(queries.Count, Is.EqualTo(count + 2));
        bridge.Dispose();
        Assert.Throws<ObjectDisposedException>(() => bridge.Press("HEAVY_SWING", "disposed", [target]));
    }

    [Test]
    public void ExactKeyPressStillRejectsARecipientThatRetiredAfterSelection()
    {
        var bridge = Bridge(21);
        Assert.That(bridge.Actions().Single(a => a.Key == "HEAVY_SWING").Ready, Is.True);
        enemy.Despawn();
        Assert.Throws<InvalidOperationException>(() => bridge.Press("HEAVY_SWING", "retired-target", [target]));
        Assert.That(results, Is.Empty);
    }

    [Test]
    public void AnotherActorCannotInvalidateAnExactKeyCacheButOwnAdvanceDoes()
    {
        var actor = game.World.Party.AllMembers().OfType<SimPartyNpc>().First(a => a.ClassJob == 21);
        Assert.That(transport.TryBind(actor, out var source), Is.True);
        Assert.That(NpcCombatPresets.TryGet(21, out var preset), Is.True);
        var queries = 0;
        JsonElement Dispatch(object request)
        {
            if (JsonSerializer.SerializeToElement(request).GetProperty("op").GetString() == "actions") queries++;
            return engine.Dispatch(request);
        }
        using var model = new CombatJobModelBridge(Dispatch, transport, id => new(id, 100, 1), results.Add,
            "key-owner", "WAR", source!, preset!.Profile, preset.Action.Formula,
            sourceRevision: () => engine.SessionRevision("key-owner"));
        Assert.That(model.Press("HEAVY_SWING", "first", [target]), Is.True);
        Assert.That(model.Press("HEAVY_SWING", "locked", [target]), Is.False);
        Assert.That(queries, Is.EqualTo(2));
        engine.Dispatch(new { op = "create", id = "key-other", job = "DRG", level = 90 });
        engine.Dispatch(new { op = "advance", id = "key-other", seconds = 1 });
        Assert.That(model.Press("HEAVY_SWING", "still-locked", [target]), Is.False);
        Assert.That(queries, Is.EqualTo(2));
        model.Advance(3);
        Assert.That(model.Press("MAIM", "own-refreshed", [target]), Is.True);
        Assert.That(queries, Is.EqualTo(3));
    }
}
