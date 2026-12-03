using AnoMech.Core.Native.Interfaces;
namespace AnoMech.Tests;
public sealed class CombatNativeEffectLeaseTests
{
 private static CombatEffectLeaseIdentity Identity()=>new(Guid.NewGuid(),1,Guid.NewGuid(),Guid.NewGuid(),100,100,"test-owner");
 [Test]public void PreparedOwnerCanRetireWithoutMutationButMutatedFailureCannotPretendRestored()
 {var lease=new CombatNativeEffectLease();var id=Identity();Assert.That(lease.Acquire(id,1,100,100,out _),Is.True);Assert.That(lease.MutationStarted,Is.False);Assert.That(lease.Release(id,100,100,out _),Is.True);Assert.That(lease.Acquire(id,2,100,100,out _),Is.True);Assert.That(lease.Begin(id,100,100,out _),Is.True);lease.Fail(id,"Native confirmation uncertain");Assert.That(lease.Release(id,100,100,out _),Is.False);Assert.That(lease.Active,Is.True);Assert.That(lease.MutationStarted,Is.True);}
 [Test]public void ChangedActorOrRunLeaseCannotMutateOrReleaseItsPredecessor()
 {var lease=new CombatNativeEffectLease();var id=Identity();Assert.That(lease.Acquire(id,1,100,100,out _),Is.True);Assert.That(lease.Begin(id with{Generation=2},100,100,out _),Is.False);Assert.That(lease.Begin(id,101,100,out _),Is.False);Assert.That(lease.Release(id with{LeaseId=Guid.NewGuid()},100,100,out _),Is.False);Assert.That(lease.Release(id,100,100,out _),Is.True);}
 [Test]public void AcceptedButUnacknowledgedInputCannotBecomeAnEffectWriteOrPretendRestored()
 {var lease=new CombatNativeEffectLease();var id=Identity();Assert.That(lease.Acquire(id,17,100,100,out _,false),Is.True);Assert.That(lease.NativeSequence,Is.Zero);Assert.That(lease.AcceptedInputSequence,Is.EqualTo(17));Assert.That(lease.ResponseConfirmed,Is.False);Assert.That(lease.Begin(id,100,100,out _),Is.False);Assert.That(lease.MutationStarted,Is.False);lease.Fail(id,"Original target gone before acknowledgement");Assert.That(lease.Release(id,100,100,out _),Is.False);Assert.That(lease.Active,Is.True);}

}
