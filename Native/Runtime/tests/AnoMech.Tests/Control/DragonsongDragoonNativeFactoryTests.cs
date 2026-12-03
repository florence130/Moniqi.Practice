using AnoMech.Control;
using AnoMech.Core.Combat;

namespace AnoMech.Tests;

public sealed partial class DragonsongSourcePlannedActionsTests
{
    [TestCase(false)] [TestCase(true)]
    public void DragoonNativeFactorySelectsOnlyTheOwnedNumericalNinetyModel(bool selected)
    {
        Start("DRG");
        typeof(ClientCombatRuntime).GetField("directHitsEnabled", Private)!.SetValue(runtime, selected);
        Models().Remove(source); bridge.Dispose();
        NpcCombatPresets.TryGet(source.ClassJob, out var preset);
        bridge = (CombatJobModelBridge)typeof(ClientCombatRuntime).GetMethod("Model", Private)!.Invoke(runtime, [source, preset])!;
        Assert.That(bridge.DsrDragoonNativeStatusProfile, Is.EqualTo(selected ? CombatDsrDragoonNativeRules.Profile90 : null));
        Assert.That(bridge.Faulted, Is.False, bridge.Failure);
        Assert.That(runtime.DsrDragoonNativeStatusProfileFor("DRG", 90, selected), Is.EqualTo(bridge.DsrDragoonNativeStatusProfile));
    }

    [TestCase("DRG", 70)] [TestCase("DRG", 80)] [TestCase("DRG", 100)] [TestCase("WHM", 90)]
    public void DragoonNativeFactoryPreservesOtherJobsAndLevels(string job, int level)
    {
        Start("DRG");
        Assert.That(runtime.DsrDragoonNativeStatusProfileFor(job, level, true), Is.Null);
    }
}
