using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Combat;

namespace AnoMech.Tests;

// Requires the matching generated priority-query bundle and the shared row-projection seam.
// Staged implementation and tests have not been compiled or run by this agent.
public sealed class CombatPriorityActionQueryContractTests
{
    [TestCase(false, false, 1, 1, 1)]
    [TestCase(true, false, 0, 0, 1)]
    [TestCase(true, false, 1, 0, 2)]
    [TestCase(true, false, 2, 1, 3)]
    [TestCase(true, true, 1, 2, 1)]
    public void MonkSelectsTheMissingNadiWithOriginalFormSkills(bool lunar, bool solar, int first, int second, int form)
    {
        Assert.That(CombatJobActionPolicy.NextMonkBlitzForm(lunar, solar, first, second), Is.EqualTo(form));
        var skills = new[] { "BOOTSHINE", "TRUE_STRIKE", "SNAP_PUNCH" };
        Assert.That(CombatJobActionPolicy.MonkBlitzPriority(skills[form - 1], form), Is.EqualTo(1));
        Assert.That(CombatJobActionPolicy.MonkBlitzPriority("PHANTOM_RUSH", form), Is.EqualTo(2));
    }

    internal const string Profile90 = "cn-2026.10.06-dsr-policy-action-rows90-v1";
    public static IEnumerable<string> GenericJobs => CombatJobCatalog.Jobs
        .Where(job => job.Key is not ("NIN" or "BLM")).Select(job => job.Key);

    private static uint InputId(JsonElement row) => row.GetProperty("id").ValueKind == JsonValueKind.Number
        ? row.GetProperty("id").GetUInt32()
        : row.TryGetProperty("nativeInputActionId", out var alias) && alias.ValueKind == JsonValueKind.Number
            ? alias.GetUInt32() : 0;

    // Independent oracle: use the unmodified full-query output and the original C#
    // policy's exact one-pass rank propagation. Do not call the candidate selector.
    private static Dictionary<string, int> OriginalRanks(IReadOnlyList<JsonElement> full, IReadOnlyList<string> order)
    {
        var ranks = order.Select((key, index) => (key, index)).ToDictionary(entry => entry.key, entry => entry.index);
        foreach (var alias in full.Where(row => InputId(row) > 0))
        {
            var key = alias.GetProperty("key").GetString()!;
            var resolved = alias.GetProperty("resolvedAction").GetString();
            if (!alias.GetProperty("hotbarEntry").GetBoolean() || resolved == null ||
                !ranks.TryGetValue(key, out var rank) || order.Contains(resolved)) continue;
            ranks[resolved] = Math.Min(rank, ranks.GetValueOrDefault(resolved, int.MaxValue));
        }
        return ranks;
    }

    private static JsonElement[] OriginalRows(IReadOnlyList<JsonElement> full, IReadOnlyList<string> order)
    {
        var ranks = OriginalRanks(full, order);
        return full.Where(row => InputId(row) > 0 && ranks.ContainsKey(row.GetProperty("key").GetString()!)).ToArray();
    }

    private static JsonElement[] Full(EmbeddedJobEngine engine, string id)
        => engine.Dispatch(new { op = "actions", id }).GetProperty("actions").EnumerateArray().ToArray();
    private static JsonElement[] Batch(EmbeddedJobEngine engine, string id, IReadOnlyList<string> keys)
        => engine.Dispatch(new { op = "actions", id, queryProfile = Profile90, priorityKeys = keys })
            .GetProperty("actions").EnumerateArray().ToArray();
    private static string Snapshot(EmbeddedJobEngine engine, string id)
        => engine.Dispatch(new { op = "snapshot", id }).GetRawText();
    private static void EqualRows(IEnumerable<JsonElement> actual, IEnumerable<JsonElement> expected, string context)
        => Assert.That(actual.Select(row => row.GetRawText()), Is.EqualTo(expected.Select(row => row.GetRawText())), context);

    [TestCaseSource(nameof(GenericJobs))]
    public void SelectedBatchMatchesEveryOriginalRowFieldBeforeDuringAndAfterSourceInput(string job)
    {
        using var engine = new EmbeddedJobEngine();
        var id = "priority-" + job;
        engine.Dispatch(new { op = "create", id = "unrelated", job = "WAR", level = 90 });
        engine.Dispatch(new { op = "create", id, job, level = 90, stats = new { procMode = "Never" } });
        var keys = CombatJobActionPolicy.Priority(job);
        void Compare(string context)
        {
            var all = Full(engine, id);
            var state = Snapshot(engine, id);
            var otherVersion = engine.SessionRevision("unrelated");
            EqualRows(Batch(engine, id, keys), OriginalRows(all, keys), job + "/" + context);
            Assert.That(Snapshot(engine, id), Is.EqualTo(state), "Read-only batch changes no resources, cooldowns, timers or source events.");
            Assert.That(engine.SessionRevision("unrelated"), Is.EqualTo(otherVersion), "A query with its own id must not mutate the global/other-session revision.");
            EqualRows(Full(engine, id), all, "Full API still returns every original row after a batch query.");
            foreach (var group in all.Where(row => InputId(row) > 0).GroupBy(InputId))
                EqualRows(engine.Dispatch(new { op = "actions", id, actionId = group.Key }).GetProperty("actions").EnumerateArray(),
                    group, "Exact ID keeps all aliases in original order.");
            var sample = all.First(row => InputId(row) > 0);
            var sampleKey = sample.GetProperty("key").GetString();
            EqualRows(engine.Dispatch(new { op = "actions", id, actionKey = sampleKey }).GetProperty("actions").EnumerateArray(),
                all.Where(row => row.GetProperty("key").GetString() == sampleKey), "Exact key remains unchanged.");
        }
        Compare("initial");
        var opener = Full(engine, id).First(row => row.GetProperty("damagePotency").GetDecimal() > 0 &&
            row.GetProperty("key").GetString() == row.GetProperty("resolvedAction").GetString() &&
            row.GetProperty("availability").GetProperty("status").GetProperty("unavailableReasons").GetArrayLength() == 0);
        Assert.That(engine.Dispatch(new { op = "press", id, action = opener.GetProperty("key").GetString(), sequence = "original-input" })
            .GetProperty("accepted").GetBoolean(), Is.True);
        Compare("source-locked");
        engine.Dispatch(new { op = "advance", id, seconds = 4 });
        Compare("after-original-advance");
    }

    private static void AssertIntermediateRows(EmbeddedJobEngine engine, string id, string job)
    {
        var full = Full(engine, id);
        var before = Snapshot(engine, id);
        EqualRows(Batch(engine, id, CombatJobActionPolicy.Priority(job)), OriginalRows(full, CombatJobActionPolicy.Priority(job)), job + "/replacement-state");
        Assert.That(Snapshot(engine, id), Is.EqualTo(before));
    }

    private static void PressOriginalResolved(EmbeddedJobEngine engine, string id, string key, string sequence)
    {
        var resolved = engine.Dispatch(new { op = "resolveAction", id, action = key }).GetProperty("action").GetString()!;
        var row = Full(engine, id).Single(action => action.GetProperty("key").GetString() == resolved);
        Assert.That(row.GetProperty("availability").GetProperty("status").GetProperty("unavailableReasons").GetArrayLength(), Is.Zero, resolved);
        Assert.That(engine.Dispatch(new { op = "press", id, action = resolved, sequence }).GetProperty("accepted").GetBoolean(), Is.True, resolved);
    }

    [TestCase("PLD", "REQUIESCAT CONFITEOR BLADE_OF_FAITH BLADE_OF_TRUTH BLADE_OF_VALOR")]
    [TestCase("DRG", "GEIRSKOGUL NASTROND HIGH_JUMP MIRAGE_DIVE")]
    [TestCase("SMN", "SUMMON_BAHAMUT ASTRAL_IMPULSE ENKINDLE_BAHAMUT")]
    [TestCase("RDM", "JOLT_II MANAFICATION ENCHANTED_RIPOSTE ENCHANTED_ZWERCHHAU ENCHANTED_REDOUBLEMENT VERHOLY SCORCH RESOLUTION")]
    public void BatchRetainsOriginalIntermediateReplacementChains(string job, string script)
    {
        using var engine = new EmbeddedJobEngine();
        var id = "priority-chain-" + job;
        engine.Dispatch(new { op = "create", id, job, level = 90, stats = new { procMode = "Never" } });
        var index = 0;
        foreach (var key in script.Split(' '))
        {
            AssertIntermediateRows(engine, id, job);
            PressOriginalResolved(engine, id, key, "chain-" + index++);
            AssertIntermediateRows(engine, id, job);
            engine.Dispatch(new { op = "advance", id, seconds = 3 });
            AssertIntermediateRows(engine, id, job);
        }
    }

    [Test]
    public void BatchRetainsOriginalDancerStepAndFinishAliases()
    {
        using var engine = new EmbeddedJobEngine();
        const string id = "priority-dance";
        engine.Dispatch(new { op = "create", id, job = "DNC", level = 90, stats = new { procMode = "Never" } });
        PressOriginalResolved(engine, id, "STANDARD_STEP", "dance-start");
        engine.Dispatch(new { op = "advance", id, seconds = 1.6 });
        for (var i = 0; i < 2; i++)
        {
            AssertIntermediateRows(engine, id, "DNC");
            var step = Full(engine, id).First(row => row.GetProperty("key").GetString() is "EMBOITE" or "ENTRECHAT" or "JETE" or "PIROUETTE" &&
                row.GetProperty("availability").GetProperty("highlight").GetBoolean() &&
                row.GetProperty("availability").GetProperty("status").GetProperty("unavailableReasons").GetArrayLength() == 0);
            PressOriginalResolved(engine, id, step.GetProperty("key").GetString()!, "dance-step-" + i);
            engine.Dispatch(new { op = "advance", id, seconds = 1.1 });
        }
        AssertIntermediateRows(engine, id, "DNC");
        Assert.That(engine.Dispatch(new { op = "resolveAction", id, action = "STANDARD_STEP" }).GetProperty("action").GetString(), Is.EqualTo("DOUBLE_STANDARD_FINISH"));
        PressOriginalResolved(engine, id, "STANDARD_STEP", "dance-finish");
        engine.Dispatch(new { op = "advance", id, seconds = 3 });
        AssertIntermediateRows(engine, id, "DNC");
    }

    public static IEnumerable<TestCaseData> InvalidQueries()
    {
        Dictionary<string, object?> Request() => new()
        { ["op"] = "actions", ["id"] = "invalid", ["queryProfile"] = Profile90, ["priorityKeys"] = new[] { "GLARE_III" } };
        foreach (var profile in new object?[] { null, false, "wrong", 90 })
        { var request = Request(); request["queryProfile"] = profile; yield return new TestCaseData(90, request).SetName("PriorityQueryRejectsProfile_" + (profile?.ToString() ?? "null")); }
        foreach (var level in new[] { 70, 80, 100 })
            yield return new TestCaseData(level, Request()).SetName("PriorityQueryRejectsUnselectedLevel_" + level);
        foreach (var keys in new object?[] { null, "GLARE_III", Array.Empty<string>(), new[] { "" }, new[] { "GLARE_III", "GLARE_III" },
            new object[] { "GLARE_III", 5 }, new[] { new string('X', 129) }, new[] { "GLARE_III\0DIA" }, Enumerable.Range(0, 65).Select(i => "KEY_" + i).ToArray() })
        { var request = Request(); request["priorityKeys"] = keys; yield return new TestCaseData(90, request).SetName("PriorityQueryRejectsKeys_" + JsonSerializer.Serialize(keys)); }
        foreach (var missing in new[] { "queryProfile", "priorityKeys" })
        { var request = Request(); request.Remove(missing); yield return new TestCaseData(90, request).SetName("PriorityQueryRejectsMissing_" + missing); }
        foreach (var filter in new[] { "actionId", "actionKey" })
        { var request = Request(); request[filter] = filter == "actionId" ? (object)25859 : "GLARE_III"; yield return new TestCaseData(90, request).SetName("PriorityQueryRejectsMixed_" + filter); }
    }

    [TestCaseSource(nameof(InvalidQueries))]
    public void ExplicitMalformedBatchFailsWithoutChangingSourceOrGlobalState(int level, Dictionary<string, object?> request)
    {
        using var engine = new EmbeddedJobEngine();
        engine.Dispatch(new { op = "create", id = "unrelated", job = "WAR", level = 90 });
        engine.Dispatch(new { op = "create", id = "invalid", job = "WHM", level });
        var before = Snapshot(engine, "invalid");
        var otherVersion = engine.SessionRevision("unrelated");
        Assert.Throws<InvalidOperationException>(() => engine.Dispatch(request));
        Assert.That(Snapshot(engine, "invalid"), Is.EqualTo(before));
        Assert.That(engine.SessionRevision("unrelated"), Is.EqualTo(otherVersion));
    }

    [TestCase(70)][TestCase(80)][TestCase(90)][TestCase(100)]
    public void DefaultFullIdAndKeyRequestsRemainOriginalAtEveryExistingLevel(int level)
    {
        using var engine = new EmbeddedJobEngine();
        const string id = "default-requests";
        engine.Dispatch(new { op = "create", id, job = "WAR", level });
        var all = Full(engine, id);
        var before = Snapshot(engine, id);
        EqualRows(engine.Dispatch(new { op = "actions", id, actionId = 31 }).GetProperty("actions").EnumerateArray(),
            all.Where(row => InputId(row) == 31), "Original ID request");
        EqualRows(engine.Dispatch(new { op = "actions", id, actionKey = "HEAVY_SWING" }).GetProperty("actions").EnumerateArray(),
            all.Where(row => row.GetProperty("key").GetString() == "HEAVY_SWING"), "Original key request");
        EqualRows(engine.Dispatch(new { op = "actions", id, actionId = 31, actionKey = "HEAVY_SWING" }).GetProperty("actions").EnumerateArray(),
            all.Where(row => InputId(row) == 31 && row.GetProperty("key").GetString() == "HEAVY_SWING"), "Existing combined ID/key semantics");
        EqualRows(Full(engine, id), all, "No profile means the existing full path, including level90.");
        Assert.That(Snapshot(engine, id), Is.EqualTo(before));
    }

    [Test]
    public void EachExplicitKeyListUsesItsOwnOriginalClosureAndUnknownKeysRemainEmpty()
    {
        using var engine = new EmbeddedJobEngine();
        const string id = "different-priorities";
        engine.Dispatch(new { op = "create", id, job = "WHM", level = 90 });
        var all = Full(engine, id);
        var before = Snapshot(engine, id);
        foreach (var keys in new[] { new[] { "GLARE_III" }, new[] { "DIA" }, new[] { "DIA", "GLARE_III" },
            new[] { "GLARE_III", "DIA" }, new[] { "UNKNOWN_PRIORITY_KEY" } })
            EqualRows(Batch(engine, id, keys), OriginalRows(all, keys), string.Join(",", keys));
        Assert.That(Batch(engine, id, new[] { "UNKNOWN_PRIORITY_KEY" }), Is.Empty);
        Assert.That(Snapshot(engine, id), Is.EqualTo(before));
    }

    private static JsonElement Row(string key, string resolved, bool hotbar = true, uint? id = 1, uint? alias = null, bool available = true)
        => JsonSerializer.SerializeToElement(new { key, id, nativeInputActionId = alias, hotbarEntry = hotbar, resolvedAction = resolved, available });
    public static IEnumerable<TestCaseData> AliasCases()
    {
        yield return new TestCaseData(new[] { Row("A", "B", available: false), Row("B", "B", false) }, new[] { "A" }, new[] { "A", "B" }).SetName("PriorityOracleKeepsUnavailableAliasRank");
        yield return new TestCaseData(new[] { Row("B", "C"), Row("A", "B"), Row("C", "C", false) }, new[] { "A" }, new[] { "B", "A" }).SetName("PriorityOracleDoesNotInventBackwardFixedPoint");
        yield return new TestCaseData(new[] { Row("A", "B"), Row("B", "C"), Row("C", "C", false) }, new[] { "A" }, new[] { "A", "B", "C" }).SetName("PriorityOracleKeepsForwardOriginalOrderPropagation");
        yield return new TestCaseData(new[] { Row("A", "B", id: 0), Row("B", "B", false) }, new[] { "A" }, Array.Empty<string>()).SetName("PriorityOracleExcludesNoNativeInputAlias");
        yield return new TestCaseData(new[] { Row("A", "B", id: null, alias: 10), Row("B", "B", false, 10) }, new[] { "A" }, new[] { "A", "B" }).SetName("PriorityOracleKeepsGroundAliasAndSameIdRows");
        yield return new TestCaseData(new[] { Row("A", "B", false), Row("B", "B", false) }, new[] { "A" }, new[] { "A" }).SetName("PriorityOracleDoesNotPropagateNonHotbarRows");
    }
    [TestCaseSource(nameof(AliasCases))]
    public void OracleRetainsTheExistingSingleOrderedPolicyPass(JsonElement[] full, string[] keys, string[] expected)
        => Assert.That(OriginalRows(full, keys).Select(row => row.GetProperty("key").GetString()), Is.EqualTo(expected));

    [Test]
    public void LiteralPriorityRankCannotBeOverwrittenByAConditionalAlias()
    {
        var full = new[] { Row("A", "B"), Row("B", "B", false) };
        var ranks = OriginalRanks(full, new[] { "B", "A" });
        Assert.That(ranks["B"], Is.EqualTo(0));
        Assert.That(ranks["A"], Is.EqualTo(1));
    }
}

public sealed partial class CombatJobModelBridgeTests
{
    [Category("InstalledClientIntegration")]
    [TestCaseSource(typeof(CombatPriorityActionQueryContractTests), nameof(CombatPriorityActionQueryContractTests.GenericJobs))]
    public void SelectedGenericBatchKeepsTheOriginalSelectorAndCallerAdmission(string job)
    {
        var model = PlayerPolicyModel(job, new ObserveTransport(transport));
        // Compare query strategies under the same GCD and duty admission rules.
        // Bard only enables GCD windows in an active Dragonsong phase; this fixture has none.
        var gcdAware = job != "BRD";
        bool Excluded(CombatJobModelAction a) => job == "DRG" && (a.ActionId == 90 || a.Key == "PIERCING_TALON");
        var first = CombatJobActionPolicy.Select(job, model, target, model.NativeMetadata, Excluded, shortCircuitAdmission: true, gcdAware: gcdAware);
        foreach (var denial in new[] { "none", "first", "all" })
        {
            bool Held(CombatJobModelAction action) => denial == "all" || denial == "first" && action.Key == first?.Key;
            var originalChecks = new List<string>();
            var selectedChecks = new List<string>();
            var before = model.Snapshot.GetRawText();
            // Explicitly no batch profile here: this is the retained original full-row selector.
            var original = CombatJobActionPolicy.Select(job, model, target, model.NativeMetadata,
                action => { if (Excluded(action)) return true; originalChecks.Add(action.Key); return Held(action); }, shortCircuitAdmission: true, gcdAware: gcdAware);
            var selected = CombatDragonsong90ActionPolicy.Select(CombatDragonsong90ActionPolicy.Profile90, model, target, model.NativeMetadata,
                action => { selectedChecks.Add(action.Key); return Held(action); });
            Assert.That(JsonSerializer.Serialize(selected), Is.EqualTo(JsonSerializer.Serialize(original)), job + "/" + denial);
            Assert.That(selectedChecks, Is.EqualTo(originalChecks), "The candidate query cannot change native admission ordering or short circuit behavior.");
            Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
        }
    }
}
