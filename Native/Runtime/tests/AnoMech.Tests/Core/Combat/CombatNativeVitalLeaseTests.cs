using AnoMech.Core.Native.Interfaces;
namespace AnoMech.Tests;
public sealed class CombatNativeVitalLeaseTests
{
 private static CombatVitalWrite Write(CombatVitalLeaseIdentity key,uint before=100000,uint hp=40000,uint after=120000,uint healed=60000,bool release=false,bool retire=false)=>new(Guid.NewGuid(),key,100000,before,hp,after,healed,101,101,21,90,10,release,retire);
 private static CombatVitalLeaseIdentity Key()=>new(Guid.NewGuid(),2,Guid.NewGuid(),Guid.NewGuid(),100,100);
 [Test]public void ExactNativeMaximumLeaseAllowsHpChangesButNeverUnregisteredMaximumDrift()
 {var lease=new CombatNativeVitalLease();var key=Key();var write=Write(key);Assert.That(lease.Prepare(write,100,100,40000,100000,out var reason),Is.True,reason);Assert.That(lease.Commit(write,100,100,60000,120000,out reason),Is.True,reason);Assert.That(lease.ExpectedMaximum,Is.EqualTo(120000));Assert.That(lease.Validate(100,100,120000),Is.Null);Assert.That(lease.Validate(100,100,120001),Is.Not.Null);Assert.That(lease.Validate(101,100,120000),Is.Not.Null);}
 [Test]public void ChangedRunActorGenerationOrReplayCannotAcquireAnExistingLease()
 {var lease=new CombatNativeVitalLease();var key=Key();var first=Write(key);lease.Prepare(first,100,100,40000,100000,out _);lease.Commit(first,100,100,60000,120000,out _);foreach(var other in new[]{key with{WorldId=Guid.NewGuid()},key with{Generation=3},key with{ActorInstance=Guid.NewGuid()},key with{LeaseId=Guid.NewGuid()}})Assert.That(lease.Prepare(Write(other,120000,60000,132000,72000),100,100,60000,120000,out _),Is.False);Assert.That(lease.Prepare(first,100,100,40000,100000,out _),Is.False);}
 [Test]public void BoundedRetirementRestoresBaselineAndCannotHealOrIncreaseMaximum()
 {var lease=new CombatNativeVitalLease();var key=Key();var first=Write(key);lease.Prepare(first,100,100,40000,100000,out _);lease.Commit(first,100,100,60000,120000,out _);Assert.That(lease.Prepare(Write(key,120000,60000,120000,60001,false,true),100,100,60000,120000,out _),Is.False);var end=Write(key,120000,110000,100000,100000,true,true);Assert.That(lease.Prepare(end,100,100,110000,120000,out var reason),Is.True,reason);Assert.That(lease.Commit(end,100,100,100000,100000,out reason),Is.True,reason);Assert.That(lease.Active,Is.False);}
 [Test]public void PartialPacketReadbackRetainsOutstandingIdentityAndDisablesFurtherWrites()
 {var lease=new CombatNativeVitalLease();var key=Key();var first=Write(key);Assert.That(lease.Prepare(first,100,100,40000,100000,out _),Is.True);Assert.That(lease.Commit(first,100,100,40000,120000,out _),Is.False);Assert.That(lease.Active,Is.True);Assert.That(lease.Failure,Is.Not.Null);Assert.That(lease.Prepare(Write(key,120000,40000,100000,40000,true,true),100,100,40000,120000,out _),Is.False);}
}
