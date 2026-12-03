using System.Runtime.InteropServices;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Implementations;

namespace AnoMech.Tests;

public sealed class PracticeWeaponContextTests
{
    private sealed class Memory:IPracticeWeaponMemory
    {
        internal PracticeWeaponFrame Frame=new(0x1000,0x2000,42,0x3000,1000,0x4000,0x4048,
            Enumerable.Range(0,0x48).Select(i=>(byte)i).ToArray(),new byte[0x48],0x4001,Data(31,3),Data(79,0));
        internal int Writes,FailWrite;internal Action? OnRead,AfterWrite;internal bool ReadbackMismatch;
        public PracticeWeaponFrame Read(){OnRead?.Invoke();return Frame;}
        public NativeEquippedItemData Item(uint id,uint job,int slot)=>Data((byte)(id%251),slot==0?CombatJobCatalog.Find(job)!.Role=="ranged"?(byte)25:(byte)3:(byte)0);
        public void WriteSlot(PracticeWeaponFrame owner,int slot,NativeEquippedItemData data)
        {
            if(!PracticeWeaponCacheSession.SameIdentity(owner,Frame))throw new InvalidOperationException("Write owner changed");
            Writes++;if(Writes==FailWrite)throw new InvalidOperationException("Injected native cache write failure");
            if(ReadbackMismatch){var bytes=data.Copy();bytes[0x70]^=1;data=NativeEquippedItemData.From(bytes);}
            Frame=slot==0?Frame with{Main=data}:Frame with{Off=data};
            AfterWrite?.Invoke();
        }
        public void WriteMask(PracticeWeaponFrame owner,uint ownedMask,uint mask){if(!PracticeWeaponCacheSession.SameIdentity(owner,Frame))throw new InvalidOperationException("Write owner changed");Writes++;if(Writes==FailWrite)throw new InvalidOperationException("Injected native mask write failure");Frame=Frame with{ValidMask=(Frame.ValidMask&~ownedMask)|(mask&ownedMask)};}
    }
    private static NativeEquippedItemData Data(byte seed,byte range)
    {var bytes=Enumerable.Range(0,NativeEquippedItemData.Size).Select(i=>(byte)(seed+i)).ToArray();bytes[0x57]=range;return NativeEquippedItemData.From(bytes);}
    private static void OccupyOffhand(Memory memory)
    {var bytes=new byte[0x48];BitConverter.GetBytes(35264u).CopyTo(bytes,0x10);memory.Frame=memory.Frame with{OffInventory=bytes,ValidMask=memory.Frame.ValidMask|2};}
    [Test]public void TypedNativeItemDataPreservesTheEntireOriginalBlock()
    {
        var bytes=Enumerable.Range(0,0xA0).Select(i=>(byte)i).ToArray();var data=NativeEquippedItemData.From(bytes);
        Assert.That(Marshal.SizeOf<NativeEquippedItemData>(),Is.EqualTo(0xA0));Assert.That(data.WeaponRange,Is.EqualTo(0x57));
        Assert.That(data.Copy(),Is.EqualTo(bytes));Assert.Throws<InvalidDataException>(()=>NativeEquippedItemData.From(new byte[0x9F]));
    }
    [Test]public void ProfilesReuseAllStandardExistingWeaponPresetsAndExcludeBlueMage()
    {
        Assert.That(PracticeWeaponProfile.All.Select(p=>p.Job).Order(),Is.EqualTo(CombatJobCatalog.Jobs.Select(p=>p.JobId).Order()));
        Assert.That(PracticeWeaponProfile.All.All(p=>p.MainHand>0),Is.True);Assert.That(PracticeWeaponProfile.All.Single(p=>p.OffHand!=0).Job,Is.EqualTo(19));
        Assert.Throws<InvalidOperationException>(()=>PracticeWeaponProfile.Find(36));
    }
    [TestCase(19u)] [TestCase(21u)] [TestCase(32u)] [TestCase(37u)]
    [TestCase(24u)] [TestCase(28u)] [TestCase(33u)] [TestCase(40u)]
    [TestCase(20u)] [TestCase(22u)] [TestCase(30u)] [TestCase(34u)] [TestCase(39u)] [TestCase(41u)]
    [TestCase(23u)] [TestCase(31u)] [TestCase(38u)] [TestCase(25u)] [TestCase(27u)] [TestCase(35u)] [TestCase(42u)]
    public void EveryStandardProfileProjectsCompleteRowsAndRestoresOriginalRealInventory(uint job)
    {
        var memory=new Memory();var profile=PracticeWeaponProfile.Find(job);if(profile.OffHand!=0)OccupyOffhand(memory);
        var before=memory.Frame;var session=new PracticeWeaponCacheSession(memory);
        session.Apply(profile);Assert.That(session.Validate(),Is.Null);Assert.That(session.Active,Is.True);
        Assert.That(memory.Frame.Main.Same(memory.Item(profile.MainHand,job,0)),Is.True);
        Assert.That(memory.Frame.ValidMask&3u,Is.EqualTo(profile.OffHand==0?1u:3u));
        Assert.That(memory.Frame.MainInventory,Is.EqualTo(before.MainInventory));Assert.That(memory.Frame.OffInventory,Is.EqualTo(before.OffInventory));
        session.Restore();Assert.That(session.Active,Is.False);Assert.That(memory.Frame.Main.Same(before.Main),Is.True);
        Assert.That(memory.Frame.Off.Same(before.Off),Is.True);Assert.That(memory.Frame.ValidMask,Is.EqualTo(before.ValidMask));
    }
    [TestCase(0u)] [TestCase(1u)] [TestCase(2u)] [TestCase(3u)]
    public void OriginalInvalidBitsAndOpaqueSlotBytesRestoreExactlyWithoutChangingOtherMaskBits(uint bits)
    {
        var memory=new Memory();memory.Frame=memory.Frame with{ValidMask=0x10000|bits};var before=memory.Frame;
        var session=new PracticeWeaponCacheSession(memory);session.Apply(PracticeWeaponProfile.Find(23));
        memory.Frame=memory.Frame with{ValidMask=memory.Frame.ValidMask|0x400000};Assert.That(session.Validate(),Is.Null);
        session.Restore();Assert.That(memory.Frame.ValidMask,Is.EqualTo(0x410000|bits));
        Assert.That(memory.Frame.Main.Copy(),Is.EqualTo(before.Main.Copy()));Assert.That(memory.Frame.Off.Copy(),Is.EqualTo(before.Off.Copy()));
    }
    [Test]public void PaladinOffhandThenDancerInvalidatesOnlyOffhandAndRestoresTheFirstSnapshot()
    {
        var memory=new Memory();OccupyOffhand(memory);var before=memory.Frame;var session=new PracticeWeaponCacheSession(memory);
        session.Apply(PracticeWeaponProfile.Find(19));var shield=memory.Frame.Off;Assert.That(shield.Same(before.Off),Is.False);
        session.Apply(PracticeWeaponProfile.Find(38));Assert.That(memory.Frame.Off.Same(before.Off),Is.True);Assert.That(memory.Frame.ValidMask&3u,Is.EqualTo(before.ValidMask&2u|1));
        session.Restore();Assert.That(memory.Frame.Off.Same(before.Off),Is.True);Assert.That(memory.Frame.Main.Same(before.Main),Is.True);
    }
    [TestCase("manager")] [TestCase("player")] [TestCase("entity")] [TestCase("inventories")] [TestCase("inventoryType")] [TestCase("mainAddress")] [TestCase("realItem")]
    public void ChangingRealIdentityBlocksFurtherProjectionAndRestorationWithoutWriting(string field)
    {
        var memory=new Memory();var session=new PracticeWeaponCacheSession(memory);session.Apply(PracticeWeaponProfile.Find(23));
        memory.Frame=field switch{
            "manager"=>memory.Frame with{Manager=0x9000},"player"=>memory.Frame with{Player=0x9000},"entity"=>memory.Frame with{Entity=43},
            "inventories"=>memory.Frame with{Inventories=0x9000},"inventoryType"=>memory.Frame with{InventoryType=11000},
            "mainAddress"=>memory.Frame with{MainAddress=0x9000},_=>memory.Frame with{MainInventory=new byte[0x48]}};
        var writes=memory.Writes;Assert.That(session.Validate(),Is.Not.Null);
        Assert.Throws<InvalidOperationException>(()=>session.Apply(PracticeWeaponProfile.Find(38)));Assert.Throws<InvalidOperationException>(session.Restore);
        Assert.That(memory.Writes,Is.EqualTo(writes));Assert.That(session.Active,Is.True);
    }
    [TestCase(1)] [TestCase(2)] [TestCase(3)]
    public void PartialWriteFailureRetainsOriginalSnapshotAndRestoresBeforeLeaving(int failAt)
    {
        var memory=new Memory{FailWrite=failAt};OccupyOffhand(memory);var before=memory.Frame;var session=new PracticeWeaponCacheSession(memory);
        Assert.Throws<InvalidOperationException>(()=>session.Apply(PracticeWeaponProfile.Find(19)));Assert.That(session.Active,Is.True);Assert.That(session.Failure,Is.Not.Null);
        var count=memory.Writes;Assert.Throws<InvalidOperationException>(()=>session.Apply(PracticeWeaponProfile.Find(19)));Assert.That(memory.Writes,Is.EqualTo(count));
        memory.FailWrite=0;session.Restore();Assert.That(memory.Frame.Main.Same(before.Main),Is.True);Assert.That(memory.Frame.Off.Same(before.Off),Is.True);
        Assert.That(memory.Frame.ValidMask,Is.EqualTo(before.ValidMask));Assert.That(session.Active,Is.False);
    }
    [Test]public void ReadbackMismatchStopsWithoutRetryAndCanRestoreTheKnownPartialWrite()
    {
        var memory=new Memory{ReadbackMismatch=true};var before=memory.Frame;var session=new PracticeWeaponCacheSession(memory);
        Assert.Throws<InvalidOperationException>(()=>session.Apply(PracticeWeaponProfile.Find(23)));Assert.That(session.Validate(),Is.Not.Null);
        memory.ReadbackMismatch=false;session.Restore();Assert.That(memory.Frame.Main.Same(before.Main),Is.True);
    }
    [Test]public void UnknownExternalCacheMutationIsNotOverwrittenDuringLeave()
    {
        var memory=new Memory();var session=new PracticeWeaponCacheSession(memory);session.Apply(PracticeWeaponProfile.Find(23));
        memory.Frame=memory.Frame with{Main=Data(200,7)};var writes=memory.Writes;
        Assert.That(session.Validate(),Is.Not.Null);Assert.Throws<InvalidOperationException>(session.Restore);Assert.That(memory.Writes,Is.EqualTo(writes));
    }
    [Test]public void AllTargetsPreflightBeforeAnyWriteAndRepeatedLeaveIsIdempotent()
    {
        var memory=new Memory();var session=new PracticeWeaponCacheSession(memory);int reads=0;
        memory.OnRead=()=>{if(++reads==2)memory.Frame=memory.Frame with{ValidMask=0};};
        Assert.Throws<InvalidOperationException>(()=>session.Apply(PracticeWeaponProfile.Find(19)));Assert.That(memory.Writes,Is.Zero);
        memory.OnRead=null;session.Apply(PracticeWeaponProfile.Find(19));session.Restore();var writes=memory.Writes;session.Restore();Assert.That(memory.Writes,Is.EqualTo(writes));
    }
    [Test]public void IdentityChangeBetweenNativeWritesNeverWritesTheReplacementManager()
    {
        var memory=new Memory();var original=memory.Frame;memory.AfterWrite=()=>memory.Frame=memory.Frame with{Manager=0x9000};
        var session=new PracticeWeaponCacheSession(memory);Assert.Throws<InvalidOperationException>(()=>session.Apply(PracticeWeaponProfile.Find(19)));
        Assert.That(memory.Writes,Is.EqualTo(1));Assert.That(memory.Frame.Off.Same(original.Off),Is.True);Assert.That(session.Active,Is.True);
        Assert.Throws<InvalidOperationException>(session.Restore);Assert.That(memory.Writes,Is.EqualTo(1));
    }
    [TestCase(false)] [TestCase(true)]
    public void OffhandOccupancyMismatchLeavesNativeRefreshFreeWithoutLosingPrimaryProjection(bool realShield)
    {
        var memory=new Memory();if(realShield)OccupyOffhand(memory);var original=memory.Frame;
        var session=new PracticeWeaponCacheSession(memory);session.Apply(PracticeWeaponProfile.Find(realShield?23u:19u));
        Assert.That(memory.Frame.Off.Same(original.Off),Is.True);
        memory.Frame=memory.Frame with{Off=Data(130,0),ValidMask=realShield?memory.Frame.ValidMask|2:memory.Frame.ValidMask&~2u};
        Assert.That(session.Validate(),Is.Null);session.Restore();
        Assert.That(memory.Frame.Off.Same(Data(130,0)),Is.True);Assert.That(memory.Frame.ValidMask&2u,Is.EqualTo(realShield?2:0));
        Assert.That(memory.Frame.Main.Same(original.Main),Is.True);
    }
    [Test]public void ReleasedOffhandAllowsSubsequentNativeRefreshAndLeaveDoesNotOverwriteIt()
    {
        var memory=new Memory();OccupyOffhand(memory);var original=memory.Frame;var session=new PracticeWeaponCacheSession(memory);
        session.Apply(PracticeWeaponProfile.Find(19));session.Apply(PracticeWeaponProfile.Find(38));
        Assert.That(memory.Frame.Off.Same(original.Off),Is.True);
        memory.Frame=memory.Frame with{Off=Data(132,0),ValidMask=memory.Frame.ValidMask|2};
        Assert.That(session.Validate(),Is.Null);session.Restore();Assert.That(memory.Frame.Off.Same(Data(132,0)),Is.True);
    }
}
