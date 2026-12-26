using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
namespace AnoMech.Core.Combat;

public readonly record struct CombatShieldActor(Guid WorldId, long Generation, Guid InstanceId, uint EntityId);
public readonly record struct CombatShieldKey(CombatShieldActor Target, Guid SourceInstanceId, uint StatusId);
public enum CombatShieldReplacement { RejectExisting, ReplaceSameKey }
public sealed record CombatShieldEntry(CombatShieldKey Key, uint RemainingHp, double ExpiresAt, string Evidence,
    double AppliedAt = 0, long ApplicationOrder = 0);
public sealed record CombatShieldRegistration(CombatShieldKey Key,uint AbsoluteHp,double ExpiresAt,CombatShieldReplacement Replacement,string Evidence);
public sealed record CombatShieldConsumption(CombatShieldKey Key, uint Before, uint Absorbed, uint After);
public sealed record CombatShieldContext(bool Complete, IReadOnlyList<CombatShieldKey> ObservedKeys, string Evidence);
public sealed record CombatShieldConsumeResult(string State, uint Absorbed, uint RemainingDamage, string Reason);
public sealed class CombatShieldPreview
{
    internal CombatShieldPreview(object owner, CombatShieldActor target, long revision, uint damage, double at,
        IReadOnlyList<CombatShieldConsumption> entries, string evidence)
    { Owner=owner; Target=target; Revision=revision; Damage=damage; At=at; Entries=entries.ToImmutableArray(); Evidence=evidence; }
    internal object Owner { get; }
    public CombatShieldActor Target { get; }
    public long Revision { get; }
    public uint Damage { get; }
    public double At { get; }
    public IReadOnlyList<CombatShieldConsumption> Entries { get; }
    public string Evidence { get; }
    public uint Absorbed => (uint)Entries.Sum(e=>(long)e.Absorbed);
    public uint RemainingDamage => Damage-Absorbed;
}

/// <summary>Absolute-HP bookkeeping only. Game stacking, absorption order and native confirmation remain external evidence requirements.</summary>
public sealed class CombatShieldLedger
{
    private object owner=new();
    private readonly Dictionary<CombatShieldKey,CombatShieldEntry> entries=new();
    private readonly Dictionary<CombatShieldActor,long> revisions=new();
    private readonly HashSet<CombatShieldActor> uncertain=new();
    private readonly Dictionary<(Guid Execution,CombatShieldActor Target),(CombatShieldPreview Plan,CombatShieldConsumeResult Result)> consumed=new();
    private readonly int capacity;
    private readonly int executionCapacity;
    private Guid world;
    private long generation;
    private long epoch;
    private long applicationOrder;
    private double observedAt=double.NegativeInfinity;
    public CombatShieldLedger(int capacity=256,int executionCapacity=16384)
    { if(capacity<=0||executionCapacity<=0)throw new ArgumentOutOfRangeException(nameof(capacity));this.capacity=capacity;this.executionCapacity=executionCapacity; }
    public void Reset(Guid worldId,long runGeneration)
    {
        if(worldId==Guid.Empty||runGeneration<0)throw new ArgumentException("Explicit world and generation required.");
        world=worldId;generation=runGeneration;epoch++;applicationOrder=0;owner=new();entries.Clear();revisions.Clear();uncertain.Clear();consumed.Clear();observedAt=double.NegativeInfinity;
    }
    private bool Valid(CombatShieldActor actor)=>world!=Guid.Empty&&actor.WorldId==world&&actor.Generation==generation&&actor.InstanceId!=Guid.Empty&&actor.EntityId is not(0 or 0xE0000000);
    private long Revision(CombatShieldActor actor)=>revisions.GetValueOrDefault(actor,epoch<<32);
    private void Changed(CombatShieldActor actor)=>revisions[actor]=Revision(actor)+1;
    // An ambiguous hit stays consumed. Only a later, independently confirmed
    // empty census may admit a new quote for this actor. Keep execution history.
    internal bool RecoverEmpty(CombatShieldActor target)
    {
        if (!Valid(target) || !uncertain.Contains(target) || entries.Keys.Any(k => k.Target == target)) return false;
        uncertain.Remove(target);
        Changed(target);
        return true;
    }

    public bool Register(CombatShieldKey key,uint absoluteHp,double now,double expiresAt,CombatShieldReplacement replacement,string evidence)
    {
        if(!Valid(key.Target)||uncertain.Contains(key.Target)||key.SourceInstanceId==Guid.Empty||key.StatusId==0||absoluteHp==0||
            !double.IsFinite(now)||now<observedAt||!double.IsFinite(expiresAt)||expiresAt<=now||string.IsNullOrWhiteSpace(evidence)||!Enum.IsDefined(replacement))return false;
        Expire(now);
        if(entries.ContainsKey(key)&&replacement!=CombatShieldReplacement.ReplaceSameKey||!entries.ContainsKey(key)&&entries.Count>=capacity)return false;
        entries[key]=new(key,absoluteHp,expiresAt,evidence,now,++applicationOrder);Changed(key.Target);return true;
    }
    public bool Dispel(CombatShieldKey key)
    { if(!Valid(key.Target)||!entries.Remove(key))return false;Changed(key.Target);return true; }

    // A confirmed partial absorption changes neither the application order nor
    // the expiry. Only a new application may increase a layer's remaining HP.
    internal bool ReduceRemaining(CombatShieldKey key, uint remaining)
    {
        if (!Valid(key.Target) || uncertain.Contains(key.Target) || remaining == 0 ||
            !entries.TryGetValue(key, out var row) || remaining > row.RemainingHp) return false;
        if (remaining == row.RemainingHp) return true;
        entries[key] = row with { RemainingHp = remaining };
        Changed(key.Target);
        return true;
    }
    public bool RegisterBatch(IReadOnlyList<CombatShieldRegistration> registrations,double now)
        => RegisterBatch(registrations, now, []);

    // Validate the whole exchange before retiring a confirmed balance. A
    // replacement is not damage and must never produce a break receipt.
    internal bool RegisterBatch(IReadOnlyList<CombatShieldRegistration> registrations, double now,
        IReadOnlyCollection<CombatShieldKey> replaced)
    {
        if(registrations==null||registrations.Count==0||!double.IsFinite(now)||now<observedAt)return false;
        var batch=registrations.ToImmutableArray();
        var keys=new HashSet<CombatShieldKey>();
        foreach(var registration in batch)
            if(registration==null||!Valid(registration.Key.Target)||uncertain.Contains(registration.Key.Target)||registration.Key.SourceInstanceId==Guid.Empty||
                registration.Key.StatusId==0||registration.AbsoluteHp==0||!double.IsFinite(registration.ExpiresAt)||registration.ExpiresAt<=now||
                string.IsNullOrWhiteSpace(registration.Evidence)||!Enum.IsDefined(registration.Replacement)||!keys.Add(registration.Key))return false;
        Expire(now);
        if (replaced.Count != replaced.Distinct().Count() ||
            replaced.Any(key => !entries.ContainsKey(key) || !keys.Any(next => next.Target == key.Target)) ||
            entries.Count - replaced.Count + keys.Count(key => !entries.ContainsKey(key) || replaced.Contains(key)) > capacity ||
            batch.Any(registration => entries.ContainsKey(registration.Key) && !replaced.Contains(registration.Key) &&
                registration.Replacement != CombatShieldReplacement.ReplaceSameKey)) return false;
        foreach (var key in replaced) entries.Remove(key);
        foreach(var registration in batch)
        {entries[registration.Key]=new(registration.Key,registration.AbsoluteHp,registration.ExpiresAt,registration.Evidence,now,++applicationOrder);Changed(registration.Key.Target);}
        return true;
    }
    public void Expire(double now)
    {
        if(!double.IsFinite(now)||now<observedAt)throw new ArgumentOutOfRangeException(nameof(now));observedAt=now;
        foreach(var key in entries.Where(p=>p.Value.ExpiresAt<=now).Select(p=>p.Key).ToArray())Dispel(key);
    }
    public IReadOnlyList<CombatShieldEntry> Snapshot(CombatShieldActor actor)=>Valid(actor)
        ? entries.Values.Where(e=>e.Key.Target==actor).ToImmutableArray():ImmutableArray<CombatShieldEntry>.Empty;
    public CombatShieldPreview? Preview(CombatShieldActor target,uint damage,double now,CombatShieldContext context,
        IReadOnlyList<CombatShieldKey> absorptionOrder,string orderingEvidence,out string reason)
    {
        reason="Unknown, stale or incomplete shield context.";
        if(!Valid(target)||uncertain.Contains(target)||!double.IsFinite(now)||now<observedAt||context is not {Complete:true}||
            context.ObservedKeys==null||string.IsNullOrWhiteSpace(context.Evidence)||string.IsNullOrWhiteSpace(orderingEvidence)||absorptionOrder==null)return null;
        Expire(now);
        var keys=entries.Keys.Where(k=>k.Target==target).ToHashSet();
        if(context.ObservedKeys.Count!=keys.Count||context.ObservedKeys.Distinct().Count()!=keys.Count||!keys.SetEquals(context.ObservedKeys)||
            absorptionOrder.Count!=keys.Count||absorptionOrder.Distinct().Count()!=keys.Count||!keys.SetEquals(absorptionOrder))
        {reason="Observed logical/native shields and explicit absorption order must exactly match the registered owned set.";return null;}
        var remaining=damage;var allocations=new List<CombatShieldConsumption>();
        foreach(var key in absorptionOrder)
        {var before=entries[key].RemainingHp;var absorbed=Math.Min(before,remaining);remaining-=absorbed;allocations.Add(new(key,before,absorbed,before-absorbed));}
        reason="Exact absolute-HP preview; caller supplied complete shield census and ordering evidence.";
        return new(owner,target,Revision(target),damage,now,allocations,context.Evidence+"; "+orderingEvidence);
    }
    public bool IsCurrent(CombatShieldPreview preview)=>ReferenceEquals(preview.Owner,owner)&&Valid(preview.Target)&&
        !uncertain.Contains(preview.Target)&&preview.Revision==Revision(preview.Target)&&
        preview.Entries.All(e=>entries.TryGetValue(e.Key,out var entry)&&entry.RemainingHp==e.Before&&entry.ExpiresAt>observedAt);
    public CombatShieldConsumeResult MarkUncertain(Guid executionId, CombatShieldPreview preview)
    {
        if(executionId==Guid.Empty||!ReferenceEquals(preview.Owner,owner)||!Valid(preview.Target))
            return new("rejected",0,preview.Damage,"Foreign or previous-run preview cannot invalidate the current shield context.");
        uncertain.Add(preview.Target);Changed(preview.Target);
        var key=(executionId,preview.Target);
        if(consumed.TryGetValue(key,out var prior))
        {
            if(!ReferenceEquals(prior.Plan,preview))return new("conflict",0,preview.Damage,"Execution/target already reserved with another preview; current actor blocked without consumption.");
            var result=prior.Result with {State="uncertain",Reason="Native outcome uncertain; actor blocked until an independently confirmed empty shield census or reset."};
            consumed[key]=(preview,result);return result;
        }
        var uncertainResult=new CombatShieldConsumeResult("uncertain",0,preview.Damage,"Native outcome uncertain even though the quote may be stale; actor blocked until an independently confirmed empty shield census or reset.");
        if(consumed.Count<executionCapacity)consumed.Add(key,(preview,uncertainResult));
        return uncertainResult;
    }
    public CombatShieldConsumeResult Consume(Guid executionId,CombatShieldPreview preview,bool outcomeUncertain=false)
    {
        var key=(executionId,preview.Target);
        if(consumed.TryGetValue(key,out var prior))return ReferenceEquals(prior.Plan,preview)?prior.Result:
            new("conflict",0,preview.Damage,"Execution/target already reserved with another immutable preview; not repeated.");
        if(executionId==Guid.Empty||consumed.Count>=executionCapacity||!IsCurrent(preview))return new("rejected",0,preview.Damage,"Stale preview, invalid execution or retention capacity exhausted.");
        var result=new CombatShieldConsumeResult(outcomeUncertain?"uncertain":"consumed",outcomeUncertain?0:preview.Absorbed,
            outcomeUncertain?preview.Damage:preview.RemainingDamage,outcomeUncertain?"Do not retry. Target blocked until an independently confirmed empty shield census or reset.":"Exact HP shield allocation consumed once.");
        consumed.Add(key,(preview,result));
        if(outcomeUncertain)uncertain.Add(preview.Target);
        else foreach(var allocation in preview.Entries)
        {if(allocation.After==0)entries.Remove(allocation.Key);else entries[allocation.Key]=entries[allocation.Key] with{RemainingHp=allocation.After};}
        Changed(preview.Target);return result;
    }
}
