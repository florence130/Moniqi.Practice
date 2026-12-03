using AnoMech.Core.Combat;
namespace AnoMech.Tests;
public sealed class NpcManaRecoveryTests
{
    [Test]
    public void SuccessfulReleaseSchedulesSevenIndependentTicksAndDoesNotReplay()
    {
        var state = new NpcManaRecovery(); var id = Guid.NewGuid();
        Assert.That(state.TryConfirmRelease(id,28,90,0,1,out var plan),Is.True);
        Assert.That(plan!.AppliedAt,Is.EqualTo(.623));
        Assert.That(plan.Changes.Select(x=>x.At),Is.EqualTo(new[]{1d,4,7,10,13,16,19}));
        Assert.That(plan.Changes.Sum(x=>x.Amount),Is.EqualTo(3850));
        Assert.That(state.DrainDue(.9),Is.Empty);
        Assert.That(state.DrainDue(4).Count,Is.EqualTo(2));
        Assert.That(state.DrainDue(4),Is.Empty);
        Assert.That(state.TryConfirmRelease(id,28,90,60,61,out _),Is.False);
        Assert.That(state.TryConfirmRelease(Guid.NewGuid(),28,90,59,61,out _),Is.False);
        Assert.That(state.DrainDue(100).Count,Is.EqualTo(5));
    }
    [Test]
    public void PhaseDoesNotResetButRestartClearsOutstandingRecovery()
    {
        var state=new NpcManaRecovery();
        Assert.That(state.TryConfirmRelease(Guid.NewGuid(),24,90,0,3,out _),Is.True);
        Assert.That(state.DrainDue(10).Count,Is.EqualTo(3));
        state.Reset();
        Assert.That(state.DrainDue(100),Is.Empty);
        Assert.That(state.TryConfirmRelease(Guid.NewGuid(),24,90,0,3,out _),Is.True);
    }
    [Test]
    public void DeathOrDispelCancelsTicksWithoutRefundingCooldown()
    {
        var state=new NpcManaRecovery();
        Assert.That(state.TryConfirmRelease(Guid.NewGuid(),28,90,0,1,out _),Is.True);
        state.CancelPending();
        Assert.That(state.DrainDue(30),Is.Empty);
        Assert.That(state.TryConfirmRelease(Guid.NewGuid(),28,90,30,1,out _),Is.False);
        Assert.That(state.TryConfirmRelease(Guid.NewGuid(),28,90,60,1,out _),Is.True);
    }
    [TestCase(25u,90)] [TestCase(24u,89)]
    public void UnsupportedProfilesDoNotActivate(uint job,int level)
    {
        var state=new NpcManaRecovery();
        Assert.That(state.TryConfirmRelease(Guid.NewGuid(),job,level,0,1,out _),Is.False);
        Assert.That(state.DrainDue(100),Is.Empty);
    }
}


