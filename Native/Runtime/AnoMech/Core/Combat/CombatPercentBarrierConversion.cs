#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace AnoMech.Core.Combat;

public interface ICombatPercentBarrierConversionTransport
{
    CombatNativeBarrierConversionPlan? PreparePercentBarrierConversion(CombatActorToken source,IReadOnlyList<CombatActorToken> targets,
        uint job,uint action,int level,double remaining,out string reason);
    CombatBarrierConversionCommit CommitPercentBarrierConversion(CombatNativeBarrierConversionPlan plan,IReadOnlyList<CombatResolutionResult> releases);
}
public sealed class CombatNativeBarrierConversionPlan
{
    internal CombatNativeBarrierConversionPlan(CombatActorToken source,Guid consumedExecution,ushort consumedStatus,IReadOnlyList<CombatNativePercentBarrierPlan> barriers)
    {Source=source;ConsumedExecution=consumedExecution;ConsumedStatus=consumedStatus;Barriers=barriers.ToImmutableArray();}
    public CombatActorToken Source {get;}
    public Guid ConsumedExecution {get;}
    public ushort ConsumedStatus {get;}
    public IReadOnlyList<CombatNativePercentBarrierPlan> Barriers {get;}
}
public sealed record CombatBarrierConversionCommit(string State,string Reason);

public sealed partial class OwnedWorldCombatTransport:ICombatPercentBarrierConversionTransport
{
    private readonly HashSet<CombatNativeBarrierConversionPlan> conversionPlans=[];
    private readonly Dictionary<CombatNativeBarrierConversionPlan,CombatBarrierConversionCommit> conversionResults=[];
    public CombatNativeBarrierConversionPlan? PreparePercentBarrierConversion(CombatActorToken source,IReadOnlyList<CombatActorToken> targets,
        uint job,uint action,int level,double remaining,out string reason)
    {
        reason="A source-owned exact shield and a complete frozen party census are required for conversion.";
        var rule=CombatPercentBarrierRules.Embedded.Find(job,action,level);
        if(rule?.Conversion is not{} conversion||!ShieldReady(out reason)||conversionPlans.Count>=4096||targets.Count is <1 or >8||
            targets.Distinct().Count()!=targets.Count||!targets.Contains(source)||!shieldOwners.TryGetValue(source,out var shields)||shields.Count!=1||
            !TryRead(source,out var from,out _)||from is not{Alive:true})return null;
        var original=shields[0];
        if(original.Source!=source||original.Key.StatusId!=conversion.ConsumedStatus||original.OriginalBarrierExecution==Guid.Empty)return null;
        var amount=exactShields.Snapshot(ShieldActor(source)).SingleOrDefault(entry=>entry.Key==original.Key)?.RemainingHp??0;
        if(amount==0)return null;
        var execution=Guid.NewGuid();var barriers=new List<CombatNativePercentBarrierPlan>();
        foreach(var target in targets)
        {
            if(!TryRead(target,out var to,out _)||to is not{Alive:true}||System.Numerics.Vector3.Distance(from.Position,to.Position)>conversion.Radius)return null;
            var plan=PreparePercentBarrierCore(source,target,job,action,level,remaining,target==source?amount:0,out reason,execution);
            if(plan==null)return null;
            barriers.Add(plan);
        }
        var result=new CombatNativeBarrierConversionPlan(source,original.OriginalBarrierExecution,conversion.ConsumedStatus,barriers);
        conversionPlans.Add(result);reason="Conversion prepared without writes or a simulated shield break.";return result;
    }
    public CombatBarrierConversionCommit CommitPercentBarrierConversion(CombatNativeBarrierConversionPlan plan,IReadOnlyList<CombatResolutionResult> releases)
    {
        if(!ShieldReady(out _)||!conversionPlans.Contains(plan))return new("rejected","Unknown or previous-generation conversion plan.");
        if(conversionResults.TryGetValue(plan,out var previous))return previous;
        CombatBarrierConversionCommit Stop(string reason)
        {
            foreach(var barrier in plan.Barriers)MarkShieldUncertain(barrier.Execution,barrier.Census);
            var result=new CombatBarrierConversionCommit("uncertain",reason+"; no rollback or replay after a conversion release.");
            conversionResults.Add(plan,result);return result;
        }
        if(releases.Count!=plan.Barriers.Count||releases.Select(r=>r.TargetEntityId).Distinct().Count()!=releases.Count||
            releases.Select(r=>r.GlobalSequence).Distinct().Count()!=1)return Stop("The confirmed conversion recipient set changed.");
        if(!TryRead(plan.Source,out var sourceActor,out _)||sourceActor is not{Alive:true}||Get(plan.Source).Proxy.ClassJob!=plan.Barriers[0].Rule.Job)
            return Stop("The native conversion source job or ownership changed.");
        foreach(var barrier in plan.Barriers)
        {
            var receipt=releases.SingleOrDefault(r=>r.TargetEntityId==barrier.Target.EntityId);
            if(receipt==null||receipt.State!="applied"||receipt.ExecutionId!=barrier.Execution||receipt.ActionId!=barrier.Rule.Action||
                receipt.SourceEntityId!=barrier.Source.EntityId||receipt.GlobalSequence==0||!receipt.ResponseEmissionStarted||
                !ShieldPlanCurrent(barrier.Census,out _)||!TryRead(barrier.Target,out var actor,out _)||actor is not{Alive:true}||
                actor.MaxHealth!=barrier.Maximum||actor.Health!=receipt.HealthAfter||world.Events.Elapsed>=barrier.Expires)
                return Stop("A conversion target, HP, expiry or original shield census failed confirmation.");
        }
        if(!shieldOwners.TryGetValue(plan.Source,out var originals)||originals.Count!=1||originals[0] is not{} original||
            original.Source!=plan.Source||original.Key.StatusId!=plan.ConsumedStatus||original.OriginalBarrierExecution!=plan.ConsumedExecution)
            return Stop("The original source-owned barrier instance changed.");
        try
        {
            if(!exactShields.Dispel(original.Key))return Stop("The original exact barrier could not retire.");
            original.Status.Despawn();shieldOwners.Remove(plan.Source);Get(plan.Source).Actor.RefreshExactShieldDisplay(this);
            foreach(var prepared in plan.Barriers)
            {
                var barrier=prepared;
                if(prepared.Target==plan.Source)
                {
                    if(!TryPrepareShield(plan.Source,0,0,out var empty,out var why))return Stop(why);
                    barrier=new(prepared.Source,prepared.Target,prepared.Rule,prepared.Execution,prepared.Maximum,prepared.Amount,prepared.Expires,empty!);
                    percentBarrierPlans.Add(barrier);
                }
                var result=CommitPercentBarrier(barrier,releases.Single(r=>r.TargetEntityId==barrier.Target.EntityId));
                if(result.State!="registered")return Stop(result.Reason);
            }
            var committed=new CombatBarrierConversionCommit("registered","Confirmed conversion retired the original instance and registered each exact party barrier.");
            conversionResults.Add(plan,committed);return committed;
        }
        catch(Exception error){return Stop(error.Message);}
    }
}
