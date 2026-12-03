#nullable enable
using System;

namespace AnoMech.Core.Native.Implementations;

internal sealed class PracticeWeaponRowUnavailableException(uint itemId,string detail):InvalidOperationException(detail)
{internal uint ItemId{get;}=itemId;}
internal sealed record PracticeWeaponPreparationStatus(string State,string Reason,uint Job,int ReadyRows,int RequiredRows);
internal sealed record PreparedPracticeWeapon(Guid Token,PracticeWeaponProfile Profile,PracticeWeaponFrame Owner,NativeEquippedItemData Main,NativeEquippedItemData? Off);
internal sealed class PracticeWeaponPreparation
{
    private readonly IPracticeWeaponMemory memory;
    private readonly PracticeWeaponProfile profile;
    private readonly PracticeWeaponFrame owner;
    private readonly double deadline;
    private NativeEquippedItemData? main,off;
    private readonly bool needsOffhand;
    private string state="pending",reason="Preparing original native Item rows before any practice mutation.";
    internal PracticeWeaponPreparation(IPracticeWeaponMemory memory,PracticeWeaponProfile profile,double now,double timeoutSeconds=5)
    {
        if(!double.IsFinite(now)||!double.IsFinite(timeoutSeconds)||timeoutSeconds is <=0 or >20)throw new ArgumentOutOfRangeException(nameof(now));
        this.memory=memory;this.profile=profile;owner=memory.Read().Freeze();deadline=now+timeoutSeconds;
        needsOffhand=BitConverter.ToUInt32(owner.OffInventory,0x10)!=0&&profile.OffHand!=0;
    }
    internal PracticeWeaponPreparationStatus Status=>new(state,reason,profile.Job,(main.HasValue?1:0)+(off.HasValue?1:0),needsOffhand?2:1);
    internal PracticeWeaponPreparationStatus Poll(double now)
    {
        if(state is not("pending" or "ready"))return Status;
        try
        {
            if(!double.IsFinite(now)||now>=deadline)throw new InvalidOperationException("Native Item preparation timed out without any practice writes.");
            if(!PracticeWeaponCacheSession.SameIdentity(owner,memory.Read()))throw new InvalidOperationException("Native Item preparation owner or real inventory changed.");
            main??=memory.Item(profile.MainHand,profile.Job,0);
            if(needsOffhand)off??=memory.Item(profile.OffHand,profile.Job,1);
            state="ready";reason="All required complete native Item rows are frozen for this owner and job.";
        }
        catch(PracticeWeaponRowUnavailableException pending){reason=pending.Message;}
        catch(Exception error){state="failed";reason=error.Message;}
        return Status;
    }
    internal PreparedPracticeWeapon Take(double now)
    {
        if(state!="ready")throw new InvalidOperationException("A ready native Item preparation can be committed only once.");
        if(Poll(now).State!="ready")throw new InvalidOperationException(reason);
        state="committed";reason="Prepared native Item data was consumed once by the practice job commit.";
        return new(Guid.NewGuid(),profile,owner,main!.Value,off);
    }
    internal void Cancel(string why="Native Item preparation cancelled before commit.")
    {if(state is "committed" or "cancelled")return;state="cancelled";reason=why;main=off=null;}
}
