using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    private const string PriorityProfile = "cn-2026.10.06-dsr-policy-action-rows90-v1";
    private CombatJobModelBridge PriorityCacheModel(string job, out List<JsonElement> requests,
        int level = 90, bool cached = true, Func<uint, CombatJobActionMetadata?>? metadata = null)
    {
        var jobId = CombatJobCatalog.Jobs.Single(entry => entry.Key == job).JobId;
        var npc = game.World.Party.AllMembers().OfType<SimPartyNpc>().FirstOrDefault(actor => actor.ClassJob == jobId);
        SimCharacter character;
        if (npc == null) { fake.BattleCharas.Player.ClassJob = (byte)jobId; character = game.Player!; }
        else character = npc;
        Assert.That(transport.TryBind(character, out var token), Is.True);
        Assert.That(NpcCombatPresets.TryGet(jobId, out var preset), Is.True);
        var queries = new List<JsonElement>();
        var id = "priority-cache-" + job + "-" + level;
        var model = new CombatJobModelBridge(request =>
        {
            var row = JsonSerializer.SerializeToElement(request);
            if (row.GetProperty("op").GetString() == "actions") queries.Add(row);
            return engine.Dispatch(request);
        }, transport, metadata ?? (action => new(action, 100, 1)), results.Add,
            id, job, token!, preset!.Profile with { Level = level }, preset.Action.Formula,
            new { procMode = "Never" }, localPlayer: npc == null,
            sourceRevision: cached ? () => engine.SessionRevision(id) : null);
        bridges.Add(model);
        requests = queries;
        return model;
    }
    private static string PriorityQueryKind(JsonElement request)
        => request.TryGetProperty("queryProfile", out _) ? "batch:" + string.Join(",", request.GetProperty("priorityKeys").EnumerateArray().Select(key => key.GetString()))
            : request.TryGetProperty("actionId", out var id) ? "id:" + id.GetUInt32()
            : request.TryGetProperty("actionKey", out var key) ? "key:" + key.GetString() : "full";
    private static CombatJobModelAction[] OriginalPriorityProjection(IReadOnlyList<CombatJobModelAction> all, IReadOnlyList<string> keys)
    {
        var ranks = keys.Select((key, rank) => (key, rank)).ToDictionary(pair => pair.key, pair => pair.rank);
        foreach (var alias in all)
            if (alias.HotbarEntry && alias.ResolvedKey != null && ranks.TryGetValue(alias.Key, out var rank) && !keys.Contains(alias.ResolvedKey))
                ranks[alias.ResolvedKey] = Math.Min(rank, ranks.GetValueOrDefault(alias.ResolvedKey, int.MaxValue));
        return all.Where(action => ranks.ContainsKey(action.Key)).ToArray();
    }

    [Category("PriorityExactKey")]
    [TestCase("WHM", 24)][TestCase("SCH", 28)][TestCase("AST", 33)][TestCase("SGE", 40)]
    public void SupportQueriesKeepTheOriginalHealingRowsWithoutOffenseAdvice(string job, int classJob)
    {
        var model = PriorityCacheModel(job, out var queries);
        model.SeatCandidates = _ => throw new AssertionException("Offense advice cannot filter support.");
        var keys = HealingPriorities.For((uint)classJob, true, true);
        var before = model.Snapshot.GetRawText();
        var first = model.SupportActions(keys);
        Assert.That(first, Is.Not.Empty);
        Assert.That(JsonSerializer.Serialize(model.SupportActions(keys)), Is.EqualTo(JsonSerializer.Serialize(first)));
        var emergency = model.AbsoluteHealingActions();
        var link = model.UnboundFriendlyLinkActions();
        Assert.That(queries.Count, Is.EqualTo(job is "WHM" or "SGE" ? 2 : 1));
        Assert.That(queries.Select(PriorityQueryKind), Has.All.StartsWith("batch:"));
        var all = model.Actions();
        Assert.That(JsonSerializer.Serialize(first), Is.EqualTo(JsonSerializer.Serialize(OriginalPriorityProjection(all, keys))));
        Assert.That(emergency.Select(a => a.Key), Is.EqualTo(all.Where(a => a.AbsoluteHealing).Select(a => a.Key)));
        Assert.That(link.Select(a => a.Key), Is.EqualTo(all.Where(a => a.FriendlyLink && !a.ExplicitFriendlyLink).Select(a => a.Key)));
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
    }

    [Category("PriorityExactKey")]
    [TestCase(70)][TestCase(80)][TestCase(100)]
    public void UnsupportedHealingProfilesKeepTheirCompleteCatalog(int level)
    {
        var model = PriorityCacheModel("WHM", out var queries, level);
        Assert.That(model.SupportActions([]), Is.Empty);
        Assert.That(queries, Is.Empty);
        var actions = model.SupportActions(HealingPriorities.For(24, true, false));
        Assert.That(JsonSerializer.Serialize(actions), Is.EqualTo(JsonSerializer.Serialize(model.Actions())));
        Assert.That(queries.Select(PriorityQueryKind), Is.EqualTo(new[] { "full" }));
    }

    [Category("PriorityExactKey")]
    [Test]
    public void PriorityBatchCachesOnlyItsOwnRawRowsAndCannotSatisfyFullOrUnrelatedIdReads()
    {
        var model = PriorityCacheModel("WAR", out var queries);
        var keys = CombatJobActionPolicy.Priority("WAR");
        var before = model.Snapshot.GetRawText();
        var first = model.ActionsForPriority(PriorityProfile, keys);
        for (var i = 0; i < 3; i++)
            Assert.That(JsonSerializer.Serialize(model.ActionsForPriority(PriorityProfile, keys)), Is.EqualTo(JsonSerializer.Serialize(first)));
        Assert.That(queries, Has.Count.EqualTo(1));
        Assert.That(PriorityQueryKind(queries[0]), Does.StartWith("batch:"));
        Assert.That(model.Actions(7531).Single().Key, Is.EqualTo("RAMPART"));
        Assert.That(PriorityQueryKind(queries.Last()), Is.EqualTo("id:7531"));
        var all = model.Actions();
        Assert.That(PriorityQueryKind(queries.Last()), Is.EqualTo("full"));
        Assert.That(all.Count, Is.GreaterThan(first.Count));
        Assert.That(JsonSerializer.Serialize(first), Is.EqualTo(JsonSerializer.Serialize(OriginalPriorityProjection(all, keys))));
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
    }

    [Category("PriorityExactKey")]
    [Test]
    public void CurrentFullCatalogServesEachPrioritySubsetWithoutDispatchingOrLosingAliases()
    {
        var model = PriorityCacheModel("PLD", out var queries);
        var full = model.Actions();
        foreach (var keys in new IReadOnlyList<string>[] { CombatJobActionPolicy.Priority("PLD"), new[] { "FAST_BLADE" }, new[] { "RIOT_BLADE", "FAST_BLADE" } })
            Assert.That(JsonSerializer.Serialize(model.ActionsForPriority(PriorityProfile, keys)),
                Is.EqualTo(JsonSerializer.Serialize(OriginalPriorityProjection(full, keys))));
        Assert.That(queries.Select(PriorityQueryKind), Is.EqualTo(new[] { "full" }));
        Assert.That(JsonSerializer.Serialize(model.Actions()), Is.EqualTo(JsonSerializer.Serialize(full)));
        Assert.That(queries, Has.Count.EqualTo(1));
    }

    [Category("PriorityExactKey")]
    [Test]
    public void InterleavedIdKeyAndRotationReadsShareOneActorStateUntilItChanges()
    {
        var model = PriorityCacheModel("WAR", out var queries);
        var keys = CombatJobActionPolicy.Priority("WAR");
        for (var i = 0; i < 3; i++)
        {
            Assert.That(model.ActionsForPriority(PriorityProfile, keys), Is.Not.Empty);
            Assert.That(model.Actions(7531).Single().Key, Is.EqualTo("RAMPART"));
            Assert.That(model.ActionByKey("HEAVY_SWING")!.ActionId, Is.EqualTo(31u));
        }
        Assert.That(queries, Has.Count.EqualTo(2));
        model.Advance(.3);
        model.ActionsForPriority(PriorityProfile, keys);
        model.Actions(7531);
        model.ActionByKey("HEAVY_SWING");
        var batch = "batch:" + string.Join(",", keys);
        Assert.That(queries.Select(PriorityQueryKind), Is.EqualTo(new[] { batch, "id:7531", batch, "id:7531" }));
    }

    [Category("PriorityExactKey")]
    [Test]
    public void PriorityExactKeySharesBothBatchesButNeverInfersAnIdCatalogOrMissingKey()
    {
        var model = PriorityCacheModel("WAR", out var queries);
        model.SeatCandidates = _ => ["HEAVY_SWING"];
        Assert.That(model.RotationActions(null, ["HEAVY_SWING", "MAIM"]).Single().Key, Is.EqualTo("HEAVY_SWING"));
        model.SeatCandidates = null;
        model.ActionsForPriority(PriorityProfile, ["MAIM"]);
        Assert.That(model.ActionByKey("HEAVY_SWING")!.ActionId, Is.EqualTo(31u));
        Assert.That(model.ActionByKey("MAIM")!.Key, Is.EqualTo("MAIM"));
        Assert.That(model.ActionByKey("heavy_swing"), Is.Null);
        Assert.That(model.ActionByKey("RAMPART")!.ActionId, Is.EqualTo(7531u));
        Assert.That(model.Actions(31).Single().Key, Is.EqualTo("HEAVY_SWING"));
        Assert.That(model.Actions().Count, Is.GreaterThan(2));
        Assert.That(queries.Select(PriorityQueryKind), Is.EqualTo(new[] {
            "batch:HEAVY_SWING", "batch:MAIM", "key:heavy_swing", "key:RAMPART", "id:31", "full" }));
        engine.Dispatch(new { op = "friendlyLinkCatalog" });
        model.ActionByKey("HEAVY_SWING");
        model.ActionByKey("MAIM");
        Assert.That(queries, Has.Count.EqualTo(6), "Static rule lookups leave both cached batches intact.");
        engine.Dispatch(new { op = "catalog" });
        model.ActionByKey("HEAVY_SWING");
        model.ActionByKey("MAIM");
        Assert.That(queries.Skip(6).Select(PriorityQueryKind), Is.EqualTo(new[] { "key:HEAVY_SWING", "key:MAIM" }));
    }

    [Category("PriorityExactKey")]
    [Test]
    public void PriorityExactKeyKeepsDancerButtonAndReplacementDistinct()
    {
        var model = PriorityCacheModel("DNC", out var queries);
        const string id = "priority-cache-DNC-90";
        Assert.That(engine.Dispatch(new { op = "press", id, action = "STANDARD_STEP", sequence = "dance-start" })
            .GetProperty("accepted").GetBoolean(), Is.True);
        model.Advance(1.6);
        var batch = model.ActionsForPriority(PriorityProfile, ["CASCADE"]);
        Assert.That(batch.Select(a => a.Key), Is.EquivalentTo(new[] { "CASCADE", "EMBOITE" }));
        var button = model.ActionByKey("CASCADE")!;
        var step = model.ActionByKey("EMBOITE")!;
        Assert.That(button.ResolvedKey, Is.EqualTo(step.Key));
        Assert.That(button.Ready, Is.False);
        Assert.That(step.ActionId, Is.Not.EqualTo(button.ActionId));
        Assert.That(queries.Select(PriorityQueryKind), Is.EqualTo(new[] { "batch:CASCADE" }));
        var full = model.Actions();
        foreach (var action in new[] { button, step })
            Assert.That(JsonSerializer.Serialize(action), Is.EqualTo(JsonSerializer.Serialize(full.Single(a => a.Key == action.Key))));
    }

    [Category("PriorityExactKey")]
    [Test]
    public void PriorityIdentityCopiesOrderedKeysAndCachesAnEmptyResult()
    {
        var model = PriorityCacheModel("WAR", out var queries);
        var keys = new[] { "HEAVY_SWING" };
        Assert.That(model.ActionsForPriority(PriorityProfile, keys).Single().Key, Is.EqualTo("HEAVY_SWING"));
        keys[0] = "MAIM";
        Assert.That(model.ActionsForPriority(PriorityProfile, keys).Single().Key, Is.EqualTo("MAIM"));
        Assert.That(model.ActionsForPriority(PriorityProfile, new[] { "UNKNOWN_PRIORITY_KEY" }), Is.Empty);
        Assert.That(model.ActionsForPriority(PriorityProfile, new[] { "UNKNOWN_PRIORITY_KEY" }), Is.Empty);
        Assert.That(queries, Has.Count.EqualTo(3));
        model.ActionsForPriority(PriorityProfile, new[] { "MAIM", "HEAVY_SWING" });
        model.ActionsForPriority(PriorityProfile, new[] { "HEAVY_SWING", "MAIM" });
        Assert.That(queries, Has.Count.EqualTo(5), "Ordered priority identities are distinct even if their initial row membership matches.");
    }

    [Category("PriorityExactKey")]
    [Test]
    public void PriorityCacheUsesOwnSessionAndInvalidatesOnOriginalStateOrGlobalCatalogChanges()
    {
        var model = PriorityCacheModel("WAR", out var queries);
        var keys = CombatJobActionPolicy.Priority("WAR");
        model.ActionsForPriority(PriorityProfile, keys);
        engine.Dispatch(new { op = "create", id = "other-priority", job = "WHM", level = 90 });
        engine.Dispatch(new { op = "advance", id = "other-priority", seconds = 1 });
        model.ActionsForPriority(PriorityProfile, keys);
        Assert.That(queries, Has.Count.EqualTo(1));
        model.Advance(.1);
        model.ActionsForPriority(PriorityProfile, keys);
        Assert.That(queries, Has.Count.EqualTo(2));
        var partner = game.World.Party.AllMembers().First(member => member.EntityId != model.SourceActor.EntityId);
        Assert.That(transport.TryBind(partner, out var friend), Is.True);
        if (model.Resource("PARTY_SIZE") == 1) model.SetFriendlyParty([model.SourceActor, friend!]);
        else model.SetFriendlyParty([model.SourceActor]);
        model.ActionsForPriority(PriorityProfile, keys);
        Assert.That(queries, Has.Count.EqualTo(3));
        engine.Dispatch(new { op = "friendlyLinkCatalog" });
        model.ActionsForPriority(PriorityProfile, keys);
        Assert.That(queries, Has.Count.EqualTo(3), "A read of immutable rules cannot change an actor revision.");
        engine.Dispatch(new { op = "catalog" });
        model.ActionsForPriority(PriorityProfile, keys);
        Assert.That(queries, Has.Count.EqualTo(4));
    }

    [Category("PriorityExactKey")]
    [Test]
    public void PriorityQueriesWithoutRevisionRetainTheExistingUncachedBehavior()
    {
        var model = PriorityCacheModel("WAR", out var queries, cached: false);
        model.ActionsForPriority(PriorityProfile, new[] { "HEAVY_SWING" });
        model.ActionsForPriority(PriorityProfile, new[] { "HEAVY_SWING" });
        model.ActionByKey("HEAVY_SWING");
        model.Actions();
        model.ActionsForPriority(PriorityProfile, new[] { "HEAVY_SWING" });
        Assert.That(queries.Select(PriorityQueryKind), Is.EqualTo(new[] { "batch:HEAVY_SWING", "batch:HEAVY_SWING", "key:HEAVY_SWING", "full", "batch:HEAVY_SWING" }));
    }

    [Category("PriorityExactKey")]
    [Test]
    public void PriorityInputStillUsesOriginalExactKeyAndSourceAvailabilityAfterPress()
    {
        var model = PriorityCacheModel("WAR", out var queries);
        var keys = new[] { "HEAVY_SWING", "MAIM" };
        Assert.That(model.ActionsForPriority(PriorityProfile, keys).Single(action => action.Key == "HEAVY_SWING").Ready, Is.True);
        // Another session is active when the cached WAR input reaches the engine.
        engine.Dispatch(new { op = "create", id = "other-before-press", job = "WHM", level = 90 });
        var otherRevision = engine.SessionRevision("other-before-press");
        Assert.That(model.Press("HEAVY_SWING", "priority-original-input", [target]), Is.True);
        Assert.That(engine.SessionRevision("other-before-press"), Is.EqualTo(otherRevision));
        Assert.That(model.Snapshot.GetProperty("job").GetString(), Is.EqualTo("WAR"));
        Assert.That(queries.Select(PriorityQueryKind), Is.EqualTo(new[] { "batch:HEAVY_SWING,MAIM" }));
        Assert.That(model.ActionByKey("HEAVY_SWING")!.Ready, Is.False);
        Assert.That(PriorityQueryKind(queries[1]), Is.EqualTo("key:HEAVY_SWING"));
        Assert.That(model.ActionsForPriority(PriorityProfile, keys).Single(action => action.Key == "HEAVY_SWING").Ready, Is.False);
        model.Advance(3);
        var after = model.ActionsForPriority(PriorityProfile, keys);
        Assert.That(after.Single(action => action.Key == "MAIM").ComboReady, Is.True);
        Assert.That(model.ActionByKey("HEAVY_SWING")!.Ready, Is.True);
        Assert.That(queries, Has.Count.EqualTo(4));
        var full = model.Actions();
        Assert.That(JsonSerializer.Serialize(after), Is.EqualTo(JsonSerializer.Serialize(OriginalPriorityProjection(full, keys))));
    }

    [Category("PriorityExactKey")]
    [Test]
    public void CachedPriorityRowsStillProjectLiveNativeHealingGeometry()
    {
        var area = false;
        var model = PriorityCacheModel("WHM", out var queries, metadata: action => new(action, 30, 5,
            CanTargetSelf: true, CanTargetParty: true, CanTargetHostile: false, CastType: area ? (byte)2 : (byte)1,
            EffectRange: 10, HasTargetPermissions: true));
        Assert.That(model.ActionsForPriority(PriorityProfile, new[] { "CURE_II" }).Single().AoeHeal, Is.False);
        Assert.That(model.ActionByKey("CURE_II")!.AoeHeal, Is.False);
        area = true;
        Assert.That(model.ActionByKey("CURE_II")!.AoeHeal, Is.True);
        Assert.That(model.ActionsForPriority(PriorityProfile, new[] { "CURE_II" }).Single().AoeHeal, Is.True);
        Assert.That(queries, Has.Count.EqualTo(1), "Only raw source rows are cached; native metadata is projected again.");
    }

    [Category("PriorityExactKey")]
    [Test]
    public void CachedPrioritySelectionRechecksCallerHoldAndNativeMetadata()
    {
        var model = PriorityCacheModel("WAR", out var queries);
        bool deny = false;
        var before = model.Snapshot.GetRawText();
        CombatJobModelAction? Select(Func<uint, CombatJobActionMetadata?> metadata) => CombatJobActionPolicy.Select("WAR", model, target,
            metadata, _ => deny, shortCircuitAdmission: true, actionQueryProfile: PriorityProfile);
        var first = Select(model.NativeMetadata);
        Assert.That(first, Is.Not.Null);
        deny = true;
        Assert.That(Select(model.NativeMetadata), Is.Null);
        deny = false;
        Assert.That(Select(_ => null), Is.Null);
        Assert.That(Select(model.NativeMetadata)?.Key, Is.EqualTo(first!.Key));
        Assert.That(queries, Has.Count.EqualTo(1));
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
    }

    [Category("PriorityExactKey")]
    [Test]
    public void CachedRowsCannotAdmitADeadSourceOrRemainUsableAfterDisposal()
    {
        var model = PriorityCacheModel("WAR", out var queries);
        model.ActionsForPriority(PriorityProfile, new[] { "HEAVY_SWING" });
        var actor = game.World.Party.AllMembers().Single(member => member.EntityId == model.SourceActor.EntityId);
        game.GodMode = false;
        Assert.That(actor.Die(0), Is.True);
        Assert.That(actor.Dead, Is.True);
        var before = model.Snapshot.GetRawText();
        Assert.Throws<InvalidOperationException>(() => model.Press("HEAVY_SWING", "priority-dead", [target]));
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
        Assert.That(queries.Select(PriorityQueryKind), Is.EqualTo(new[] { "batch:HEAVY_SWING", "key:HEAVY_SWING" }));
        model.Dispose();
        Assert.Throws<ObjectDisposedException>(() => model.ActionByKey("HEAVY_SWING"));
        Assert.Throws<ObjectDisposedException>(() => model.ActionsForPriority(PriorityProfile, new[] { "HEAVY_SWING" }));
    }

    [Category("PriorityExactKey")]
    [TestCase(70, false)][TestCase(70, true)][TestCase(80, false)][TestCase(80, true)]
    [TestCase(90, false)][TestCase(90, true)][TestCase(100, false)][TestCase(100, true)]
    public void PriorityExactKeyPreservesDefaultModelActivationRegardlessOfShortCircuit(int level, bool shortCircuit)
    {
        var model = PriorityCacheModel("WAR", out var queries, level);
        CombatJobActionPolicy.Select("WAR", model, target, model.NativeMetadata, shortCircuitAdmission: shortCircuit);
        Assert.That(model.ActionByKey("HEAVY_SWING")!.ActionId, Is.EqualTo(31u));
        var expected = level == 90 ? "batch:" + string.Join(",", CombatJobActionPolicy.Priority("WAR")) : "full";
        Assert.That(queries.Select(PriorityQueryKind), Is.EqualTo(new[] { expected }));
        if (level == 90) Assert.That(queries[0].GetProperty("queryProfile").GetString(), Is.EqualTo(PriorityProfile));
    }

    [Category("PriorityExactKey")]
    [TestCase("WAR", true)][TestCase("BRD", true)][TestCase("NIN", true)][TestCase("BLM", false)]
    public void ExplicitSelectedPolicyNarrowsTheOpenerUnlessItNeedsOffListActions(string job, bool batch)
    {
        var model = PriorityCacheModel(job, out var queries);
        CombatActionPolicy90.Select(CombatActionPolicy90.Profile90, model, target, model.NativeMetadata);
        Assert.That(queries, Is.Not.Empty);
        Assert.That(queries.All(query => query.TryGetProperty("queryProfile", out _)), Is.EqualTo(batch));
        if (!batch) Assert.That(queries.Select(PriorityQueryKind), Does.Contain("full"));
    }

    [Category("PriorityExactKey")]
    [TestCase(70)][TestCase(80)][TestCase(100)]
    public void PriorityReaderRejectsOtherLevelsBeforeQuerying(int level)
    {
        var model = PriorityCacheModel("WAR", out var queries, level);
        var before = model.Snapshot.GetRawText();
        Assert.Throws<InvalidOperationException>(() => model.ActionsForPriority(PriorityProfile, new[] { "HEAVY_SWING" }));
        Assert.That(queries, Is.Empty);
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
    }

    [Category("PriorityExactKey")]
    [Test]
    public void InvalidPriorityIdentityCannotPopulateOrReplaceAValidCache()
    {
        var model = PriorityCacheModel("WAR", out var queries);
        var keys = new[] { "HEAVY_SWING" };
        var before = model.Snapshot.GetRawText();
        Assert.Throws<InvalidOperationException>(() => model.ActionsForPriority("wrong", keys));
        foreach (var invalid in new IReadOnlyList<string>[] { Array.Empty<string>(), new[] { "" }, new[] { " " }, new[] { "HEAVY_SWING", "HEAVY_SWING" }, new[] { "HEAVY_SWING\0" }, Enumerable.Repeat("X", 65).ToArray() })
            Assert.Throws<InvalidOperationException>(() => model.ActionsForPriority(PriorityProfile, invalid));
        Assert.That(queries, Is.Empty);
        model.ActionsForPriority(PriorityProfile, keys);
        Assert.Throws<InvalidOperationException>(() => model.ActionsForPriority("wrong", keys));
        model.ActionsForPriority(PriorityProfile, keys);
        Assert.That(queries, Has.Count.EqualTo(1));
        Assert.That(model.Snapshot.GetRawText(), Is.EqualTo(before));
    }
}

public sealed partial class CombatDsrLeyLinesTests
{
    [Category("PriorityExactKey")]
    [Test]
    public void PriorityExactKeyRechecksLeyLinesGeometryBeforeUsingCapturedRecast()
    {
        var model = Model();
        var baseline = model.ActionByKey("FIRE")!;
        Press(model);
        Step(model, 1);
        var inside = model.ActionsForPriority(CombatJobModelBridge.PriorityQuery90, ["FIRE"]).Single(a => a.Key == "FIRE");
        Assert.That(inside.Availability.GetProperty("capturedRecastTime").GetSingle(), Is.EqualTo(inside.RecastSeconds));
        Assert.That(inside.RecastSeconds, Is.LessThan(baseline.RecastSeconds));
        var revision = engine.DispatchRevision;
        Assert.That(model.ActionByKey("FIRE")!.RecastSeconds, Is.EqualTo(inside.RecastSeconds));
        Assert.That(engine.DispatchRevision, Is.EqualTo(revision));
        caster.SetPosition(new System.Numerics.Vector3(3.01f, 0, 0));
        var outside = model.ActionByKey("FIRE")!;
        Assert.That(outside.RecastSeconds, Is.EqualTo(baseline.RecastSeconds));
        Assert.That(outside.CastSeconds, Is.EqualTo(baseline.CastSeconds));
    }
}
