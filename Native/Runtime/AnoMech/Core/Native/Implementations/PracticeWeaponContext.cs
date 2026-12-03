#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using AnoMech.Cn;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Component.Exd;

namespace AnoMech.Core.Native.Implementations;

[StructLayout(LayoutKind.Explicit,Size=Size)]
internal unsafe struct NativeEquippedItemData
{
    public const int Size=0xA0;
    [FieldOffset(0)]public fixed byte Bytes[Size];
    [FieldOffset(0x57)]public byte WeaponRange;
    internal static NativeEquippedItemData From(ReadOnlySpan<byte> bytes)
    {if(bytes.Length!=Size)throw new InvalidDataException("Invalid native equipped Item row size.");return MemoryMarshal.Read<NativeEquippedItemData>(bytes);}
    internal readonly byte[] Copy(){var value=this;return new ReadOnlySpan<byte>(&value,Size).ToArray();}
    internal readonly bool Same(NativeEquippedItemData other)=>Copy().AsSpan().SequenceEqual(other.Copy());
}
internal sealed record PracticeWeaponProfile(uint Job,uint MainHand,uint OffHand)
{
    internal static IReadOnlyList<PracticeWeaponProfile> All{get;}=AllJobPartyPresets.All.Select(p=>new PracticeWeaponProfile(p.Member.ClassJob,p.Member.MainHand,p.Member.OffHand)).ToArray();
    internal static PracticeWeaponProfile Find(uint job)=>All.SingleOrDefault(p=>p.Job==job)
        ??throw new InvalidOperationException("No standard practice weapon profile exists.");
}
internal sealed record PracticeWeaponFrame(nint Manager,nint Player,uint Entity,nint Inventories,ushort InventoryType,
    nint MainAddress,nint OffAddress,byte[] MainInventory,byte[] OffInventory,uint ValidMask,NativeEquippedItemData Main,NativeEquippedItemData Off)
{
    internal PracticeWeaponFrame Freeze()=>this with{MainInventory=MainInventory.ToArray(),OffInventory=OffInventory.ToArray()};
}
internal interface IPracticeWeaponMemory
{
    PracticeWeaponFrame Read();
    NativeEquippedItemData Item(uint itemId,uint job,int slot);
    void WriteSlot(PracticeWeaponFrame owner,int slot,NativeEquippedItemData data);
    void WriteMask(PracticeWeaponFrame owner,uint ownedMask,uint bits);
}
internal sealed class PracticeWeaponCacheSession(IPracticeWeaponMemory memory)
{
    private readonly HashSet<Guid> consumedPreparations=[];
    private uint ownedMask;
    private string[] unsupported=[];
    private PracticeWeaponFrame? original,projected;
    private bool uncertainWrite;
    internal bool Active{get;private set;}
    internal string? Failure{get;private set;}
    internal uint SelectedJob{get;private set;}
    internal object Snapshot=>new{Active,SelectedJob,Failure,MainHand=SelectedJob==0?0:PracticeWeaponProfile.Find(SelectedJob).MainHand,
        OffHand=SelectedJob==0?0:PracticeWeaponProfile.Find(SelectedJob).OffHand,
        NativeMainRange=projected?.Main.WeaponRange,OwnedMask=ownedMask,OffHandProjected=(ownedMask&2)!=0,Unsupported=unsupported,
        OriginalValidBits=original?.ValidMask&ownedMask,ProjectedValidBits=projected?.ValidMask&ownedMask,
        InventoryItemsExplicitlyWritten=false,WeaponAppearanceExplicitlyWritten=false,Scope="Pinned complete main-hand Item data cache; offhand occupancy, native range and account unlocks remain separate contracts."};
    internal void Apply(PracticeWeaponProfile profile,PreparedPracticeWeapon? prepared=null)
    {
        if(Failure!=null)throw new InvalidOperationException(Failure);
        var before=memory.Read();
        if(original!=null){RequireIdentity(before);RequireProjection(before);}
        if(prepared!=null&&(prepared.Token==Guid.Empty||consumedPreparations.Contains(prepared.Token)||prepared.Profile!=profile||!SameIdentity(prepared.Owner,before)))
            throw new InvalidOperationException("Prepared native Item rows belong to another profile or owner.");
        var main=prepared?.Main??memory.Item(profile.MainHand,profile.Job,0);
        var actualOffhand=BitConverter.ToUInt32(before.OffInventory,0x10)!=0;
        var projectOffhand=actualOffhand&&profile.OffHand!=0;
        var nextMask=projectOffhand?3u:1u;
        var writeMask=ownedMask|nextMask;
        if(prepared!=null&&projectOffhand!=prepared.Off.HasValue)throw new InvalidOperationException("Prepared offhand ownership changed before commit.");
        var off=projectOffhand?prepared?.Off??memory.Item(profile.OffHand,profile.Job,1):(ownedMask&2)!=0?original!.Off:before.Off;
        if(main.WeaponRange is 0 or >100)throw new InvalidOperationException("The actual main-hand Item row has no valid native range.");
        var mask=(before.ValidMask&~writeMask)|((original?.ValidMask??before.ValidMask)&(ownedMask&~nextMask))|nextMask;
        var wanted=before with{Main=main,Off=off,ValidMask=mask};
        var preflight=memory.Read();
        if(!SameIdentity(before,preflight)||!before.Main.Same(preflight.Main)||
            (writeMask&2)!=0&&!before.Off.Same(preflight.Off)||(before.ValidMask&writeMask)!=(preflight.ValidMask&writeMask))
            throw new InvalidOperationException("Native equipped Item context changed before its first write.");
        original??=(prepared?.Owner??before).Freeze();
        if(prepared!=null)consumedPreparations.Add(prepared.Token);
        Active=true;uncertainWrite=true;ownedMask=writeMask;
        try
        {
            memory.WriteSlot(original,0,main);
            if((writeMask&2)!=0)memory.WriteSlot(original,1,off);
            memory.WriteMask(original,writeMask,mask);
            var after=memory.Read();RequireIdentity(after);
            if(!after.Main.Same(wanted.Main)||(writeMask&2)!=0&&!after.Off.Same(wanted.Off)||(after.ValidMask&writeMask)!=(wanted.ValidMask&writeMask))
                throw new InvalidOperationException("The complete native weapon cache did not read back.");
            projected=wanted.Freeze();SelectedJob=profile.Job;uncertainWrite=false;ownedMask=nextMask;
            unsupported=actualOffhand!=(profile.OffHand!=0)?["Virtual offhand occupancy differs from real inventory. Its native cache remains real; complete shield context is unsupported."]:[];
        }
        catch(Exception error){Failure="Practice weapon cache stopped without replay: "+error.Message;throw;}
    }
    internal string? Validate()
    {
        if(!Active)return null;
        if(Failure!=null)return Failure;
        try{var current=memory.Read();RequireIdentity(current);RequireProjection(current);return null;}
        catch(Exception error){return Failure="Practice weapon ownership changed: "+error.Message;}
    }
    internal void Restore()
    {
        if(!Active||original==null)return;
        var before=memory.Read();RequireIdentity(before);
        if(!uncertainWrite&&projected!=null&&
            (!before.Main.Same(projected.Main)&&!before.Main.Same(original.Main)||(ownedMask&2)!=0&&!before.Off.Same(projected.Off)&&!before.Off.Same(original.Off)))
            throw new InvalidOperationException("Unknown native weapon data replaced the owned cache; restoration remains contained.");
        uncertainWrite=true;
        memory.WriteSlot(original,0,original.Main);if((ownedMask&2)!=0)memory.WriteSlot(original,1,original.Off);
        var mask=memory.Read().ValidMask;
        memory.WriteMask(original,ownedMask,(mask&~ownedMask)|(original.ValidMask&ownedMask));
        var restored=memory.Read();RequireIdentity(restored);
        if(!restored.Main.Same(original.Main)||(ownedMask&2)!=0&&!restored.Off.Same(original.Off)||(restored.ValidMask&ownedMask)!=(original.ValidMask&ownedMask))
            throw new InvalidOperationException("Original native weapon cache did not read back.");
        Active=false;Failure=null;SelectedJob=0;uncertainWrite=false;projected=null;original=null;ownedMask=0;unsupported=[];
    }
    private void RequireIdentity(PracticeWeaponFrame current)
    {if(original==null||!SameIdentity(original,current))throw new InvalidOperationException("Captured player, manager or real equipped inventory changed.");}
    private void RequireProjection(PracticeWeaponFrame current)
    {if(projected==null||!current.Main.Same(projected.Main)||(ownedMask&2)!=0&&!current.Off.Same(projected.Off)||(current.ValidMask&ownedMask)!=(projected.ValidMask&ownedMask))
        throw new InvalidOperationException("Owned weapon cache or valid bits changed.");}
    internal static bool SameIdentity(PracticeWeaponFrame a,PracticeWeaponFrame b)=>a.Manager==b.Manager&&a.Player==b.Player&&a.Entity==b.Entity&&
        a.Inventories==b.Inventories&&a.InventoryType==b.InventoryType&&a.MainAddress==b.MainAddress&&a.OffAddress==b.OffAddress&&
        a.MainInventory.AsSpan().SequenceEqual(b.MainInventory)&&a.OffInventory.AsSpan().SequenceEqual(b.OffInventory);
}

internal sealed unsafe class PracticeWeaponNativeMemory:IPracticeWeaponMemory
{
    internal const int CacheOffset=0x2490,ValidMaskOffset=0x2D50;
    private static readonly Lazy<bool> approvedImage=new(VerifyImage);
    public PracticeWeaponFrame Read()
    {
        if(!approvedImage.Value||!Plugin.Framework.IsInFrameworkUpdateThread||ZoneControl.Current?.IsContained!=true)
            throw new InvalidOperationException("Pinned contained Framework ownership is required for native weapon context.");
        var manager=InventoryManager.Instance();var player=Plugin.ObjectTable.LocalPlayer;
        if(manager==null||player==null||player.EntityId is 0 or 0xE0000000||manager->EquippedItemsInventoryType!=InventoryType.EquippedItems)
            throw new InvalidOperationException("The current real equipped inventory owner is unavailable.");
        var container=manager->GetInventoryContainer(InventoryType.EquippedItems);
        if(container==null||!container->IsLoaded||container->Type!=InventoryType.EquippedItems||container->Items==null||container->Size<2)
            throw new InvalidOperationException("Real equipped weapon slots are unavailable.");
        var main=container->GetInventorySlot(0);var off=container->GetInventorySlot(1);
        if(main==null||off==null||main->ItemId==0||main->IsSymbolic||off->IsSymbolic||main->Slot!=0||off->Slot!=1||main->Container!=InventoryType.EquippedItems||off->Container!=InventoryType.EquippedItems)
            throw new InvalidOperationException("Symbolic or mismatched equipped weapon slots are unsupported.");
        Check("ManagerCache",(nint)manager+CacheOffset,2*NativeEquippedItemData.Size,true);Check("ValidMask",(nint)manager+ValidMaskOffset,4,true);
        Check("MainInventory",(nint)main,sizeof(InventoryItem),false);Check("OffInventory",(nint)off,sizeof(InventoryItem),false);
        return new((nint)manager,player.Address,player.EntityId,(nint)manager->Inventories,(ushort)manager->EquippedItemsInventoryType,(nint)main,(nint)off,
            new ReadOnlySpan<byte>(main,sizeof(InventoryItem)).ToArray(),new ReadOnlySpan<byte>(off,sizeof(InventoryItem)).ToArray(),
            *(uint*)((byte*)manager+ValidMaskOffset),*(NativeEquippedItemData*)((byte*)manager+CacheOffset),*(NativeEquippedItemData*)((byte*)manager+CacheOffset+NativeEquippedItemData.Size));
    }
    public NativeEquippedItemData Item(uint itemId,uint job,int slot)
    {
        Read();
        if(itemId==0||slot is <0 or >1||ExdModule.Addresses.GetItemRowById.Value==0||
            !Plugin.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Item>().TryGetRow(itemId,out var row)||row.LevelEquip>90||
            CombatJobCatalog.Find(job) is not{} identity||row.ClassJobCategory.Value.GetType().GetProperty(identity.Key)?.GetValue(row.ClassJobCategory.Value) is not true||
            (slot==0?row.EquipSlotCategory.Value.MainHand:row.EquipSlotCategory.Value.OffHand)<=0)
            throw new InvalidOperationException("A real equipped-slot-compatible standard job Item row is required.");
        var pointer=ExdModule.GetItemRowById(itemId);
        if(pointer==null)throw new PracticeWeaponRowUnavailableException(itemId,$"ExdRow(ItemId={itemId},Job={job},Slot={slot},Lookup=0x{ExdModule.Addresses.GetItemRowById.Value:X}) is unavailable; waiting without any practice writes.");
        Check($"ExdRow(ItemId={itemId},Job={job},Slot={slot},Lookup=0x{ExdModule.Addresses.GetItemRowById.Value:X})",(nint)pointer,NativeEquippedItemData.Size,false);
        var data=*(NativeEquippedItemData*)pointer;
        if(data.WeaponRange!=row.Unknown3)throw new InvalidOperationException("Native Item data and installed sheet range do not agree.");
        return data;
    }
    public void WriteSlot(PracticeWeaponFrame owner,int slot,NativeEquippedItemData data)
    {
        var frame=Read();if(slot is <0 or >1||!PracticeWeaponCacheSession.SameIdentity(owner,frame))throw new InvalidOperationException("Unowned native weapon slot or changed write identity.");
        *(NativeEquippedItemData*)((byte*)frame.Manager+CacheOffset+slot*NativeEquippedItemData.Size)=data;
    }
    public void WriteMask(PracticeWeaponFrame owner,uint ownedMask,uint bits)
    {var frame=Read();if(ownedMask is 0 or >3||!PracticeWeaponCacheSession.SameIdentity(owner,frame))throw new InvalidOperationException("Native Item write identity changed.");*(uint*)((byte*)frame.Manager+ValidMaskOffset)=(frame.ValidMask&~ownedMask)|(bits&ownedMask);}
    private static bool VerifyImage()
    {
        CnBuildBinding.VerifyCurrentProcess();
        if(Marshal.OffsetOf<InventoryManager>(nameof(InventoryManager.EquippedItemsInventoryType)).ToInt32()!=0x1E10||Marshal.SizeOf<InventoryItem>()!=0x48||
            Marshal.SizeOf<NativeEquippedItemData>()!=0xA0||Marshal.SizeOf<InventoryManager>()<ValidMaskOffset+4)
            throw new InvalidOperationException("Unreviewed executable, FFCS or equipped Item cache layout.");
        return true;
    }
    [StructLayout(LayoutKind.Sequential)]internal struct MemoryRegion{public nint Base,AllocationBase;public uint AllocationProtect;public ushort Partition;public nuint Size;public uint State,Protect,Type;}
    [DllImport("kernel32.dll",SetLastError=true,ExactSpelling=true)]private static extern nuint VirtualQuery(nint address,out MemoryRegion region,nuint length);
    internal static bool RegionApproved(nint address,int size,bool write,nuint querySize,MemoryRegion region)=>
        address!=0&&size>0&&querySize==(nuint)Marshal.SizeOf<MemoryRegion>()&&region.State==0x1000&&
        (region.Protect&0x101)==0&&(nuint)address>=(nuint)region.Base&&(nuint)size<=region.Size&&
        (nuint)address-(nuint)region.Base<=region.Size-(nuint)size&&
        (write?(region.Protect&0xCC)!=0:(region.Protect&0xEE)!=0);
    internal static void Check(string stage,nint address,int size,bool write)
    {
        var region=new MemoryRegion();var structureSize=(nuint)Marshal.SizeOf<MemoryRegion>();
        var querySize=address==0?0:VirtualQuery(address,out region,structureSize);
        var lastError=address==0?0:Marshal.GetLastPInvokeError();
        if(!RegionApproved(address,size,write,querySize,region))
            throw new InvalidOperationException($"Native Item data is outside an approved readable/writable memory region. Stage={stage}; Address=0x{address:X}; Size={size}; Write={write}; "+
                $"QuerySize={querySize}; StructureSize={structureSize}; Base=0x{region.Base:X}; RegionSize=0x{region.Size:X}; AllocationBase=0x{region.AllocationBase:X}; "+
                $"State=0x{region.State:X}; Protect=0x{region.Protect:X}; AllocationProtect=0x{region.AllocationProtect:X}; Type=0x{region.Type:X}; Partition={region.Partition}; Win32LastError={lastError}.");
    }
}
