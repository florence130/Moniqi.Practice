using System.Runtime.InteropServices;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;
using FFXIVClientStructs.FFXIV.Client.Game.Network;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
namespace AnoMech.Tests;
public sealed class CombatPetRetirementTests
{
    [Test]public void ActualSdkPetSpawnWritesOnlyOwnerAndPetSubkind()
    {
        var packet=new CommonSpawnData{OwnerId=0xE0000000,ObjectKind=ObjectKind.BattleNpc,SubKind=5,ModelChara=2618,Level=90,BaseId=10490};
        var before=MemoryMarshal.AsBytes(MemoryMarshal.CreateSpan(ref packet,1)).ToArray();
        BattleCharas.WritePetSpawnIdentity(ref packet,new(0x10FFFE01,18));
        Assert.That(packet.OwnerId,Is.EqualTo(0x10FFFE01));Assert.That(packet.SubKind,Is.EqualTo((byte)BattleNpcSubKind.Pet));
        var ownerOffset=(int)Marshal.OffsetOf<CommonSpawnData>(nameof(CommonSpawnData.OwnerId));var subOffset=(int)Marshal.OffsetOf<CommonSpawnData>(nameof(CommonSpawnData.SubKind));
        var after=MemoryMarshal.AsBytes(MemoryMarshal.CreateSpan(ref packet,1)).ToArray();
        for(var i=0;i<before.Length;i++)if(i<ownerOffset||i>=ownerOffset+4)if(i!=subOffset)Assert.That(after[i],Is.EqualTo(before[i]),"Native byte "+i);
    }
    [Test]public void ReservedSlotIsHeldUntilExactLateArrivalIsDestroyedAndAbsenceReadsBack()
    {
        CombatPetIdentity? actor=null;var released=new List<int>();var destroyed=new List<int>();
        var q=new CombatPetRetirementQueue(_=>actor,slot=>{destroyed.Add(slot);actor=null;},released.Add,()=>1);
        var r=new CombatPetRetirementRequest(9,0x4000FE09,0x10FFFE01,2618);q.Schedule(r);q.Schedule(r);
        q.Tick();q.Tick();Assert.That(q.Pending,Is.EqualTo(1));Assert.That(released,Is.Empty);
        actor=new(r.EntityId,r.OwnerEntityId,r.ModelCharaId,2);q.Tick();Assert.That(q.Pending,Is.Zero);
        Assert.That(destroyed,Is.EqualTo(new[]{9}));Assert.That(released,Is.EqualTo(new[]{9}));q.Tick();Assert.That(destroyed,Has.Count.EqualTo(1));
    }
    [Test]public void MissingPacketUsesExistingTwentyFrameContractWithoutDestroyingAnything()
    {
        var destroyed=0;var released=0;var q=new CombatPetRetirementQueue(_=>null,_=>destroyed++,_=>released++,()=>1);
        q.Schedule(new(9,0x4000FE09,0x10FFFE01,2618));for(var i=0;i<19;i++)q.Tick();Assert.That(q.Pending,Is.EqualTo(1));Assert.That(released,Is.Zero);
        q.Tick();Assert.That(q.Pending,Is.Zero);Assert.That(destroyed,Is.Zero);Assert.That(released,Is.EqualTo(1));
    }
    [TestCase(true)][TestCase(false)]public void ForeignSlotOrChangedManagerRetainsContainedFailureWithoutWrites(bool foreignSlot)
    {
        var writes=0;nint context=1;CombatPetIdentity? actor=null;
        var q=new CombatPetRetirementQueue(_=>actor,_=>writes++,_=>writes++,()=>context);q.Schedule(new(9,0x4000FE09,0x10FFFE01,2618));
        if(foreignSlot)actor=new(999,888,777,5);else context=2;
        q.Tick();Assert.That(q.Pending,Is.EqualTo(1));Assert.That(q.Failure,Is.Not.Null);Assert.That(writes,Is.Zero);q.Tick();Assert.That(writes,Is.Zero);
    }
    [Test]public void NativeDestroyWithoutAbsenceDoesNotReleaseReservationOrReplay()
    {
        var writes=0;var releases=0;var actor=new CombatPetIdentity(0x4000FE09,0x10FFFE01,2618,2);
        var q=new CombatPetRetirementQueue(_=>actor,_=>writes++,_=>releases++,()=>1);q.Schedule(new(9,actor.EntityId,actor.OwnerEntityId,actor.ModelCharaId));
        q.Tick();q.Tick();Assert.That(q.Pending,Is.EqualTo(1));Assert.That(q.Failure,Does.Contain("absence"));Assert.That(writes,Is.EqualTo(1));Assert.That(releases,Is.Zero);
    }
}
