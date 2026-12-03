using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrHazardActorsTests
{
    [TestCase(25304, 0x330Fu)] [TestCase(25295, 0x330Eu)]
    [TestCase(26815, 0x313Fu)] [TestCase(26817, 0x3140u)] [TestCase(26409, 0x33B6u)]
    public void MechanicEntityExistsBeforeImpactAndReusesItsSource(int actionId, uint oid)
    {
        FakeGame.Install(); using var world = new SimWorld(new EventScheduler());
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => world.Events.Elapsed));
        var encounter = new DsrEncounter(7) { ProtectedPractice = true }; encounter.SetPaused(false);
        var hazard = new Hazard { ActionId = actionId, Origin = new(7, -6), Start = 0, Resolve = .5f };
        encounter.Hazards.Add(hazard);
        var presentation = new DsrHazardActors();
        presentation.Update(encounter, world);
        var source = world.Children.OfType<SimEnemy>().Single();
        Assert.That(source.BNpcBaseId, Is.EqualTo(oid));
        Assert.That(source.SpawnConfig.EnemyList, Is.EqualTo(EnemyListMode.Never));
        Assert.That(source.SpawnConfig.Targetable, Is.False);
        Assert.That(source.Position.X, Is.EqualTo(7));
        Assert.That(presentation.Source(new Cue { ActionId = actionId, At = .5f, Position = new(7, -6) }), Is.SameAs(source));
        presentation.Update(encounter, world);
        Assert.That(world.Children.OfType<SimEnemy>().Count(), Is.EqualTo(1));
        presentation.Clear();
        Assert.That(source.IsActive, Is.False);
    }

    [Test]
    public void LaterBrightspheresWaitForTheirOwnCastWindow()
    {
        FakeGame.Install(); using var world = new SimWorld(new EventScheduler());
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => world.Events.Elapsed));
        var encounter = new DsrEncounter(7) { ProtectedPractice = true }; encounter.SetPaused(false);
        encounter.Hazards.Add(new Hazard { ActionId = 25295, Start = 0, Resolve = 10 });
        var presentation = new DsrHazardActors();
        presentation.Update(encounter, world);
        Assert.That(world.Children.OfType<SimEnemy>(), Is.Empty);
        encounter.Advance(9.1f); presentation.Update(encounter, world);
        Assert.That(world.Children.OfType<SimEnemy>().Count(), Is.EqualTo(1));
        presentation.Clear();
    }

    [Test]
    public void PersistentTearOutlivesInitialImpactButIsRemovedAtItsDeadline()
    {
        FakeGame.Install(); using var world = new SimWorld(new EventScheduler());
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => world.Events.Elapsed));
        var encounter = new DsrEncounter(7) { ProtectedPractice = true }; encounter.SetPaused(false);
        encounter.Hazards.Add(new Hazard { ActionId = 25304, Resolve = 1, PersistentUntil = 5 });
        var presentation = new DsrHazardActors(); presentation.Update(encounter, world);
        var source = world.Children.OfType<SimEnemy>().Single();
        encounter.Advance(3); presentation.Update(encounter, world);
        Assert.That(source.IsActive, Is.True);
        encounter.Advance(2.1f); presentation.Update(encounter, world);
        Assert.That(source.IsActive, Is.False);
    }

    [TestCase(27532, 0x1E8910u, .6f, 0)]
    [TestCase(27537, 0x1EB684u, 1.9f, 0)]
    [TestCase(27542, 0x1EB685u, 1.9f, 0)]
    public void GroundPropsUseTheirOwnSheetAndPendingLifetimeSurvivesHazardRetirement(int action, uint oid, float showAt, int state)
    {
        FakeGame.Install(); using var world = new SimWorld(new EventScheduler());
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => world.Events.Elapsed));
        var encounter = new DsrEncounter(7) { ProtectedPractice = true }; encounter.SetPaused(false);
        var hazard = new Hazard { ActionId = action, Resolve = 1, PersistentUntil = 5, Label = action == 27542 ? "净化池" : "" };
        encounter.Hazards.Add(hazard);
        var presentation = new DsrHazardActors(); presentation.Update(encounter, world);
        Assert.That(world.Children.OfType<SimEventObject>(), Is.Empty);
        encounter.Hazards.Remove(hazard);
        encounter.Advance(showAt); presentation.Update(encounter, world);
        var prop = world.Children.OfType<SimEventObject>().Single();
        Assert.That(prop.EObjRowId, Is.EqualTo(oid));
        Assert.That(prop.SpawnConfig.TimelineState, Is.EqualTo(state));
        presentation.Clear();
        Assert.That(prop.IsActive, Is.False);
    }

    [Test]
    public void RealScenarioPresentsGoldOrbsBeforeResolveAndJumpRemovesThem()
    {
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 28;
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); fake.Frame(1f / 60, game.Tick);
        var scenario = new DsrScenario(DsrStart.P4Eyes, () => true);
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 7));
        for (var frame = 0; frame < 250; frame++) fake.Frame(.1f, game.Tick);
        var estinien = game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == 0x333F);
        Assert.That(estinien.IsActive, Is.True,
            "Resentment keeps Estinien's own source rather than substituting an eye.");
        Assert.That(scenario.Encounter.Cues.Single(cue => cue.ActionId == 26810).SourceActorOID, Is.EqualTo(0x333Fu));
        for (var frame = 0; frame < 124; frame++) fake.Frame(.1f, game.Tick);
        var gold = game.World.Children.OfType<SimEnemy>().Where(actor => actor.BNpcBaseId == 0x3140).ToArray();
        Assert.That(scenario.Encounter.Time, Is.LessThan(39.9f));
        Assert.That(gold, Has.Length.EqualTo(2));
        Assert.That(gold.All(actor => actor.IsActive), Is.True);
        Assert.That(estinien.IsActive, Is.True, "The original eye-chain owner remains throughout the eye phase.");
        game.StartScenario(new(new DsrScenario(DsrStart.P3Nidhogg), new LocalPartyProvider(), null, 0, 8));
        fake.Frame(.1f, game.Tick);
        Assert.That(estinien.IsActive, Is.False);
        Assert.That(gold.All(actor => !actor.IsActive), Is.True);
        Assert.That(game.World.Children.OfType<SimEnemy>().Any(actor => actor.BNpcBaseId == 0x3140), Is.False);
    }

    [Test]
    public void ExplicitSourceOidOverridesAnotherExistingActorAndReusesOnlyItsOwnSource()
    {
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 28;
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); fake.Frame(.1f, game.Tick);
        var scenario = new DsrScenario(DsrStart.P4Eyes, () => true);
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 7)); fake.Frame(.1f, game.Tick);
        var eye = game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == 0x3141);
        for (var emission = 0; emission < 2; emission++)
        {
            scenario.Encounter.Cues.Add(new Cue { ActionId = 26810, Kind = "Raidwide", ActorKey = "LeftEyeP4", SourceActorOID = 0x333F });
            fake.Frame(.1f, game.Tick);
            Assert.That(game.World.Children.OfType<SimEnemy>().Count(actor => actor.BNpcBaseId == 0x333F), Is.EqualTo(1));
            Assert.That(eye.CastActionId, Is.Not.EqualTo(26810));
        }
    }

    [TestCase(26385, 0x313Eu)] [TestCase(26391, 0x313Eu)]
    [TestCase(26380, 0x233Cu)] [TestCase(26409, 0x33B6u)]
    public void DerivedGroundCastsShowBeforeImpactWithoutASecondRelease(int action, uint oid)
    {
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 28;
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); fake.Frame(.1f, game.Tick);
        var scenario = new DsrScenario(DsrStart.P3Nidhogg, () => true);
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 7));
        fake.Frame(.1f, game.Tick);
        var hazard = new Hazard { ActionId = action, Shape = Shape.Tower, Origin = new(7, -6),
            Start = 0, Resolve = 2.5f, Radius = 5, ActorKey = action == 26409 ? "ScarletPrice" : action == 26380 ? "Helper" : "NidhoggDrake" };
        scenario.Encounter.Hazards.Add(hazard);
        for (var frame = 0; frame < 5; frame++) fake.Frame(.1f, game.Tick);
        var emitter = game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == oid && actor.Position.X == 7);
        Assert.That(emitter.CastActionId, Is.EqualTo((uint)action));
        Assert.That(hazard.NativeCastAlreadyPresented, Is.True);
        for (var frame = 0; frame < 25; frame++) fake.Frame(.1f, game.Tick);
        Assert.That(hazard.Resolved, Is.True);
        Assert.That(scenario.Encounter.Cues.Count(cue => cue.Kind == "Resolve" && cue.ActionId == action), Is.EqualTo(1));
        Assert.That(fake.Timeline.Rows.Count(row => row["kind"] == "ability" && row["id"] == action.ToString()), Is.EqualTo(1));
        Assert.That(scenario.Encounter.Failures.Any(failure => failure.Reason.Contains("人数错误")), Is.True,
            "Precasting cannot suppress the actual mechanic or failure checks.");
    }

    [Test]
    public void JumpCancelsDerivedCastBeforeItsRelease()
    {
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 28;
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); fake.Frame(.1f, game.Tick);
        var scenario = new DsrScenario(DsrStart.P3Nidhogg, () => true);
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 7));
        fake.Frame(.1f, game.Tick);
        scenario.Encounter.Hazards.Add(new Hazard { ActionId = 26385, ActorKey = "NidhoggDrake", Start = 0, Resolve = 2.5f });
        for (var frame = 0; frame < 5; frame++) fake.Frame(.1f, game.Tick);
        Assert.That(fake.Timeline.Rows.Any(row => row["kind"] == "cast" && row["id"] == "26385"), Is.True);
        game.StartScenario(new(new DsrScenario(DsrStart.P2Thordan), new LocalPartyProvider(), null, 0, 8));
        for (var frame = 0; frame < 30; frame++) fake.Frame(.1f, game.Tick);
        Assert.That(fake.Timeline.Rows.Any(row => row["kind"] == "ability" && row["id"] == "26385"), Is.False);
    }

    [Test]
    public void LiquidHeavenEnablesDisablesThenRetiresItsOwnGroundEntity()
    {
        var fake = FakeGame.Install(); using var world = new SimWorld(new EventScheduler());
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => world.Events.Elapsed));
        var encounter = new DsrEncounter(7) { ProtectedPractice = true }; encounter.SetPaused(false);
        var hazard = new Hazard { ActionId = 27537, Resolve = 1 };
        encounter.Hazards.Add(hazard);
        var presentation = new DsrHazardActors(); presentation.Update(encounter, world);
        encounter.Hazards.Remove(hazard);
        encounter.Advance(1.9f); presentation.Update(encounter, world);
        var prop = world.Children.OfType<SimEventObject>().Single();
        Assert.That(prop.IsActive, Is.True);
        Assert.That(fake.Timeline.Rows.Any(row => row["id"] == "0x199"), Is.False);
        encounter.Advance(.7f); presentation.Update(encounter, world);
        Assert.That(fake.Timeline.Rows.Count(row => row["id"] == "0x199" && row["p"] == "0x1"), Is.EqualTo(1));
        presentation.Update(encounter, world);
        Assert.That(fake.Timeline.Rows.Count(row => row["id"] == "0x199" && row["p"] == "0x1"), Is.EqualTo(1));
        encounter.Advance(9.3f); presentation.Update(encounter, world);
        Assert.That(fake.Timeline.Rows.Count(row => row["id"] == "0x199" && row["p"] == ""), Is.EqualTo(1));
        Assert.That(prop.IsActive, Is.True);
        encounter.Advance(2.1f); presentation.Update(encounter, world);
        Assert.That(prop.IsActive, Is.False);
    }

    [Test]
    public void ConsumingCleansePoolRemovesOnlyItsNativeEntity()
    {
        FakeGame.Install(); using var world = new SimWorld(new EventScheduler());
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => world.Events.Elapsed));
        var encounter = new DsrEncounter(7) { ProtectedPractice = true }; encounter.SetPaused(false);
        var first = new Hazard { ActionId = 27542, Label = "净化池", Resolve = 1, ReadyAt = 1.85f, PersistentUntil = 5 };
        var second = new Hazard { ActionId = 27542, Label = "净化池", Resolve = 1, ReadyAt = 1.85f, PersistentUntil = 5, Origin = new(10,0) };
        encounter.Hazards.Add(first); encounter.Hazards.Add(second);
        var presentation = new DsrHazardActors(); presentation.Update(encounter, world);
        encounter.Hazards.Clear(); encounter.Advance(1.9f); presentation.Update(encounter, world);
        var props = world.Children.OfType<SimEventObject>().OrderBy(prop => prop.Position.X).ToArray();
        Assert.That(props, Has.Length.EqualTo(2));
        first.Consumed = true; presentation.Update(encounter, world);
        Assert.That(props[0].IsActive, Is.False);
        Assert.That(props[1].IsActive, Is.True);
    }

    [Test]
    public void ActualWrothCrossGetsItsFullFiveSecondPreparationWindow()
    {
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 28;
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); fake.Frame(.1f, game.Tick);
        var scenario = new DsrScenario(DsrStart.P6Dragons, () => true);
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 7));
        for(var frame=0;frame<920;frame++)
        {
            foreach(var orb in game.World.Children.OfType<SimEnemy>().Where(a=>a.BNpcBaseId==0x33B6))
                if(orb.Proxy is{} proxy&&fake.BattleCharas.ActorAt(proxy.Slot)is{} native)native.IsModelReady=true;
            fake.Frame(.1f, game.Tick);
        }
        var crosses = scenario.Encounter.Hazards.Where(hazard => hazard.ActionId == 26409 && Math.Abs(hazard.Resolve - 96.4f) < .01f).ToArray();
        Assert.That(crosses, Has.Length.EqualTo(3));
        Assert.That(crosses.All(hazard => hazard.NativeCastAlreadyPresented), Is.True);
        var actors = game.World.Children.OfType<SimEnemy>().Where(actor => actor.BNpcBaseId == 0x33B6).ToArray();
        Assert.That(actors, Has.Length.EqualTo(9),"All three original orb waves are already present; only the first wave is casting.");
        Assert.That(actors.Count(actor => actor.Proxy is{IsCasting:true,CastActionId:26409,TotalCastTime:>4.5f}), Is.EqualTo(3));
        Assert.That(fake.Timeline.Rows.Any(row => row["kind"] == "ability" && row["id"] == "26409"), Is.False);
    }
}
