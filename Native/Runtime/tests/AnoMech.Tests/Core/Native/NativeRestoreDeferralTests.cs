using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Tests;

public sealed class NativeRestoreDeferralTests
{
    [Test]
    public void MapReloadWaitsForLateOwnedActorDestructionAndRunsOnce()
    {
        var retirements = 1; var reloads = 0; var lateActor = false;
        var gate = new NativeRestoreDeferral(() => retirements == 0 ? null : "pending");
        gate.Request(() => { Assert.That(lateActor, Is.False); reloads++; });
        lateActor = true; gate.Tick();
        Assert.That(reloads, Is.Zero);
        lateActor = false; retirements = 0; gate.Tick(); gate.Tick();
        Assert.That(reloads, Is.EqualTo(1)); Assert.That(gate.Pending, Is.False);
    }

    [Test]
    public void RetirementFailureRetainsOriginalRestoreWithoutReplacingIt()
    {
        string? failure = "foreign identity"; var first = 0; var second = 0;
        var gate = new NativeRestoreDeferral(() => failure);
        gate.Request(() => first++); gate.Request(() => second++); gate.Tick();
        Assert.That(first + second, Is.Zero); Assert.That(gate.Pending, Is.True);
        failure = null; gate.Tick();
        Assert.That(first, Is.EqualTo(1)); Assert.That(second, Is.Zero);
    }

    [Test]
    public void UnknownReloadOutcomeIsNeverAutomaticallyReplayed()
    {
        var attempts = 0; var gate = new NativeRestoreDeferral(() => null);
        Assert.Throws<InvalidOperationException>(() => gate.Request(() => { attempts++; throw new InvalidOperationException(); }));
        gate.Tick(); Assert.That(attempts, Is.EqualTo(1)); Assert.That(gate.Pending, Is.False);
    }
}
