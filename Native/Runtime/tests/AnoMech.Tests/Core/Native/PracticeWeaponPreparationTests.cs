using AnoMech.Core.Native.Implementations;

namespace AnoMech.Tests;

public sealed class PracticeWeaponPreparationTests
{
    private sealed class Memory:IPracticeWeaponMemory
    {
        internal PracticeWeaponFrame Frame=new(1,2,3,4,1000,5,6,new byte[0x48],new byte[0x48],0x1001,Data(31),Data(79));
        internal int MainAttempts,OffAttempts,Writes;
        internal int MainPending,OffPending;
        internal bool NeverReady,ThrowInvalidRow;
        internal Memory(){BitConverter.GetBytes(37867u).CopyTo(Frame.MainInventory,0x10);}
        public PracticeWeaponFrame Read()=>Frame;
        public NativeEquippedItemData Item(uint item,uint job,int slot)
        {
            if(slot==0)MainAttempts++;else OffAttempts++;
            if(ThrowInvalidRow)throw new InvalidOperationException("Invalid nonnull native row memory");
            if(NeverReady||(slot==0?MainAttempts<=MainPending:OffAttempts<=OffPending))throw new PracticeWeaponRowUnavailableException(item,"Native Item row unavailable");
            return Data((byte)(item%251));
        }
        public void WriteSlot(PracticeWeaponFrame owner,int slot,NativeEquippedItemData data)
        {if(!PracticeWeaponCacheSession.SameIdentity(owner,Frame))throw new InvalidOperationException("Owner changed");Writes++;Frame=slot==0?Frame with{Main=data}:Frame with{Off=data};}
        public void WriteMask(PracticeWeaponFrame owner,uint mask,uint bits)
        {if(!PracticeWeaponCacheSession.SameIdentity(owner,Frame))throw new InvalidOperationException("Owner changed");Writes++;Frame=Frame with{ValidMask=(Frame.ValidMask&~mask)|(bits&mask)};}
    }
    private static NativeEquippedItemData Data(byte seed)
    {var bytes=Enumerable.Range(0,160).Select(i=>(byte)(i+seed)).ToArray();bytes[0x57]=25;return NativeEquippedItemData.From(bytes);}
    [Test]public void PendingThenReadyNeverWritesUntilImmutableRowsAreCommittedOnce()
    {
        var memory=new Memory{MainPending=1};var profile=PracticeWeaponProfile.Find(23);var preparation=new PracticeWeaponPreparation(memory,profile,10);
        Assert.That(preparation.Poll(10).State,Is.EqualTo("pending"));Assert.That(memory.Writes,Is.Zero);Assert.That(memory.MainAttempts,Is.EqualTo(1));
        Assert.That(preparation.Poll(10.1).State,Is.EqualTo("ready"));Assert.That(memory.Writes,Is.Zero);var prepared=preparation.Take(10.2);
        Assert.That(memory.MainAttempts,Is.EqualTo(2));var context=new PracticeWeaponCacheSession(memory);context.Apply(profile,prepared);
        Assert.That(memory.MainAttempts,Is.EqualTo(2));var writes=memory.Writes;
        Assert.Throws<InvalidOperationException>(()=>preparation.Take(10.3));Assert.Throws<InvalidOperationException>(()=>context.Apply(profile,prepared));
        Assert.That(memory.Writes,Is.EqualTo(writes));context.Restore();
    }
    [Test]public void EachRequiredRowBecomesReadyIndependentlyWithoutRepeatedMainLookup()
    {
        var memory=new Memory{OffPending=2};BitConverter.GetBytes(35264u).CopyTo(memory.Frame.OffInventory,0x10);
        var prepare=new PracticeWeaponPreparation(memory,PracticeWeaponProfile.Find(19),0);
        Assert.That(prepare.Poll(0).State,Is.EqualTo("pending"));Assert.That(prepare.Status.ReadyRows,Is.EqualTo(1));Assert.That(prepare.Status.RequiredRows,Is.EqualTo(2));
        prepare.Poll(.1);Assert.That(prepare.Poll(.2).State,Is.EqualTo("ready"));Assert.That(memory.MainAttempts,Is.EqualTo(1));Assert.That(memory.OffAttempts,Is.EqualTo(3));
        Assert.That(memory.Writes,Is.Zero);
    }
    [Test]public void MissingNativeRowTimesOutWithZeroMutationsAndNoAutomaticRestart()
    {
        var memory=new Memory{NeverReady=true};var preparation=new PracticeWeaponPreparation(memory,PracticeWeaponProfile.Find(38),0);
        Assert.That(preparation.Poll(1).State,Is.EqualTo("pending"));Assert.That(preparation.Poll(5).State,Is.EqualTo("failed"));
        var attempts=memory.MainAttempts;Assert.That(preparation.Poll(6).State,Is.EqualTo("failed"));Assert.That(memory.MainAttempts,Is.EqualTo(attempts));
        Assert.That(memory.Writes,Is.Zero);Assert.Throws<InvalidOperationException>(()=>preparation.Take(6));
    }
    [TestCase(false)] [TestCase(true)]public void CancellationBeforeWriteRetiresPendingAndReadyPreparations(bool ready)
    {
        var memory=new Memory{NeverReady=!ready};var preparation=new PracticeWeaponPreparation(memory,PracticeWeaponProfile.Find(23),0);
        preparation.Poll(0);preparation.Cancel();Assert.That(preparation.Poll(.1).State,Is.EqualTo("cancelled"));
        Assert.Throws<InvalidOperationException>(()=>preparation.Take(.1));Assert.That(memory.Writes,Is.Zero);
    }
    [TestCase(false)] [TestCase(true)]public void OwnerChangesWhilePendingOrAfterReadyBlockCommitWithoutWrites(bool ready)
    {
        var memory=new Memory{NeverReady=!ready};var preparation=new PracticeWeaponPreparation(memory,PracticeWeaponProfile.Find(23),0);
        preparation.Poll(0);memory.Frame=memory.Frame with{Manager=100};Assert.That(preparation.Poll(.1).State,Is.EqualTo("failed"));
        Assert.Throws<InvalidOperationException>(()=>preparation.Take(.2));Assert.That(memory.Writes,Is.Zero);
    }
    [Test]public void ReadyPreparationExpiresBeforeADeferredCommit()
    {
        var memory=new Memory();var preparation=new PracticeWeaponPreparation(memory,PracticeWeaponProfile.Find(23),0);
        Assert.That(preparation.Poll(0).State,Is.EqualTo("ready"));Assert.Throws<InvalidOperationException>(()=>preparation.Take(5));
        Assert.That(preparation.Status.State,Is.EqualTo("failed"));Assert.That(memory.Writes,Is.Zero);
    }
    [Test]public void NonnullInvalidRowFailsInsteadOfBeingTreatedAsTransientReadiness()
    {
        var memory=new Memory{ThrowInvalidRow=true};var prepare=new PracticeWeaponPreparation(memory,PracticeWeaponProfile.Find(23),0);
        Assert.That(prepare.Poll(0).State,Is.EqualTo("failed"));Assert.That(prepare.Status.Reason,Does.Contain("Invalid nonnull"));Assert.That(memory.Writes,Is.Zero);
    }
    [Test]public void PreparedJobAndOwnerMustMatchCacheCommit()
    {
        var memory=new Memory();var preparation=new PracticeWeaponPreparation(memory,PracticeWeaponProfile.Find(23),0);preparation.Poll(0);var prepared=preparation.Take(.1);
        var context=new PracticeWeaponCacheSession(memory);Assert.Throws<InvalidOperationException>(()=>context.Apply(PracticeWeaponProfile.Find(38),prepared));
        Assert.That(memory.Writes,Is.Zero);memory.Frame.MainInventory[0x10]^=1;
        Assert.Throws<InvalidOperationException>(()=>context.Apply(prepared.Profile,prepared));Assert.That(memory.Writes,Is.Zero);
    }
    [Test]public void OriginalCacheAtPreparationIsPreservedEvenWhenReadOnlyNativeCacheRefreshesBeforeCommit()
    {
        var memory=new Memory();var original=memory.Frame;var prepare=new PracticeWeaponPreparation(memory,PracticeWeaponProfile.Find(23),0);prepare.Poll(0);var data=prepare.Take(.1);
        memory.Frame=memory.Frame with{Main=Data(150),ValidMask=0x2000};var context=new PracticeWeaponCacheSession(memory);
        context.Apply(data.Profile,data);context.Restore();Assert.That(memory.Frame.Main.Same(original.Main),Is.True);
        Assert.That(memory.Frame.ValidMask&1u,Is.EqualTo(original.ValidMask&1u));Assert.That(memory.Frame.ValidMask&~1u,Is.EqualTo(0x2000));
    }
}
