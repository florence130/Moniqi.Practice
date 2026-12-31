using AnoMech.Core.Combat;
using AnoMech.Scenarios.Dragonsong;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    [TestCase("P1")]
    [TestCase("P1.5")]
    [TestCase("P2")]
    [TestCase("P3")]
    [TestCase("P4")]
    [TestCase("P4.5")]
    [TestCase("P5")]
    [TestCase("P6")]
    [TestCase("P7")]
    public void PhaseLabelAloneCannotEnableAnEncounterSnapshot(string phase)
    {
        var model = Bridge(21);
        model.BossModWindow = new(Phase: phase, PhaseElapsed: 43);
        var before = enemy.Health;
        Assert.That(model.Press("HEAVY_SWING", "ordinary-hit", [target]), Is.True);
        enemy.SetPosition(new System.Numerics.Vector3(300, 0, 300));
        model.Advance(3, false);
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(enemy.Health, Is.EqualTo(before));
        Assert.That(model.BossModWindow.Impact, Is.EqualTo(default(CombatImpactPlan)));
        Assert.That(model.BossModWindow.Plan, Is.EqualTo(default(CombatRotationPlan)));
    }
}

public sealed class EncounterWindowOwnershipTests
{
    [TestCase(24.99f, false, false)]
    [TestCase(25f, true, false)]
    [TestCase(36.9f, true, true)]
    [TestCase(46.87f, false, true)]
    [TestCase(51.31f, false, false)]
    public void MovementWindowsUseTheDutyClock(float elapsed, bool multipleMoves, bool reserve)
    {
        var ordinary = new CombatBossModWindow(Phase: "P3", PhaseElapsed: elapsed);
        var selected = DragonsongCombatWindows.Apply(ordinary);
        Assert.That(selected.Plan.MultipleMovesAhead, Is.EqualTo(multipleMoves));
        Assert.That(selected.Plan.ReserveInstant, Is.EqualTo(reserve));
        Assert.That(ordinary.Plan, Is.EqualTo(default(CombatRotationPlan)));
        var unrelated = DragonsongCombatWindows.Apply(selected with { Phase = "other" });
        Assert.That(unrelated.Impact, Is.EqualTo(default(CombatImpactPlan)));
        Assert.That(unrelated.Plan, Is.EqualTo(default(CombatRotationPlan)));
    }
}
