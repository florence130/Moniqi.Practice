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
        Models().Remove(source); bridge.Dispose();
        NpcCombatPresets.TryGet(source.ClassJob, out var preset);
        bridge = (CombatJobModelBridge)typeof(ClientCombatRuntime).GetMethod("Model", Private)!.Invoke(runtime, [source, preset])!;
        Assert.That(bridge.DsrLeyLinesProfile, Is.EqualTo(CombatDsrLeyLinesRules.Profile90));
        Assert.That(runtime.DsrLeyLinesProfileFor("BLM", 90, true), Is.EqualTo(bridge.DsrLeyLinesProfile));
        var action = bridge.Actions(3573u).Single(a => a.Key == "LEY_LINES");
        Assert.That(runtime.BuildModelPlan(source, boss, bridge, action, false, out var cast), Is.True);
        Assert.That(cast, Is.Not.Null);
        Assert.That(bridge.NativeMetadata(3573u)!.CanTargetSelf, Is.False);
    }
    [TestCase("BLM", 90, false)] [TestCase("BLM", 70, true)] [TestCase("BLM", 80, true)]
    [TestCase("BLM", 100, true)] [TestCase("WHM", 90, true)]
    public void LeyLinesFactoryPreservesOtherContracts(string job, int level, bool numerical)
    {
        Start("BLM");
        Assert.That(runtime.DsrLeyLinesProfileFor(job, level, numerical), Is.Null);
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
