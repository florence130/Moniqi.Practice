using AnoMech.Core.Combat;

namespace AnoMech.Tests;

public sealed class DirectTargetPolicyTests
{
    [Test]
    public void OrdinarySeatsDoNotInheritAnyAreaSnapshot()
    {
        var policy = new DirectTargetPolicy();
        Assert.That(policy.Capture(1), Is.False);
        Assert.That(policy.Capture(8), Is.False);
        Assert.That(policy.FilterOnConfirmation(8), Is.False);
        Assert.That(policy.RespectConfirmedArea, Is.False);
        Assert.That(policy.RequiresTargetable(confirmed: false, manual90: false), Is.True);
    }

    [Test]
    public void ReleaseAreaAlwaysChecksTheActualTargetsEvenIfOnlyOneRemains()
    {
        var policy = new DirectTargetPolicy { ReleaseArea = true };
        Assert.That(policy.Capture(1), Is.True);
        Assert.That(policy.FilterOnConfirmation(1), Is.True);
        Assert.That(policy.UseEffectGeometry, Is.False);
        Assert.That(policy.RespectConfirmedArea, Is.True);
        Assert.That(policy.RequiresTargetable(confirmed: true, manual90: false), Is.True);
    }

    [Test]
    public void SynchronizedAreaAndManualInputHaveDifferentSingleTargetContracts()
    {
        var encounter = new DirectTargetPolicy { SynchronizedEncounter = true };
        var manual = new DirectTargetPolicy { Manual = true };
        Assert.That(encounter.Capture(1), Is.False);
        Assert.That(manual.Capture(1), Is.True);
        foreach (var policy in new[] { encounter, manual })
        {
            Assert.That(policy.Capture(2), Is.True);
            Assert.That(policy.FilterOnConfirmation(1), Is.False);
            Assert.That(policy.FilterOnConfirmation(2), Is.True);
            Assert.That(policy.UseEffectGeometry, Is.True);
        }
    }

    [Test]
    public void AConfirmedPlannedHitKeepsItsWindowOnlyForTheSelectedContract()
    {
        var manual = new DirectTargetPolicy { Manual = true };
        var plan = manual with { PlannedArea = true };
        Assert.That(manual.RequiresTargetable(confirmed: true, manual90: true), Is.True);
        Assert.That(plan.RequiresTargetable(confirmed: true, manual90: true), Is.False);
        Assert.That(plan.RequiresTargetable(confirmed: false, manual90: true), Is.True);
        var maximum = new DirectTargetPolicy { Level100Rules = true };
        Assert.That(maximum.Capture(1), Is.True);
        Assert.That(maximum.RequiresTargetable(confirmed: true, manual90: false), Is.True);
    }
}
