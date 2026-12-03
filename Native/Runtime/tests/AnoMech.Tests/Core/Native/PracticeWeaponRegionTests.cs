using System.Runtime.InteropServices;
using AnoMech.Core.Native.Implementations;

namespace AnoMech.Tests;

public sealed class PracticeWeaponRegionTests
{
    [Test]public void MemoryBasicInformationUsesTheWindows64Layout()
    {
        Assert.That(Marshal.SizeOf<PracticeWeaponNativeMemory.MemoryRegion>(),Is.EqualTo(48));
        foreach(var field in new[]{("Base",0),("AllocationBase",8),("AllocationProtect",16),("Partition",20),("Size",24),("State",32),("Protect",36),("Type",40)})
            Assert.That(Marshal.OffsetOf<PracticeWeaponNativeMemory.MemoryRegion>(field.Item1).ToInt32(),Is.EqualTo(field.Item2),field.Item1);
    }
    [Test]public void RealVirtualQueryAcceptsOnlyTheCurrentTestsOwnAllocatedMemory()
    {
        var memory=Marshal.AllocHGlobal(0xA0);
        try
        {
            Assert.DoesNotThrow(()=>PracticeWeaponNativeMemory.Check("AllocatedTest",memory,0xA0,false));
            Assert.DoesNotThrow(()=>PracticeWeaponNativeMemory.Check("AllocatedTest",memory,0xA0,true));
        }
        finally{Marshal.FreeHGlobal(memory);}
    }
    [Test]public void RejectionReportsStageQueryLayoutAndWin32ContextWithoutDereferencing()
    {
        var error=Assert.Throws<InvalidOperationException>(()=>PracticeWeaponNativeMemory.Check("ExdRow",0,160,false))!;
        foreach(var field in new[]{"Stage=ExdRow","Address=0x0","Size=160","Write=False","QuerySize=0","StructureSize=48","Base=0x0",
            "RegionSize=0x0","State=0x0","Protect=0x0","Win32LastError=0"})Assert.That(error.Message,Does.Contain(field));
    }
    [TestCase(0x04u,true,true)] [TestCase(0x02u,false,true)] [TestCase(0x02u,true,false)]
    [TestCase(0x104u,false,false)] [TestCase(0x01u,false,false)] [TestCase(0x10u,false,false)]
    [TestCase(0x20u,false,true)] [TestCase(0x40u,true,true)]
    public void ProtectionChecksRemainStrict(uint protection,bool write,bool expected)
    {
        var region=new PracticeWeaponNativeMemory.MemoryRegion{Base=0x10000,Size=0x1000,State=0x1000,Protect=protection};
        Assert.That(PracticeWeaponNativeMemory.RegionApproved(0x10010,160,write,48,region),Is.EqualTo(expected));
    }
    [TestCase(0xFFFF,1,48)] [TestCase(0x11000,1,48)] [TestCase(0x10FFF,2,48)]
    [TestCase(0x10000,0,48)] [TestCase(0x10000,-1,48)] [TestCase(0x10000,160,0)] [TestCase(0x10000,160,40)]
    public void UnmappedBoundsAndPartialQueryResultsAreRejected(long address,int size,int resultSize)
    {
        var region=new PracticeWeaponNativeMemory.MemoryRegion{Base=0x10000,Size=0x1000,State=0x1000,Protect=0x04};
        Assert.That(PracticeWeaponNativeMemory.RegionApproved((nint)address,size,true,(nuint)resultSize,region),Is.False);
    }
}
