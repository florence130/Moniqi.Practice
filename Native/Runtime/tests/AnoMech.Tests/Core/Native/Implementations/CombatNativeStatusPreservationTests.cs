using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Tests.Core.Native.Implementations;

public class CombatNativeStatusPreservationTests
{
    private static readonly StatusSlot Recruitment=new(1086,0,0,272315764);
    [TestCase(0, 1200, 20)]
    [TestCase(7, 1193, 13)]
    [TestCase(20, 1180, 0)]
    [TestCase(1300, 0, 0)]
    public void InnConsumablesUseElapsedTimeAcrossRetriesAndNeverAdoptPracticeMedicine(int elapsed, int food, int medicine)
    {
        var original = new StatusSlot[60];
        original[1] = new(48, 10702, 1200, 7);
        original[33] = new(49, 10603, 20, 7);
        var inn = new InnConsumables(7, 0, original);
        Assert.That(inn.Restore(7, original, elapsed), Is.Null, "Unowned stays keep their own status list");
        Assert.That(inn.Matches(7, 49, 10603, 7), Is.True);
        Assert.That(inn.Matches(7, 49, 10604, 7), Is.False);
        Assert.That(inn.Matches(7, 49, 10603, 8), Is.False);
        inn.Project(7);
        inn.Project(7);
        Assert.That(inn.Matches(7, 49, 10603, 7), Is.False);
        var current = new StatusSlot[60];
        current[1] = new(2932, 50, 60, 7);
        current[2] = new(49, 10603, 29, 7);
        Assert.That(inn.Restore(8, current, elapsed), Is.Null);
        var result = inn.Restore(7, current, elapsed)!;
        Assert.That(result[1], Is.EqualTo(current[1]));
        Assert.That(result.Count(s => s.StatusId == 48), Is.EqualTo(food > 0 ? 1 : 0));
        Assert.That(result.Count(s => s.StatusId == 49), Is.EqualTo(medicine > 0 ? 1 : 0));
        if (food > 0) Assert.That(result.Single(s => s.StatusId == 48), Is.EqualTo(original[1] with { RemainingTime = food }));
        if (medicine > 0) Assert.That(result[33], Is.EqualTo(original[33] with { RemainingTime = medicine }));
        Assert.That(original[33].RemainingTime, Is.EqualTo(20));
    }

    [Test] public void OriginalUnownedPathsKeepTheirExistingPacket()
    {
        var requested=new StatusSlot[60];
        Assert.That(CombatNativeStatusPreservation.Compose(false,requested,[Recruitment]),Is.SameAs(requested));
    }
    [Test] public void RunCleanupRetainsLiveRecruitmentIdentityAndParameter()
    {
        var current=new StatusSlot[60];current[35]=Recruitment;current[2]=new(43,0,50,17);
        var result=CombatNativeStatusPreservation.Compose(true,new StatusSlot[60],current);
        Assert.That(result[35],Is.EqualTo(Recruitment));
        Assert.That(result.Count(s=>s.StatusId!=0),Is.EqualTo(1));
        Assert.That(current[2].StatusId,Is.EqualTo(43));
    }
    [Test] public void OccupiedOriginalSlotUsesAFreeSlotWithoutReplacingCombatEffects()
    {
        var current=new StatusSlot[60];current[0]=Recruitment;
        var requested=new StatusSlot[60];requested[0]=new(1878,0,20,5);
        var result=CombatNativeStatusPreservation.Compose(true,requested,current);
        Assert.That(result[0],Is.EqualTo(requested[0]));Assert.That(result[1],Is.EqualTo(Recruitment));
        Assert.That(requested[1].StatusId,Is.Zero);
    }
    [Test] public void VitalPacketAlreadyContainingTheSameStatusDoesNotDuplicateIt()
    {
        var result=CombatNativeStatusPreservation.Compose(true,[Recruitment],[Recruitment]);
        Assert.That(result.Count(s=>s.StatusId==1086),Is.EqualTo(1));
    }
    [Test] public void RealRemovalIsNotResurrectedFromAnEarlierSnapshot()
    {
        var before=CombatNativeStatusPreservation.Compose(true,[],[Recruitment]);
        Assert.That(before.Any(s=>s.StatusId==1086),Is.True);
        Assert.That(CombatNativeStatusPreservation.Compose(true,[],[]),Is.Empty);
    }
    [TestCase(1,0u)] [TestCase(0,9u)]
    public void ConflictingSimulatorStatusIsRejected(int parameter,uint source)
        =>Assert.Throws<InvalidOperationException>(()=>CombatNativeStatusPreservation.Compose(true,[new(1086,(ushort)parameter,0,source)],[Recruitment]));
    [Test] public void FullPacketDoesNotSilentlyDropRetainedStatus()
        =>Assert.Throws<InvalidOperationException>(()=>CombatNativeStatusPreservation.Compose(true,Enumerable.Repeat(new StatusSlot(155,0,20,1),60).ToArray(),[Recruitment]));
    [Test] public void DuplicateCurrentStatusCannotBeReconstructedAmbiguously()
        =>Assert.Throws<InvalidOperationException>(()=>CombatNativeStatusPreservation.Compose(true,[],[Recruitment,Recruitment]));
    [Test] public void UnknownOrCombatStatusesAreNotKeptByThisException()
    {
        var requested=new StatusSlot[60];
        Assert.That(CombatNativeStatusPreservation.Compose(true,requested,[new(1086,1,0,2),new(43,0,50,2),new(9999,0,0,2)]),Is.SameAs(requested));
    }
}
