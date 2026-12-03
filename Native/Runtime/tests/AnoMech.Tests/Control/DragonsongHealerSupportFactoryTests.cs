using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P6Dragons;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed partial class DragonsongSourcePlannedActionsTests
{
    [TestCase("wroth")] [TestCase("touchdown")] [TestCase("continuous")]
    public void HealerSupportFactorySelectsOwnedNumericalStandaloneAndContinuousWhm(string encounter)
    {
        IScenario block = encounter == "wroth" ? new DragonsongP6WrothFlamesScenario() : new DragonsongP6TouchdownScenario();
        Start("WHM", scenarioOverride: encounter == "continuous" ? new DragonsongRun([block]) : block);
        typeof(ClientCombatRuntime).GetField("directHitsEnabled", Private)!.SetValue(runtime, true);
        Models().Remove(source); bridge.Dispose();
        NpcCombatPresets.TryGet(source.ClassJob, out var preset);
        bridge = (CombatJobModelBridge)typeof(ClientCombatRuntime).GetMethod("Model", Private)!.Invoke(runtime, [source, preset])!;
        Assert.That(bridge.DsrHealerSupportProfile, Is.EqualTo(CombatDsrHealerSupportRules.Profile90));
        Assert.That(bridge.Faulted, Is.False, bridge.Failure);
        Assert.That(runtime.DsrHealerSupportProfileFor("WHM", 90, true), Is.EqualTo(bridge.DsrHealerSupportProfile));
    }

    [Test]
    public void HealerSupportFactoryPreservesUnselectedNumericalContracts()
    {
        Start("WHM");
        Models().Remove(source); bridge.Dispose();
        NpcCombatPresets.TryGet(source.ClassJob, out var preset);
        bridge = (CombatJobModelBridge)typeof(ClientCombatRuntime).GetMethod("Model", Private)!.Invoke(runtime, [source, preset])!;
        Assert.That(bridge.DsrHealerSupportProfile, Is.Null);
        Assert.That(runtime.DsrHealerSupportProfileFor("WHM", 90, false), Is.Null);
    }

    [TestCase(70)] [TestCase(80)] [TestCase(100)]
    public void PlayerSupportFactoryCannotBorrowLevelNinetyContracts(int level)
    {
        Start("WHM");
        Assert.That(runtime.UsesNumericalDsrSupport90(level, true), Is.False);
        Assert.That(runtime.DsrHealerSupportProfileFor("WHM", level, true), Is.Null);
    }

    [TestCase("SCH")] [TestCase("AST")] [TestCase("SGE")]
    public void HealerSupportFactoryDoesNotApplyWhiteMageRulesToAnotherJob(string job)
    {
        Start(job);
        Assert.That(runtime.DsrHealerSupportProfileFor(job, 90, true), Is.Null);
    }
}
