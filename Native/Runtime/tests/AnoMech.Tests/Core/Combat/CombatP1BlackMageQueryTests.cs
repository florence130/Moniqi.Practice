using System.Text.Json;
using AnoMech.Core.Combat;

namespace AnoMech.Tests;

// Staged only: root must build/run this against the integrated P1 callsite.
public sealed partial class CombatJobModelBridgeTests
{
    private CombatJobModelBridge P1BlackMageQueryModel(out List<JsonElement> requests, out ObserveTransport observed, int level = 90)
    {
        const string id = "p1-black-mage-query";
        fake.BattleCharas.Player.ClassJob = 25;
        game.Player!.SetPosition(enemy.Position);
        Assert.That(transport.TryBind(game.Player, out var player), Is.True);
        Assert.That(NpcCombatPresets.TryGet(25, out var preset), Is.True);
        var data = CombatJobNativeData.LoadEmbedded();
        var calls = new List<JsonElement>();
        observed = new ObserveTransport(transport);
        var model = new CombatJobModelBridge(request =>
        {
            var row = JsonSerializer.SerializeToElement(request);
            if (row.GetProperty("op").GetString() == "actions") calls.Add(row);
            return engine.Dispatch(request);
        }, observed, action => data.Action(action) is { } row ? row with { Range = 100 } : null, results.Add,
            id, "BLM", player!, preset!.Profile with { Level = level }, preset.Action.Formula,
            new { procMode = "Never" }, data, localPlayer: true, sourceRevision: () => engine.SessionRevision(id));
        model.SetFriendlyParty([player!]);
        bridges.Add(model);
        requests = calls;
        return model;
    }

    private void AssertP1BlackMageQueryEquivalent(CombatJobModelBridge model, List<JsonElement> requests, string context)
    {
        var before = model.Snapshot.GetRawText();
        var filtered = CombatBlackMage90Rotation.Select(CombatBlackMage90Rotation.Profile90,
            model, target, model.NativeMetadata, actionQueryProfile: PriorityProfile);
        var keys = requests.Last(request => request.TryGetProperty("queryProfile", out _))
            .GetProperty("priorityKeys").EnumerateArray().Select(key => key.GetString()!).ToArray();
        var narrowedRows = model.ActionsForPriority(PriorityProfile, keys);
        var all = model.Actions();
        Assert.That(narrowedRows.Count, Is.LessThan(all.Count), context + "/projection is narrower");
        Assert.That(JsonSerializer.Serialize(narrowedRows),
            Is.EqualTo(JsonSerializer.Serialize(OriginalPriorityProjection(all, keys))), context + "/every row field and original order");
        var original = CombatBlackMage90Rotation.Select(CombatBlackMage90Rotation.Profile90, model, target, model.NativeMetadata);
        Assert.That(JsonSerializer.Serialize(filtered), Is.EqualTo(JsonSerializer.Serialize(original)), context + "/original decision");
        // The public selected P1 caller must retain the original source-lock preflight.
        var p1 = CombatDragonsongP1Offense.Select(CombatDragonsongP1Offense.Profile90,
            model, target, model.NativeMetadata, _ => true);
        Assert.That(JsonSerializer.Serialize(p1),
            Is.EqualTo(JsonSerializer.Serialize(CombatDragonsong90ActionPolicy.SourceCanAct(model) ? original : null)), context + "/P1 caller");
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before), context + "/queries cannot change resources, cooldowns, effects or events");
        Assert.That(model.Faulted, Is.False, model.Failure);
    }

    [TestCase("FIRE_III DESPAIR MANAFONT PARADOX")]
    [TestCase("BLIZZARD_III BLIZZARD_IV FIRE_III FIRE_IV")]
    [TestCase("FIRE_III TRIPLECAST FIRE_IV FIRE_IV FIRE_IV")]
    [TestCase("FIRE_III THUNDER_III AMPLIFIER XENOGLOSSY")]
    public void P1BlackMageFilteredRowsAndDecisionsMatchFullAcrossOriginalInputs(string script)
    {
        var model = P1BlackMageQueryModel(out var requests, out var observed);
        var hp = enemy.Health;
        ushort sequence = 0;
        AssertP1BlackMageQueryEquivalent(model, requests, "initial");
        foreach (var key in script.Split(' '))
        {
            AssertP1BlackMageQueryEquivalent(model, requests, "before/" + key);
            var action = model.Actions().Single(row => row.Key == key);
            Assert.That(action.Ready, Is.True, key);
            var polyglot = model.Resource("POLYGLOT");
            var triples = model.Resource("TRIPLECAST");
            AcceptPlayerPolicyAction(model, action, ++sequence);
            AssertP1BlackMageQueryEquivalent(model, requests, "input/" + key);
            model.Advance(.1, false);
            AssertP1BlackMageQueryEquivalent(model, requests, "locked-or-applying/" + key);
            model.Advance(3.9, false);
            AssertP1BlackMageQueryEquivalent(model, requests, "after/" + key);
            if (key == "FIRE_III") Assert.That(model.Resource("ASTRAL_FIRE"), Is.EqualTo(3));
            if (key == "DESPAIR") Assert.That(model.Resource("MANA"), Is.Zero);
            if (key == "MANAFONT")
            {
                Assert.That(model.Resource("MANA"), Is.EqualTo(10000));
                Assert.That(model.Resource("UMBRAL_HEART"), Is.EqualTo(3));
                Assert.That(model.Actions().Single(row => row.Key == key).Ready, Is.False, "Original Manafont cooldown remains spent.");
            }
            if (key == "BLIZZARD_IV") Assert.That(model.Resource("UMBRAL_HEART"), Is.EqualTo(3));
            if (key == "TRIPLECAST") Assert.That(model.Resource("TRIPLECAST"), Is.EqualTo(3));
            if (key == "FIRE_IV" && triples > 0) Assert.That(model.Resource("TRIPLECAST"), Is.EqualTo(triples - 1));
            if (key == "THUNDER_III") Assert.That(model.EffectActive(action, target), Is.True);
            if (key == "AMPLIFIER") Assert.That(model.Resource("POLYGLOT"), Is.EqualTo(polyglot + 1));
            if (key == "XENOGLOSSY") Assert.That(model.Resource("POLYGLOT"), Is.EqualTo(polyglot - 1));
            if (key == "PARADOX") Assert.That(model.Resource("PARADOX"), Is.Zero);
        }
        model.Advance(2, false);
        AssertP1BlackMageQueryEquivalent(model, requests, "all-applications-settled");
        Assert.That(enemy.Health, Is.LessThan(hp), "Inputs must actually resolve against the owned target.");
        Assert.That(observed.Emitted, Is.Not.Empty, "The test cannot pass solely by comparing idle selectors.");
    }

    [Test]
    public void P1BlackMageFilteredManafontMatchesImmediatelyBeforeAndAfterOriginalRecast()
    {
        var model = P1BlackMageQueryModel(out var requests, out _);
        AssertP1BlackMageQueryEquivalent(model, requests, "initial");
        ushort sequence = 0;
        foreach (var key in new[] { "FIRE_III", "DESPAIR", "MANAFONT" })
        {
            AcceptPlayerPolicyAction(model, model.Actions().Single(row => row.Key == key), ++sequence);
            model.Advance(4, false);
        }
        double Remaining() => model.Snapshot.GetProperty("cooldowns").EnumerateArray()
            .Single(row => row.GetProperty("key").GetString() == "cd_MANAFONT").GetProperty("nextStack").GetDouble();
        Assert.That(Remaining(), Is.GreaterThan(90));
        while (Remaining() > 30) model.Advance(30, false);
        model.Advance(Remaining() - .01, false);
        AssertP1BlackMageQueryEquivalent(model, requests, "just-before-recast");
        Assert.That(model.Actions().Single(row => row.Key == "MANAFONT").Ready, Is.False);
        model.Advance(.02, false);
        AssertP1BlackMageQueryEquivalent(model, requests, "just-after-recast");
        Assert.That(model.Actions().Single(row => row.Key == "MANAFONT").Ready, Is.True);
    }

    [Test]
    public void P1BlackMageFilteredRowsRetainOriginalThunderEffectAndExpiry()
    {
        var model = P1BlackMageQueryModel(out var requests, out _);
        AssertP1BlackMageQueryEquivalent(model, requests, "initial");
        AcceptPlayerPolicyAction(model, model.Actions().Single(row => row.Key == "FIRE_III"), 1);
        model.Advance(4, false);
        var thunder = model.Actions().Single(row => row.Key == "THUNDER_III");
        AcceptPlayerPolicyAction(model, thunder, 2);
        model.Advance(4, false);
        Assert.That(model.EffectActive(thunder, target), Is.True);
        AssertP1BlackMageQueryEquivalent(model, requests, "dot-active");
        model.Advance(30, false);
        Assert.That(model.EffectActive(thunder, target), Is.False);
        AssertP1BlackMageQueryEquivalent(model, requests, "dot-expired");
    }

    [Test]
    public void P1BlackMageCachedNarrowRowsStillRecheckLiveMetadataHoldAndAdmission()
    {
        var model = P1BlackMageQueryModel(out var requests, out _);
        CombatJobModelAction? Select(bool denied, bool admitted, bool metadata)
            => CombatDragonsongP1Offense.Select(CombatDragonsongP1Offense.Profile90, model, target,
                id => metadata ? model.NativeMetadata(id) : null, _ => admitted, _ => denied);
        var before = model.Snapshot.GetRawText();
        var first = Select(false, true, true);
        Assert.That(first, Is.Not.Null);
        Assert.That(Select(true, true, true), Is.Null);
        Assert.That(Select(false, false, true), Is.Null);
        Assert.That(Select(false, true, false), Is.Null);
        Assert.That(JsonSerializer.Serialize(Select(false, true, true)), Is.EqualTo(JsonSerializer.Serialize(first)));
        Assert.That(requests, Has.Count.EqualTo(1), "Repeated selections reuse raw rows, not an admitted decision.");
        Assert.That(PriorityQueryKind(requests[0]), Does.StartWith("batch:"));
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
    }

    [Test]
    public void P1BlackMageColdQueryDoesNotBuildFullCatalogAndLockedSourceDoesNotQuery()
    {
        var model = P1BlackMageQueryModel(out var requests, out _);
        var selected = CombatDragonsongP1Offense.Select(CombatDragonsongP1Offense.Profile90,
            model, target, model.NativeMetadata, _ => true);
        Assert.That(selected?.Key, Is.EqualTo("BLIZZARD_III"));
        Assert.That(requests.All(request => request.TryGetProperty("queryProfile", out _)), Is.True);
        Assert.That(requests, Has.Count.EqualTo(1));
        var keys = requests[0].GetProperty("priorityKeys").EnumerateArray().Select(key => key.GetString()).ToArray();
        Assert.That(keys, Is.EqualTo(new[] { "MANAFONT", "LEY_LINES", "TRIPLECAST", "AMPLIFIER", "XENOGLOSSY",
            "THUNDER_III", "PARADOX", "DESPAIR", "FIRE_IV", "FIRE", "BLIZZARD_III", "BLIZZARD_IV", "FIRE_III", "TRANSPOSE", "SWIFTCAST" }));
        Assert.That(keys, Does.Contain("MANAFONT"), "Do not substitute the different generic BLM priority list.");
        AcceptPlayerPolicyAction(model, selected!, 1);
        var count = requests.Count;
        Assert.That(CombatDragonsongP1Offense.Select(CombatDragonsongP1Offense.Profile90,
            model, target, model.NativeMetadata, _ => true), Is.Null);
        Assert.That(requests, Has.Count.EqualTo(count));
        model.Advance(4, false);
        CombatDragonsongP1Offense.Select(CombatDragonsongP1Offense.Profile90, model, target, model.NativeMetadata, _ => true);
        Assert.That(PriorityQueryKind(requests.Last()), Does.StartWith("batch:"));
        Assert.That(requests.Select(PriorityQueryKind), Does.Not.Contain("full"));
    }

    [TestCase("P1", true, true, 90, true)]
    [TestCase("P2", true, true, 90, false)]
    [TestCase("P6", true, true, 90, false)]
    [TestCase("P1", false, true, 90, false)]
    [TestCase("P1", true, false, 90, false)]
    [TestCase("P1", true, true, 70, false)]
    [TestCase("P1", true, true, 80, false)]
    [TestCase("P1", true, true, 100, false)]
    public void P1BlackMageQueryRoutingPreservesEveryUnselectedScope(string phase, bool owned, bool numerical, int level, bool batch)
    {
        var model = P1BlackMageQueryModel(out var requests, out _, level);
        if (CombatDragonsongP1Offense.Selected(phase, owned, numerical, level))
            CombatDragonsongP1Offense.Select(CombatDragonsongP1Offense.Profile90, model, target, model.NativeMetadata, _ => true);
        else if (level == 90 && numerical && owned)
            CombatDragonsong90ActionPolicy.Select(CombatDragonsong90ActionPolicy.Profile90, model, target, model.NativeMetadata);
        else
            CombatJobActionPolicy.Select("BLM", model, target, model.NativeMetadata);
        Assert.That(requests, Has.Count.EqualTo(1));
        Assert.That(PriorityQueryKind(requests[0]), batch ? Does.StartWith("batch:") : Is.EqualTo("full"));
    }

    [Test]
    public void P1BlackMageOptionalQueryDefaultsToOriginalFullRotation()
    {
        var model = P1BlackMageQueryModel(out var requests, out _);
        CombatBlackMage90Rotation.Select(CombatBlackMage90Rotation.Profile90, model, target, model.NativeMetadata);
        Assert.That(requests.Select(PriorityQueryKind), Is.EqualTo(new[] { "full" }));
    }

    [Test]
    public void P1BlackMageInvalidExplicitQueryCannotReadOrMutateSource()
    {
        var model = P1BlackMageQueryModel(out var requests, out _);
        var before = model.Snapshot.GetRawText();
        Assert.Throws<InvalidOperationException>(() => CombatBlackMage90Rotation.Select(CombatBlackMage90Rotation.Profile90,
            model, target, model.NativeMetadata, actionQueryProfile: "wrong"));
        Assert.That(requests, Is.Empty);
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
    }
}
