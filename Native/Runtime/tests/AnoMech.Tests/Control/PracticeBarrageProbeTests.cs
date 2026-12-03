using AnoMech.Control;
using AnoMech.Core.Combat;

namespace AnoMech.Tests;

public sealed class PracticeBarrageProbeTests
{
    private object run=null!;
    private PracticeBarrageProbe probe=null!;
    private CombatActorToken source=null!,target=null!;
    [SetUp] public void SetUp()
    {
        run=new();probe=new();var world=Guid.NewGuid();
        source=new(world,1,Guid.NewGuid(),1,1);target=new(world,1,Guid.NewGuid(),2,2);
    }
    private void Buff()
    {probe.ReserveBuff(run,source,target,10);probe.ConfirmBuff(true,8,9);}

    [Test] public void OneConfirmedBuffPermitsOneArrowInputWithoutClaimingDamageAcceptance()
    {
        Buff();Assert.That(probe.AwaitingShot(run,11),Is.True);
        probe.ReserveShot(run,source,target,11,9);probe.ConfirmShot(true,9,10);
        Assert.That(probe.Stage,Is.EqualTo("arrow-input-confirmed"));
        Assert.That(probe.CanStart(run),Is.False);Assert.That(probe.AwaitingShot(run,12),Is.False);
        Assert.Throws<InvalidOperationException>(()=>probe.ReserveShot(run,source,target,12,10));
    }
    [TestCase(false,9)] [TestCase(true,8)] [TestCase(true,0)]
    public void RefusedUnconfirmedOrQueuedBuffCannotFireAnArrow(bool accepted,int after)
    {
        probe.ReserveBuff(run,source,target,10);probe.ConfirmBuff(accepted,8,(ushort)after);
        Assert.That(probe.Stage,Is.EqualTo("stopped"));Assert.That(probe.CanStart(run),Is.False);
        Assert.Throws<InvalidOperationException>(()=>probe.ReserveShot(run,source,target,11,(ushort)after));
    }
    [Test] public void NativeAttemptIsReservedBeforeAnUnknownResultAndNeverRetried()
    {
        probe.ReserveBuff(run,source,target,10);
        Assert.That(probe.AwaitingShot(run,11),Is.False);
        Assert.Throws<InvalidOperationException>(()=>probe.ReserveBuff(run,source,target,11));
    }
    [TestCase(18.001)] [TestCase(9)] [TestCase(double.NaN)] [TestCase(double.PositiveInfinity)]
    public void ExpiredOrInvalidClockCannotReleaseTheArrow(double now)
    {
        Buff();Assert.Throws<InvalidOperationException>(()=>probe.ReserveShot(run,source,target,now,9));
        Assert.That(probe.Stage,Is.EqualTo("stopped"));
    }
    [TestCase("run")] [TestCase("source")] [TestCase("target")] [TestCase("input")]
    public void ChangedIdentityOrInterveningInputStopsWithoutSubmittingAnotherAction(string change)
    {
        Buff();Assert.Throws<InvalidOperationException>(()=>probe.ReserveShot(change=="run"?new():run,
            change=="source"?source with{InstanceId=Guid.NewGuid()}:source,
            change=="target"?target with{InstanceId=Guid.NewGuid()}:target,11,change=="input"?(ushort)10:(ushort)9));
        Assert.That(probe.Stage,Is.EqualTo("stopped"));
    }
    [Test] public void FreshRunGetsFreshReservationAndSequenceWrapIsValid()
    {
        Buff();var next=new object();Assert.That(probe.CanStart(next),Is.True);
        probe.ReserveBuff(next,source,target,0);probe.ConfirmBuff(true,ushort.MaxValue,1);
        probe.ReserveShot(next,source,target,1,1);probe.ConfirmShot(true,1,2);
        Assert.That(probe.Stage,Is.EqualTo("arrow-input-confirmed"));
    }
    [Test] public void FailedArrowInputRetiresBothSteps()
    {
        Buff();probe.ReserveShot(run,source,target,11,9);probe.ConfirmShot(false,9,9);
        Assert.That(probe.Stage,Is.EqualTo("stopped"));Assert.That(probe.CanStart(run),Is.False);
        Assert.Throws<InvalidOperationException>(()=>probe.ConfirmShot(true,9,10));
    }
    [Test] public void DifferentWorldOrGenerationCannotStart()
    {
        Assert.Throws<InvalidOperationException>(()=>probe.ReserveBuff(run,source,target with{Generation=2},10));
        Assert.Throws<InvalidOperationException>(()=>probe.ReserveBuff(run,source,target with{WorldId=Guid.NewGuid()},10));
    }
}
