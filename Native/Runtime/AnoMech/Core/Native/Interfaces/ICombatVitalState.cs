#nullable enable
using System;using System.Collections.Generic;
namespace AnoMech.Core.Native.Interfaces;
public sealed record CombatVitalLeaseIdentity(Guid WorldId,long Generation,Guid ActorInstance,Guid LeaseId,uint EntityId,ulong GameObjectId);
internal sealed record CombatVitalCap(ushort StatusId, byte RetainedPercent, uint SourceEntityId, ulong SourceGameObjectId, uint Sequence)
{
    internal uint Limit(uint maximum) => Math.Max(1u, (uint)((ulong)maximum * RetainedPercent / 100));
}
public sealed record CombatVitalWrite(Guid MutationId,CombatVitalLeaseIdentity Identity,uint BaselineMaximum,uint ExpectedMaximum,uint ExpectedHealth,uint Maximum,uint Health,
    uint SourceEntityId,ulong SourceGameObjectId,byte SourceJob,int SourceLevel,uint ConfirmedGlobalSequence,bool Release=false,bool Retirement=false)
{
    public ushort StatusId { get; init; }
    internal CombatVitalCap? Cap { get; init; }
    internal uint UncappedMaximum { get; init; }
}
public interface ICombatVitalState
{
    bool TryWriteVitalState(CombatVitalWrite write,IReadOnlyList<StatusSlot> statuses,uint mana,byte shield,out string reason);
}
public sealed class CombatNativeVitalLease
{
    public CombatVitalLeaseIdentity? Identity{get;private set;}
    public uint BaselineMaximum{get;private set;}
    public uint ExpectedMaximum{get;private set;}
    public bool Active=>Identity!=null;
    public string? Failure{get;private set;}
    private CombatVitalWrite? pending;
    private CombatVitalCap? activeCap;
    private uint uncappedMaximum;
    private readonly HashSet<Guid> issued=[];
    public bool Prepare(CombatVitalWrite write,uint entity,ulong gameObject,uint currentHealth,uint currentMaximum,out string reason)
    {
        reason="Vital lease identity, confirmed input or compare-and-swap bounds are invalid.";
        var key=write.Identity;
        if(Failure!=null||pending!=null||write.MutationId==Guid.Empty||issued.Contains(write.MutationId)||key.WorldId==Guid.Empty||key.ActorInstance==Guid.Empty||key.LeaseId==Guid.Empty||key.Generation<0||
            key.EntityId!=entity||key.GameObjectId!=gameObject||entity is 0 or 0xE0000000||write.BaselineMaximum==0||write.ExpectedMaximum!=currentMaximum||write.ExpectedHealth!=currentHealth||currentHealth>currentMaximum||
            write.Health>write.Maximum||write.SourceEntityId is 0 or 0xE0000000||write.ConfirmedGlobalSequence==0||write.SourceGameObjectId==0||write.SourceLevel is<1 or>100||
            write.Release&&write.Maximum!=write.BaselineMaximum||write.Retirement&&write.Health>currentHealth)return false;
        if(Active?(Identity!=key||BaselineMaximum!=write.BaselineMaximum||ExpectedMaximum!=currentMaximum):write.ExpectedMaximum!=write.BaselineMaximum||write.Release||write.Retirement)return false;
        var before = activeCap == null ? currentMaximum : uncappedMaximum;
        var after = write.Cap == null ? write.Maximum : write.UncappedMaximum;
        if (after < write.BaselineMaximum || write.Retirement && after > before) return false;
        if (write.Cap is { } cap)
        {
            if (write.Release || cap.StatusId == 0 || cap.RetainedPercent is 0 or >= 100 ||
                write.Maximum != cap.Limit(after)) return false;
            if (activeCap != null ? activeCap != cap :
                write.Retirement || after != before || write.Health != Math.Min(currentHealth, write.Maximum) ||
                !MatchesCap(write, cap)) return false;
        }
        else if (activeCap != null && (!write.Retirement || !MatchesCap(write, activeCap) ||
            after != (write.Release ? write.BaselineMaximum : before) || write.Health != Math.Min(currentHealth, after))) return false;
        if(issued.Count>=4096){reason="Vital native mutation lifetime capacity reached.";return false;}
        pending=write;issued.Add(write.MutationId);Identity??=key;BaselineMaximum=write.BaselineMaximum;ExpectedMaximum=write.ExpectedMaximum;reason="Exact native vital transition reserved.";return true;
    }
    private static bool MatchesCap(CombatVitalWrite write, CombatVitalCap cap) =>
        write.StatusId == cap.StatusId && write.SourceEntityId == cap.SourceEntityId &&
        write.SourceGameObjectId == cap.SourceGameObjectId && write.ConfirmedGlobalSequence == cap.Sequence;
    public bool Commit(CombatVitalWrite write,uint entity,ulong gameObject,uint health,uint maximum,out string reason)
    {
        if(!ReferenceEquals(pending,write)||entity!=write.Identity.EntityId||gameObject!=write.Identity.GameObjectId||health!=write.Health||maximum!=write.Maximum)
        {MarkUncertain("Vital packet identity or HP/maximum readback failed.");reason=Failure!;return false;}
        activeCap=write.Cap;uncappedMaximum=activeCap==null?0:write.UncappedMaximum;
        pending=null;ExpectedMaximum=maximum;if(write.Release){Identity=null;BaselineMaximum=0;ExpectedMaximum=0;}reason="Vital typed packet readback confirmed.";return true;
    }
    public void MarkUncertain(string reason)=>Failure??=reason;
    public string? Validate(uint entity,ulong gameObject,uint maximum)
        =>Failure??(pending!=null?"Vital native transition is unresolved.":Active&&(Identity!.EntityId!=entity||Identity.GameObjectId!=gameObject||ExpectedMaximum!=maximum)?"Native maximum HP differs from its exact registered vital lease.":null);
}
