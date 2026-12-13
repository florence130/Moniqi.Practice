using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P1Knights;

namespace AnoMech.Tests;

public sealed partial class DragonsongSourcePlannedActionsTests
{
    [TestCase(false)] [TestCase(true)]
    public void LeyLinesFactorySelectsActualNumericalP1AndContinuousOriginalGroundPlan(bool continuous)
    {
        IScenario block = new DragonsongP1KnightsScenario();
        Start("BLM", scenarioOverride: continuous ? new DragonsongRun([block]) : block);
        typeof(ClientCombatRuntime).GetField("directHitsEnabled", Private)!.SetValue(runtime, true);
        owned.EncounterTargetEffectPolicy = target => DragonsongFight.Of(game.World)?.EncounterTargetEffects(target) ?? [];
        Models().Remove(source); bridge.Dispose();
        NpcCombatPresets.TryGet(source.ClassJob, out var preset);
        bridge = (CombatJobModelBridge)typeof(ClientCombatRuntime).GetMethod("Model", Private)!.Invoke(runtime, [source, preset])!;
        Assert.That(bridge.DsrLeyLinesProfile, Is.EqualTo(CombatDsrLeyLinesRules.Profile90));
        Assert.That(runtime.DsrLeyLinesProfileFor("BLM", 90, true), Is.EqualTo(bridge.DsrLeyLinesProfile));
        var action = bridge.Actions(3573u).Single(a => a.Key == "LEY_LINES");
        Assert.That(runtime.BuildModelPlan(source, boss, bridge, action, false, out var cast), Is.True);
        Assert.That(cast!.PreparedTarget, Is.SameAs(source));
        Assert.That(resolver.BeginPrepared(game.World, source, preset!, cast), Is.True, () => string.Join(" / ", runtime.Results.Select(r => r.Reason).Append(bridge.Failure)));
        Assert.That(resolver.ResolveSupportPrepared(game.World, source, cast.PreparedTarget!, preset!, Guid.NewGuid(), cast), Is.True);
        bridge.Advance(2);
        var next = bridge.Actions().First(a => a.Ready && a.DamagePotency > 0 && a.CastSeconds > 0);
        Assert.That(runtime.BuildModelPlan(source, boss, bridge, next, false, out var followUp), Is.True);
        Assert.That(followUp!.PreparedTarget, Is.SameAs(boss));
        Assert.That(bridge.NativeMetadata(3573u)!.CanTargetSelf, Is.False);
    }
    [TestCase("BLM", 90, false)] [TestCase("BLM", 70, true)] [TestCase("BLM", 80, true)]
    [TestCase("BLM", 100, true)] [TestCase("WHM", 90, true)]
    public void LeyLinesFactoryPreservesOtherContracts(string job, int level, bool numerical)
    {
        Start("BLM");
        Assert.That(runtime.DsrLeyLinesProfileFor(job, level, numerical), Is.Null);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void BenchmarkPlayerBlackMage90SelectsLeyLinesProfileWithoutActualEquipmentOverride(bool selectedDsr90)
    {
        Start("BLM", scenarioOverride: new DragonsongRun([new DragonsongP1KnightsScenario()]));
        typeof(ClientCombatRuntime).GetField("directHitsEnabled", Private)!.SetValue(runtime, true);
        typeof(ClientCombatRuntime).GetMethod("ClearPlayerModel", Private)!.Invoke(runtime, null);
        Assert.That(owned.TryBind(game.Player!, out var playerToken), Is.True);
        var identity = CombatJobCatalog.Find(25)!;
        Assert.That(NpcCombatPresets.TryGet(25, out var preset), Is.True);
        using var playerBridge = runtime.CreatePlayerModel(playerToken!, identity, preset!, preset!.Profile, actual: null, mnk100: null, selectedDsr90: selectedDsr90);
        Assert.That(playerBridge.DsrLeyLinesProfile, Is.EqualTo(selectedDsr90 ? CombatDsrLeyLinesRules.Profile90 : null));
    }
}

public sealed class DragonsongLeyLinesWorldTests
{
    [Test] public void LeyLinesFactoryRequiresTheActualDragonsongWorld()
    {
        FakeGame.Install(); using var game = new Game(); using var runtime = new ClientCombatRuntime(game);
        Assert.That(runtime.DsrLeyLinesProfileFor("BLM", 90, true), Is.Null);
    }

    [TestCase("BLM", 90, true, true)] [TestCase("BLM", 90, false, false)]
    [TestCase("BLM", 70, true, false)] [TestCase("BLM", 80, true, false)]
    [TestCase("BLM", 100, true, false)] [TestCase("WHM", 90, true, false)]
    public void LeyLinesFactorySelectsOnlyNumericalBlm90InTraining(string job, int level, bool numerical, bool selected)
    {
        var fake = FakeGame.Install(); using var game = new Game();
        game.ZoneIn(AnoMech.Scenarios.Training.TrainingZone.Instance, SessionMode.Local);
        fake.Frame(.1f, game.Tick);
        using var runtime = new ClientCombatRuntime(game);
        Assert.That(runtime.DsrLeyLinesProfileFor(job, level, numerical),
            Is.EqualTo(selected ? CombatDsrLeyLinesRules.Profile90 : null));
        Assert.That(runtime.CanEnablePlayerAi, Is.False, "Training AI also requires its confirmed owned BLM90 profile.");
    }
}
