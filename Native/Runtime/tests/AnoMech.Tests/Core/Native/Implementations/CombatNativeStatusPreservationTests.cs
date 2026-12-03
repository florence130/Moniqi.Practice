using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Tests.Core.Native.Implementations;

public class CombatNativeStatusPreservationTests
{
    private static readonly StatusSlot Recruitment=new(1086,0,0,272315764);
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
