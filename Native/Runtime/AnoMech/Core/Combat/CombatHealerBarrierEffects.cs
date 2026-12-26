#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace AnoMech.Core.Combat;

public sealed class CombatHealerBarrierPlan
{
    internal CombatHealerBarrierPlan(object owner,Guid execution,CombatShieldActor source,CombatShieldActor target,
        CombatHealerBarrierAmount amount,CombatShieldPreview census,double at,CombatShieldReplacement replacement,string? stackingProfile)
    {Owner=owner;Execution=execution;Source=source;Target=target;Amount=amount;Census=census;At=at;Replacement=replacement;StackingProfile=stackingProfile;}
    internal string? StackingProfile {get;}
    internal IReadOnlyList<CombatShieldKey> Replaced { get; init; } = [];
    internal object Owner {get;}
    internal CombatShieldPreview Census {get;}
    internal CombatShieldReplacement Replacement {get;}
    public Guid Execution {get;}
    public CombatShieldActor Source {get;}
    public CombatShieldActor Target {get;}
    public CombatHealerBarrierAmount Amount {get;}
    public double At {get;}
}
public sealed record CombatHealerBarrierCommit(string State,uint HealingAmount,IReadOnlyList<CombatHealerBarrierGrant> Barriers,string Reason);

public sealed class CombatHealerBarrierEffects
{
    private object owner=new();
    private Guid world;
    private long generation;
    private readonly CombatHealerBarrierRules rules;
    private readonly CombatShieldLedger ledger;
    private readonly Dictionary<(Guid Execution,CombatShieldActor Target),CombatHealerBarrierPlan> prepared=new();
    private readonly Dictionary<CombatHealerBarrierPlan,CombatHealerBarrierCommit> completed=new();
    public CombatHealerBarrierEffects(CombatHealerBarrierRules rules):this(rules,new()) {}
    internal CombatHealerBarrierEffects(CombatHealerBarrierRules rules,CombatShieldLedger ledger)
    {this.rules=rules;this.ledger=ledger;}
    public void Reset(Guid worldId,long runGeneration)
    {ledger.Reset(worldId,runGeneration);world=worldId;generation=runGeneration;owner=new();prepared.Clear();completed.Clear();}
    private bool Valid(CombatShieldActor actor)=>actor.WorldId==world&&world!=Guid.Empty&&actor.Generation==generation&&
        actor.InstanceId!=Guid.Empty&&actor.EntityId is not(0 or 0xE0000000);
    private bool Advance(double now)
    {try{ledger.Expire(now);return true;}catch(ArgumentOutOfRangeException){return false;}}
    public CombatHealerBarrierPlan? Prepare(Guid execution,CombatShieldActor source,CombatShieldActor target,uint job,uint action,int level,
        uint nominalHealing,bool critical,bool emergencyTactics,double now,CombatShieldContext context,
        CombatShieldReplacement replacement=CombatShieldReplacement.RejectExisting,double? remainingDuration=null,string? stackingProfile=null)
    {
        if(execution==Guid.Empty||prepared.Count>=8192||!Valid(source)||!Valid(target)||!double.IsFinite(now)||
            prepared.ContainsKey((execution,target))||!Enum.IsDefined(replacement))return null;
        var amount=rules.Calculate(rules.Profile,job,action,level,nominalHealing,critical,emergencyTactics);
        if(amount==null||!Advance(now))return null;
        if(remainingDuration is{} duration)
        {
            if(!double.IsFinite(duration)||duration<=0||amount.Barriers.Any(b=>duration>b.Duration+.001))return null;
            amount=amount with{Barriers=amount.Barriers.Select(b=>b with{Duration=duration}).ToImmutableArray()};
        }
        // A zero-damage quote freezes the shield census without choosing an absorption priority.
        var current=ledger.Snapshot(target);
        var keys=current.Select(s=>s.Key).ToImmutableArray();
        var census=ledger.Preview(target,0,now,context,keys,"Zero damage; no absorption priority inferred",out _);
        if(census==null)return null;
        var stacking=CombatHealerBarrierRules.CanStackHealerBarriers(stackingProfile,amount,source,current);
        if(stackingProfile!=null&&!stacking)return null;
        if(!stacking&&amount.Barriers.Count>0&&current.Any(s=>s.Key.SourceInstanceId!=source.InstanceId||!amount.Barriers.Any(b=>b.Status==s.Key.StatusId)))return null;
        CombatShieldKey[] replaced = [];
        if (stackingProfile == CombatHealerShieldPolicy.Profile)
        {
            var granted = amount.Barriers.Where(g => CombatHealerShieldPolicy.Allows(g.Status, g.Amount, current)).ToImmutableArray();
            replaced = CombatHealerShieldPolicy.Replaced(current, granted);
            if (current.Where(e => !replaced.Contains(e.Key)).Sum(e => (long)e.RemainingHp) +
                granted.Sum(g => (long)g.Amount) > uint.MaxValue) return null;
            amount = amount with { Barriers = granted };
        }
        var plan=new CombatHealerBarrierPlan(owner,execution,source,target,amount,census,now,replacement,stackingProfile)
            { Replaced = replaced };
        prepared.Add((execution,target),plan);return plan;
    }
    public CombatHealerBarrierCommit CommitAfterHealing(CombatHealerBarrierPlan plan,CombatResolutionResult healing,double now)
    {
        CombatHealerBarrierCommit Refused(string reason)=>new("rejected",0,ImmutableArray<CombatHealerBarrierGrant>.Empty,reason);
        if(!ReferenceEquals(plan.Owner,owner)||!Valid(plan.Source)||!Valid(plan.Target))return Refused("Foreign or expired world plan.");
        if(completed.TryGetValue(plan,out var retained))return retained;
        if(!double.IsFinite(now)||now<plan.At||!Advance(now)||!ledger.IsCurrent(plan.Census))return Refused("Shield context changed before healing completed.");
        if(healing.ExecutionId==plan.Execution&&healing.ActionId==plan.Amount.Action&&healing.SourceEntityId==plan.Source.EntityId&&
            healing.TargetEntityId==plan.Target.EntityId&&healing.ResponseEmissionStarted&&healing.State!="applied")
        {
            var uncertain=new CombatHealerBarrierCommit("uncertain",0,ImmutableArray<CombatHealerBarrierGrant>.Empty,"The healing response is uncertain; no barrier registration or replay is permitted for this plan.");
            completed.Add(plan,uncertain);return uncertain;
        }
        if(healing.ExecutionId!=plan.Execution||healing.ActionId!=plan.Amount.Action||healing.SourceEntityId!=plan.Source.EntityId||
            healing.TargetEntityId!=plan.Target.EntityId||healing.NominalAmount!=plan.Amount.TotalHealing||healing.State!="applied"||
            !healing.ResponseEmissionStarted||healing.GlobalSequence==0||healing.HealthAfter<healing.HealthBefore||
            healing.AppliedDelta!=healing.HealthAfter-healing.HealthBefore||healing.AppliedDelta>healing.NominalAmount)
            return Refused("A matching confirmed healing result is required; shields use nominal healing including overheal.");
        var entries=plan.Amount.Barriers.Select(b=>new CombatShieldRegistration(new(plan.Target,plan.Source.InstanceId,b.Status),b.Amount,
            now+b.Duration,plan.Replacement,rules.Profile)).ToImmutableArray();
        var registered=entries.Length==0||ledger.RegisterBatch(entries,now,plan.Replaced);
        var result=new CombatHealerBarrierCommit(registered?"registered":"blocked",plan.Amount.TotalHealing,
            registered?plan.Amount.Barriers:ImmutableArray<CombatHealerBarrierGrant>.Empty,
            registered?"Owned effect ledger committed once; native status delivery remains the caller's responsibility.":"Existing shield or capacity blocked the whole registration; healing is not replayed.");
        completed.Add(plan,result);return result;
    }
    public IReadOnlyList<CombatShieldEntry> Snapshot(CombatShieldActor target)=>ledger.Snapshot(target);
    public CombatShieldPreview? PrepareAbsorption(CombatShieldActor target,uint damage,double now,CombatShieldContext context,
        IReadOnlyList<CombatShieldKey> order,string orderEvidence)=>ledger.Preview(target,damage,now,context,order,orderEvidence,out _);
    public CombatShieldConsumeResult Consume(Guid execution,CombatShieldPreview plan,bool uncertain=false)=>ledger.Consume(execution,plan,uncertain);
    public void Expire(double now)=>ledger.Expire(now);
}
