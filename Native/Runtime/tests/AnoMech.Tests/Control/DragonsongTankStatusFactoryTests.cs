using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P6Dragons;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed partial class DragonsongSourcePlannedActionsTests
{
    [TestCase("PLD", "wroth")] [TestCase("WAR", "wroth")]
    [TestCase("PLD", "touchdown")] [TestCase("WAR", "touchdown")]
    [TestCase("PLD", "continuous")] [TestCase("WAR", "continuous")]
    public void TankStatusFactorySelectsOwnedNumericalStandaloneAndContinuousDsr(string job, string encounter)
    {
        IScenario block = encounter == "wroth" ? new DragonsongP6WrothFlamesScenario() : new DragonsongP6TouchdownScenario();
        Start(job, scenarioOverride: encounter == "continuous" ? new DragonsongRun([block]) : block);
        typeof(ClientCombatRuntime).GetField("directHitsEnabled", Private)!.SetValue(runtime, true);
        Models().Remove(source); bridge.Dispose();
        NpcCombatPresets.TryGet(source.ClassJob, out var preset);
        bridge = (CombatJobModelBridge)typeof(ClientCombatRuntime).GetMethod("Model", Private)!.Invoke(runtime, [source, preset])!;
        Assert.That(bridge.TankStatusProfile, Is.EqualTo(CombatDsrTankStatusRules.Profile90));
        Assert.That(bridge.Faulted, Is.False, bridge.Failure);
        Assert.That(runtime.DsrTankStatusProfileFor(job, 90, true), Is.EqualTo(bridge.TankStatusProfile),
            "The actual local-player attributes and NPC numeric factories select the same explicit contract.");
    }

    [TestCase("PLD")] [TestCase("WAR")]
    public void TankStatusFactoryDoesNotEnableTheContractForNonnumericalDsr(string job)
    {
        Start(job);
        Models().Remove(source); bridge.Dispose();
        NpcCombatPresets.TryGet(source.ClassJob, out var preset);
        bridge = (CombatJobModelBridge)typeof(ClientCombatRuntime).GetMethod("Model", Private)!.Invoke(runtime, [source, preset])!;
        Assert.That(bridge.TankStatusProfile, Is.Null);
        Assert.That(runtime.DsrTankStatusProfileFor(job, 90, false), Is.Null);
    }

    [TestCase("PLD", 70)] [TestCase("PLD", 80)] [TestCase("PLD", 100)]
    [TestCase("WAR", 70)] [TestCase("WAR", 80)] [TestCase("WAR", 100)]
    [TestCase("DRK", 90)] [TestCase("GNB", 90)]
    public void TankStatusFactoriesCannotSelectAnotherJobOrLevel(string job, int level)
    {
        Start("WAR");
        Assert.That(runtime.DsrTankStatusProfileFor(job, level, true), Is.Null);
    }

}

public sealed class DragonsongTankStatusWorldTests
{
    [TestCase("PLD")] [TestCase("WAR")]
    public void TankStatusFactoriesRequireTheActualDragonsongWorld(string job)
    {
        FakeGame.Install();
        using var other = new Game();
        using var otherRuntime = new ClientCombatRuntime(other);
        Assert.That(otherRuntime.DsrTankStatusProfileFor(job, 90, true), Is.Null);
    }
}
