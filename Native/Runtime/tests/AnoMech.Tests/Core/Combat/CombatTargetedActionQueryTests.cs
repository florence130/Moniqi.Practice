using System.Diagnostics;
using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class CombatTargetedActionQueryTests
{
    [TestCase(70)]
    [TestCase(80)]
    [TestCase(90)]
    [TestCase(100)]
    public void TargetedRowsMatchTheFullCatalogAcrossAllJobsBeforeDuringAndAfterInput(int level)
    {
        using var engine = new EmbeddedJobEngine();
        foreach (var job in CombatJobCatalog.Jobs)
        {
            var id = job.Key + level;
            engine.Dispatch(new { op = "create", id, job = job.Key, level });
            void Compare()
            {
                var all = engine.Dispatch(new { op = "actions", id }).GetProperty("actions").EnumerateArray().ToArray();
                static uint InputId(JsonElement row) => row.GetProperty("id").ValueKind == JsonValueKind.Number
                    ? row.GetProperty("id").GetUInt32()
                    : row.GetProperty("nativeInputActionId").ValueKind == JsonValueKind.Number
                        ? row.GetProperty("nativeInputActionId").GetUInt32() : 0;
                foreach (var group in all.Where(row => InputId(row) > 0).GroupBy(InputId))
                {
                    var selected = engine.Dispatch(new { op = "actions", id, actionId = group.Key }).GetProperty("actions");
                    Assert.That(selected.EnumerateArray().Select(row => row.GetRawText()),
                        Is.EqualTo(group.Select(row => row.GetRawText())), $"{job.Key}/{level}/{group.Key}");
                }
                Assert.That(engine.Dispatch(new { op = "actions", id, actionId = uint.MaxValue }).GetProperty("actions").GetArrayLength(), Is.Zero);
            }
            Compare();
            var opener = engine.Dispatch(new { op = "actions", id }).GetProperty("actions").EnumerateArray().First(row =>
                row.GetProperty("damagePotency").GetDecimal() > 0 && row.GetProperty("key").GetString() == row.GetProperty("resolvedAction").GetString() &&
                row.GetProperty("availability").GetProperty("status").GetProperty("unavailableReasons").GetArrayLength() == 0);
            Assert.That(engine.Dispatch(new { op = "press", id, action = opener.GetProperty("key").GetString(), sequence = "input" }).GetProperty("accepted").GetBoolean(), Is.True);
            Compare();
            engine.Dispatch(new { op = "advance", id, seconds = 4 });
            Compare();
            engine.Dispatch(new { op = "dispose", id });
        }
    }

    [Test]
    public void TargetedQueryRejectsMalformedIdsWithoutChangingSourceResources()
    {
        using var engine = new EmbeddedJobEngine();
        engine.Dispatch(new { op = "create", id = "query", job = "SCH", level = 90 });
        var before = engine.Dispatch(new { op = "snapshot", id = "query" }).GetRawText();
        foreach (var actionId in new object?[] { null, 0, -1, .5, "188", 4294967296L })
            Assert.Throws<EmbeddedJobEngine.RequestFailure>(() => engine.Dispatch(new { op = "actions", id = "query", actionId }));
        Assert.That(engine.Dispatch(new { op = "snapshot", id = "query" }).GetRawText(), Is.EqualTo(before));
    }

    [Test]
    public void RequiredActionQueryReportsItsMeasuredCostAgainstTheFullCatalog()
    {
        using var engine = new EmbeddedJobEngine();
        foreach (var (job, actionId) in new[] { ("WAR", 7535u), ("PLD", 7382u), ("WHM", 16536u), ("SCH", 188u), ("DRG", 7549u), ("BRD", 7405u), ("BLM", 7560u) })
        {
            var id = "cost-" + job;
            engine.Dispatch(new { op = "create", id, job, level = 90 });
            var full = new { op = "actions", id };
            var selected = new { op = "actions", id, actionId };
            engine.Dispatch(full); engine.Dispatch(selected);
            double Measure(object request)
            {
                var watch = Stopwatch.StartNew();
                for (var i = 0; i < 20; i++) engine.Dispatch(request);
                return watch.Elapsed.TotalMilliseconds / 20;
            }
            TestContext.Out.WriteLine($"{job}: fullCatalogMs={Measure(full):F3}; requiredActionMs={Measure(selected):F3}");
        }
    }
}

public sealed partial class CombatJobModelBridgeTests
{
    [Test]
    public void TargetedActionCacheReusesRowsAndRefreshesAfterOwnInputOrFullCatalogReads()
    {
        var queries = new List<uint?>();
        var bridge = Bridge(21, sourceDispatch: request =>
        {
            var row = JsonSerializer.SerializeToElement(request);
            if (row.GetProperty("op").GetString() == "actions")
                queries.Add(row.TryGetProperty("actionId", out var key) ? key.GetUInt32() : null);
            return engine.Dispatch(request);
        });
        Assert.That(bridge.Actions(31).Single().Ready, Is.True);
        Assert.That(bridge.Actions(37), Is.Not.Empty);
        Assert.That(bridge.Actions(31).Single().Ready, Is.True);
        Assert.That(queries, Is.EqualTo(new uint?[] { 31, 37 }));
        var all = bridge.Actions();
        Assert.That(JsonSerializer.Serialize(bridge.Actions(31)), Is.EqualTo(JsonSerializer.Serialize(all.Where(a => a.ActionId == 31))));
        Assert.That(queries, Is.EqualTo(new uint?[] { 31, 37, null }));
        engine.Dispatch(new { op = "press", id = "job-21", action = "HEAVY_SWING", sequence = "own" });
        Assert.That(bridge.Actions(31).Single().Ready, Is.False);
        Assert.That(queries.Last(), Is.EqualTo(31));
        engine.Dispatch(new { op = "advance", id = "job-21", seconds = 3 });
        Assert.That(bridge.Actions(37).Single().ComboReady, Is.True);
        Assert.That(bridge.Actions(uint.MaxValue), Is.Empty);
        var count = queries.Count;
        Assert.That(bridge.Actions(uint.MaxValue), Is.Empty);
        Assert.That(queries, Has.Count.EqualTo(count));
        bridge.Dispose();
        Assert.Throws<ObjectDisposedException>(() => bridge.Actions(31));
    }
}
