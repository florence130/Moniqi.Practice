using System.Numerics;
using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed partial class DragonsongSourcePlannedActionsTests
{
    // Count actual source dispatches, not calls satisfied by the existing revision cache.
    private List<uint?> CountSupportQueries(string job, int level = 90)
    {
        Models().Remove(source);
        bridge.Dispose();
        var queries = new List<uint?>();
        var id = "support-preflight-" + job;
        var nativeData = CombatJobNativeData.LoadEmbedded();
        NpcCombatPresets.TryGet(source.ClassJob, out var preset);
        var metadata = typeof(ClientCombatRuntime).GetMethod("NpcModelActionMetadata", Private)!;
        bridge = new(request =>
        {
            var row = JsonSerializer.SerializeToElement(request);
            if (row.GetProperty("op").GetString() == "actions")
                queries.Add(row.TryGetProperty("actionId", out var action) ? action.GetUInt32() : null);
            return engine.Dispatch(request);
        }, owned, action => (CombatJobActionMetadata?)metadata.Invoke(runtime, [source, action]), _ => { },
            id, job, actor, preset!.Profile with { Level = level }, preset.Action.Formula,
            new { procMode = "Never" }, nativeData, sourceRevision: () => engine.SessionRevision(id));
        bridge.SetFriendlyParty(game.World.Party.AllMembers().Select(member =>
        {
            Assert.That(owned.TryBind(member, out var token), Is.True);
            return token!;
        }).ToArray());
        Models().Add(source, bridge);
        queries.Clear();
        return queries;
    }

    private DsrNpcSupportPlan? ReadPreflightSupport()
    {
        NpcCombatPresets.TryGet(source.ClassJob, out var preset);
        object?[] args = [source, preset, null];
        var accepted = (bool)typeof(ClientCombatRuntime).GetMethod("TryPrepareModelSupport", Private)!.Invoke(runtime, args)!;
        Assert.That(accepted, Is.EqualTo(args[2] != null));
        return (DsrNpcSupportPlan?)args[2];
    }

    private void ComparePreflightLookupWithFullRows(uint actionId)
    {
        var before = bridge.Snapshot.GetRawText();
        var exact = bridge.Actions(actionId);
        var original = bridge.Actions().Where(action => action.ActionId == actionId).ToArray();
        Assert.That(JsonSerializer.Serialize(exact), Is.EqualTo(JsonSerializer.Serialize(original)),
            "Keep every original alias, row order, availability and native metadata projection.");
        Assert.That(bridge.Snapshot.GetRawText(), Is.EqualTo(before));
    }

    private void DisablePreflightHostiles()
    {
        foreach (var enemy in game.World.Children.OfType<SimEnemy>().Where(enemy => enemy.SpawnConfig.IsHostile))
            enemy.SetTargetable(false);
    }

    [TestCase("PLD")][TestCase("WAR")][TestCase("DRG")][TestCase("BRD")]
    [TestCase("WHM")][TestCase("AST")][TestCase("BLM")][TestCase("RDM")]
    public void HealthySupportWithoutHostileOrAutomaticLinkDoesNotReadActionRows(string job)
    {
        Start(job);
        var queries = CountSupportQueries(job);
        DisablePreflightHostiles();
        var before = bridge.Snapshot.GetRawText();
        for (var i = 0; i < 3; i++) Assert.That(ReadPreflightSupport(), Is.Null);
        Assert.That(bridge.HasAutomaticFriendlyLinkInputs, Is.False);
        Assert.That(queries, Is.Empty);
        Assert.That(bridge.Snapshot.GetRawText(), Is.EqualTo(before));
        Assert.That(fake.BattleCharas.ActionEffects, Is.Empty);
    }

    [Test]
    public void HealthyScholarWithRealReadyEosDoesNotReadAnEmptySupportCatalog()
    {
        Start("SCH");
        var queries = CountSupportQueries("SCH");
        DisablePreflightHostiles();
        // Exercise the existing original summon input; do not fabricate a ready pet resource.
        PrepareP6Eos();
        queries.Clear();
        var before = bridge.Snapshot.GetRawText();
        Assert.That(ReadPreflightSupport(), Is.Null);
        Assert.That(queries, Is.Empty);
        Assert.That(bridge.Snapshot.GetRawText(), Is.EqualTo(before));
        Assert.That(bridge.Summons.Single().State, Is.EqualTo("ready"));
    }

    [TestCase(100, false)][TestCase(70, false)][TestCase(69, true)]
    public void RecoveryThresholdKeepsTheOriginalSelectionWithoutEagerHealthyQueries(int healthPercent, bool expected)
    {
        Start("WAR");
        var queries = CountSupportQueries("WAR");
        DisablePreflightHostiles();
        var native = fake.BattleCharas.ActorAt(source.Proxy!.Slot)!;
        native.MaxHealth = 100000;
        native.Health = (uint)healthPercent * 1000;
        var before = bridge.Snapshot.GetRawText();
        var support = ReadPreflightSupport();
        Assert.That(ClientCombatRuntime.NeedsSelfRecoverySupport(source), Is.EqualTo(expected));
        Assert.That(support != null, Is.EqualTo(expected));
        Assert.That(queries, Is.EqualTo(expected ? new uint?[] { null } : Array.Empty<uint?>()));
        Assert.That(bridge.Snapshot.GetRawText(), Is.EqualTo(before), "Preparation must not spend the original cooldown or resources.");
        if (support == null) return;
        Assert.That(support.Cast.ActionId, Is.EqualTo(3552));
        var oldSelection = ClientCombatRuntime.SelectSelfRecoverySupportAction(source, bridge.Actions(),
            CombatJobNativeData.LoadEmbedded().Action, action => bridge.EffectActive(action, actor));
        Assert.That(oldSelection?.ActionId, Is.EqualTo(support.Cast.ActionId));
        runtime.CancelPrepared(source, support.Cast);
        native.Health = native.MaxHealth;
        queries.Clear();
        Assert.That(ReadPreflightSupport(), Is.Null, "Health is checked live, without a stale injured decision.");
        Assert.That(queries, Is.Empty);
        Assert.That(bridge.Actions(3552).Single(a => a.Key == "EQUILIBRIUM").Ready, Is.True);
    }

    [TestCase("dead")][TestCase("despawned")][TestCase("zero-maximum")]
    public void InvalidRecoverySourceDoesNotReadRowsOrOfferRecovery(string state)
    {
        Start("WAR");
        var queries = CountSupportQueries("WAR");
        DisablePreflightHostiles();
        var native = fake.BattleCharas.ActorAt(source.Proxy!.Slot)!;
        native.Health = native.MaxHealth / 2;
        if (state == "dead")
        {
            game.GodMode = false;
            Assert.That(source.Die(0u, "support preflight source-life fixture"), Is.True);
            Assert.That(source.Dead, Is.True, "HP zero alone does not enter the native/simulation death lifecycle.");
        }
        else if (state == "despawned") source.Despawn();
        else native.MaxHealth = 0;
        Assert.That(ClientCombatRuntime.NeedsSelfRecoverySupport(source), Is.False);
        Assert.That(ReadPreflightSupport(), Is.Null);
        Assert.That(queries, Is.Empty);
    }

    [TestCase("WAR", "NASCENT_FLASH", 16464u)]
    [TestCase("AST", "SYNASTRY", 3612u)]
    public void ExplicitFriendlyLinkStillRequiresItsOriginalExplicitInput(string job, string key, uint actionId)
    {
        Start(job);
        var queries = CountSupportQueries(job);
        DisablePreflightHostiles();
        Assert.That(bridge.HasAutomaticFriendlyLinkInputs, Is.False);
        Assert.That(ReadPreflightSupport(), Is.Null);
        Assert.That(queries, Is.Empty);
        var original = bridge.Actions(actionId).Single(action => action.Key == key);
        Assert.That(original.FriendlyLink && original.ExplicitFriendlyLink, Is.True);
        Assert.That(owned.TryBind(recipient, out var target), Is.True);
        Assert.That(bridge.Press(key, "preflight-explicit", [target!], true, true, [target!]), Is.True);
        Assert.That(bridge.CompleteInput("preflight-explicit"), Is.True);
        Step(1.1);
        Assert.That(bridge.FriendlyLinks.Single().Target, Is.EqualTo(target));
        Assert.That(bridge.HasAutomaticFriendlyLinkInputs, Is.False);
        Assert.That(fake.BattleCharas.ActionEffects.Count(effect => effect.Source == source.EntityId && effect.Effect.ActionId == actionId), Is.EqualTo(1));
    }

    [Test]
    public void AutomaticSageLinkRetainsOriginalCatalogOrderRecipientAndNativeConfirmation()
    {
        Start("SGE");
        var queries = CountSupportQueries("SGE");
        DisablePreflightHostiles();
        Assert.That(bridge.HasAutomaticFriendlyLinkInputs, Is.True);
        var support = ReadPreflightSupport();
        Assert.That(support, Is.Not.Null);
        Assert.That(queries, Is.EqualTo(new uint?[] { null }));
        var oldSelection = ClientCombatRuntime.SelectAutomaticFriendlyLinkAction(bridge.Actions());
        Assert.That(support!.Cast.ActionId, Is.EqualTo(oldSelection!.ActionId));
        Assert.That(support.Cast.ActionId, Is.EqualTo(24285));
        Assert.That(support.Target, Is.SameAs(recipient));
        NpcCombatPresets.TryGet(source.ClassJob, out var preset);
        Assert.That(resolver.BeginPrepared(game.World, source, preset!, support.Cast), Is.True);
        Assert.That(bridge.FriendlyLinks, Is.Empty, "Accepted input is not an applied native link.");
        Assert.That(resolver.ResolveSupportPrepared(game.World, source, support.Target, preset!, Guid.NewGuid(), support.Cast), Is.True);
        Step(1.1);
        Assert.That(owned.TryBind(recipient, out var target), Is.True);
        Assert.That(bridge.FriendlyLinks.Single().Target, Is.EqualTo(target));
        Assert.That(fake.BattleCharas.ActionEffects.Count(effect => effect.Source == source.EntityId && effect.Effect.ActionId == 24285), Is.EqualTo(1));
        queries.Clear();
        Assert.That(ReadPreflightSupport(), Is.Null);
        Assert.That(queries, Is.Empty, "A confirmed link does not rebuild its catalog.");
    }

    [Test]
    public void ClosedPositionSupportReadsOnlyItsNativeIdAndDoesNotSpendOnPreparation()
    {
        Start("DNC");
        var queries = CountSupportQueries("DNC");
        DisablePreflightHostiles();
        var before = bridge.Snapshot.GetRawText();
        var support = ReadPreflightSupport();
        Assert.That(support?.Cast.ActionId, Is.EqualTo(16006));
        Assert.That(queries, Is.EqualTo(new uint?[] { 16006 }));
        Assert.That(support!.Target, Is.Not.SameAs(source));
        Assert.That(bridge.Snapshot.GetRawText(), Is.EqualTo(before));
        ComparePreflightLookupWithFullRows(16006);
        runtime.CancelPrepared(source, support.Cast);
        Assert.That(bridge.DancePartner, Is.Null);
        Assert.That(bridge.Actions(16006).Single(action => action.Key == "CLOSED_POSITION").Ready, Is.True);
    }

    private void PreparePreflightLucidMana()
    {
        Assert.That(bridge.Resource("MANA"), Is.EqualTo(10000));
        for (var i = 0; i < 8 && bridge.Resource("MANA") >= 6000; i++)
        {
            var cure = bridge.Actions(131).Single(action => action.Key == "CURE_III");
            Assert.That(cure.Ready, Is.True, cure.Availability.GetRawText());
            Assert.That(cure.ManaCost, Is.EqualTo(1500));
            var sequence = "preflight-mana-cure-" + i;
            Assert.That(bridge.Press(cure.Key, sequence, [actor], true, true, [actor]), Is.True);
            Assert.That(bridge.CompleteInput(sequence), Is.True);
            Step(3);
        }
        // Use the actual original cast costs and natural MP ticks, with unchanged
        // fixture stats. No direct resource write, recast bypass or cancelled cast.
        Assert.That(bridge.Resource("MANA"), Is.LessThan(6000));
        Assert.That(CombatDragonsong90ActionPolicy.SourceCanAct(bridge), Is.True);
        Assert.That(fake.BattleCharas.ActionEffects.Any(effect => effect.Source == source.EntityId && effect.Effect.ActionId == 7562), Is.False);
    }

    [TestCase(false)][TestCase(true)]
    public void LucidLookupUsesTheOriginalIdForOffenseAndSupport(bool supportPath)
    {
        Start("WHM");
        var queries = CountSupportQueries("WHM");
        PreparePreflightLucidMana();
        queries.Clear();
        var manaBefore = bridge.Resource("MANA");
        Assert.That(manaBefore, Is.LessThan(6000));
        var before = bridge.Snapshot.GetRawText();
        DsrNpcCastPlan? cast;
        if (supportPath) cast = ReadPreflightSupport()?.Cast;
        else
        {
            NpcCombatPresets.TryGet(source.ClassJob, out var preset);
            object?[] args = [source, boss, preset, null];
            Assert.That((bool)typeof(ClientCombatRuntime).GetMethod("TryPrepareModel", Private)!.Invoke(runtime, args)!, Is.True);
            cast = (DsrNpcCastPlan?)args[3];
        }
        Assert.That(cast?.ActionId, Is.EqualTo(7562));
        Assert.That(queries, Is.EqualTo(new uint?[] { 7562 }));
        Assert.That(bridge.Resource("MANA"), Is.EqualTo(manaBefore));
        Assert.That(bridge.Snapshot.GetRawText(), Is.EqualTo(before));
        ComparePreflightLookupWithFullRows(7562);
        runtime.CancelPrepared(source, cast!);
        Assert.That(bridge.Actions(7562).Single(action => action.Key == "LUCID_DREAMING").Ready, Is.True);
    }

    [Test]
    public void TrueNorthUsesExactNativeRowsAndKeepsTheOriginalPositionalGuard()
    {
        Start("DRG");
        var queries = CountSupportQueries("DRG");
        var positional = bridge.Actions().Single(action => action.Key == "CHAOTIC_SPRING");
        bridge.Advance(.01);
        queries.Clear();
        boss.SetRotation(0);
        source.SetPosition(boss.Position + new Vector3(0, 0, 3));
        CombatJobModelAction? Select() => (CombatJobModelAction?)typeof(ClientCombatRuntime).GetMethod("TrueNorthFirst", Private)!
            .Invoke(runtime, [source, boss, bridge, positional, false]);
        var before = bridge.Snapshot.GetRawText();
        Assert.That(Select()?.Key, Is.EqualTo("TRUE_NORTH"));
        Assert.That(queries, Is.EqualTo(new uint?[] { 7546 }));
        Assert.That(bridge.Snapshot.GetRawText(), Is.EqualTo(before));
        ComparePreflightLookupWithFullRows(7546);
        source.SetPosition(boss.Position + new Vector3(0, 0, -3));
        queries.Clear();
        Assert.That(Select(), Is.Null);
        Assert.That(queries, Is.Empty);
    }

    [TestCase(70)][TestCase(80)][TestCase(90)][TestCase(100)]
    public void AutomaticLinkPredicateComesFromTheConfiguredOriginalLevelCatalog(int level)
    {
        Start("SGE");
        var queries = CountSupportQueries("SGE", level);
        var original = new CombatFriendlyLinkRules(engine.Dispatch(new { op = "friendlyLinkCatalog" }));
        var expected = original.Rules.Any(rule => rule.Job == "SGE" && level >= rule.MinimumLevel && !rule.ExplicitOnly);
        var before = bridge.Snapshot.GetRawText();
        Assert.That(bridge.HasAutomaticFriendlyLinkInputs, Is.EqualTo(expected));
        Assert.That(queries, Is.Empty);
        Assert.That(bridge.Snapshot.GetRawText(), Is.EqualTo(before));
    }
}
