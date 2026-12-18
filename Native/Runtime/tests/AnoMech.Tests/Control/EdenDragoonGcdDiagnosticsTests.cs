using AnoMech.Control;
using AnoMech.Core.Combat;

namespace AnoMech.Tests;

public sealed class EdenDragoonGcdDiagnosticsTests
{
    [Test]
    public void LateOnlyBeyondOneHundredMillisecondsAndOncePerAcceptedGcd()
    {
        var watch = new ClientCombatRuntime.PandoraGcdDiagnostic();
        var inputs = new CombatAutomaticInput();
        Assert.That(watch.Observe(inputs, 1, 2.5, false), Is.Null);
        inputs.Tick(2, true, () => (true, (ushort)3, (ushort)4)); // A weave, not a new GCD.
        Assert.That(watch.Observe(inputs, 2, 1.7, false), Is.Null);
        Assert.That(watch.Observe(inputs, 3.600, 0, false), Is.Null);
        Assert.That(watch.Observe(inputs, 3.601, .32, false), Is.EqualTo(.101).Within(.000001));
        Assert.That(watch.Observe(inputs, 3.920, null, false), Is.Null);
        Assert.That(watch.Observe(inputs, 4, 0, false), Is.Null);
        Assert.That(watch.Observe(inputs, 4.01, 0, true), Is.Null);
        Assert.That(watch.Observe(inputs, 4.02, 2.48, false), Is.Null);
        Assert.That(watch.Observe(inputs, 6.61, 0, false), Is.EqualTo(.11).Within(.000001));
    }

    [Test]
    public void NoGuessBeforeRecastAndNoWarningOnTheAcceptedFrame()
    {
        var watch = new ClientCombatRuntime.PandoraGcdDiagnostic();
        var inputs = new CombatAutomaticInput();
        Assert.That(watch.Observe(inputs, 0, null, false), Is.Null);
        Assert.That(watch.Observe(inputs, 1, 0, false), Is.Null);
        Assert.That(watch.Observe(inputs, 2, double.NaN, false), Is.Null);
        Assert.That(watch.Observe(inputs, 3, .5, false), Is.Null);
        Assert.That(watch.Observe(inputs, 3.7, 0, true), Is.Null);
        Assert.That(watch.Observe(inputs, 4, null, false), Is.Null);
    }

    [Test]
    public void PhaseExitNewPullAndClockRewindDiscardThePreviousDeadline()
    {
        var watch = new ClientCombatRuntime.PandoraGcdDiagnostic();
        var first = new CombatAutomaticInput();
        var second = new CombatAutomaticInput();
        Assert.That(watch.Observe(first, 2, .5, false), Is.Null);
        Assert.That(watch.Observe(first, null, 2, false), Is.Null);
        Assert.That(watch.Observe(first, 4, .5, false), Is.Null);
        Assert.That(watch.Observe(second, 6, .5, false), Is.Null);
        Assert.That(watch.Observe(second, 1, 1, false), Is.Null);
        Assert.That(watch.Observe(second, 2.2, null, false), Is.EqualTo(.2).Within(.000001));
    }
}
