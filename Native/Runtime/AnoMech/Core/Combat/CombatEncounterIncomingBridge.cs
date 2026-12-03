#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.Json;
using AnoMech.Core.Game;

namespace AnoMech.Core.Combat;

public sealed record CombatEncounterIncomingHit(Guid ExecutionId,DamageEventContext Context,string ScenarioRevision,string CueId,
    uint ActionId,double WorldTime,CombatActorToken Source,IReadOnlyList<CombatActorToken> HitTargets);
public sealed record CombatEncounterIncomingAuthority(string Profile,string GameVersion,string ScenarioRevision,string Phase,
    uint ActionId,string NumericalProvenance,bool ExplicitlyEnabled);

public sealed class CombatEncounterIncomingPlan
{
    internal CombatEncounterIncomingPlan(Guid owner,CombatEncounterIncomingHit hit,CombatIncomingBatchPlan batch,Func<bool> current)
    {Owner=owner;Hit=hit;Batch=batch;Current=current;}
    internal Guid Owner{get;}
    internal Func<bool> Current{get;}
    public CombatEncounterIncomingHit Hit{get;}
    public CombatIncomingBatchPlan Batch{get;}
    internal CombatIncomingBatchResult? Result{get;set;}
}

public sealed class CombatEncounterIncomingBridge(CombatResolutionService service,Func<DamageEventContext> context,Func<double> worldTime)
{
    public const string ReferenceProfile="cn-2026.10.06-controlled-encounter-incoming-v1";
    private readonly Guid owner=Guid.NewGuid();
    private readonly Dictionary<(DamageEventContext Context,string Cue),(string Fingerprint,CombatEncounterIncomingPlan? Plan,CombatIncomingBatchResult Result)> retained=[];
    public CombatEncounterIncomingPlan? Prepare(CombatEncounterIncomingHit hit,CombatEncounterIncomingAuthority authority,
        IReadOnlyList<CombatResolutionRequest> targets,Func<bool> numericalContextCurrent,out CombatIncomingBatchResult result,CombatIncomingBatchPresentation? presentation=null)
    {
        CombatIncomingBatchResult Reject(string reason)=>new(hit.ExecutionId,"unsupported",reason,0,false,[]);
        result=Reject("A current source-bound cue, explicit reference authority and frozen actual hit identities are required.");
        if(hit.ExecutionId==Guid.Empty||hit.Context==null||hit.Context.RunEpoch==Guid.Empty||hit.Context.Generation<=0||string.IsNullOrWhiteSpace(hit.CueId)||
            string.IsNullOrWhiteSpace(hit.ScenarioRevision)||hit.Source==null||hit.ActionId==0||!double.IsFinite(hit.WorldTime)||!double.IsFinite(worldTime())||hit.WorldTime>worldTime()||
            hit.Context!=context()||hit.HitTargets is not{Count:>0 and <=32}||hit.HitTargets.Any(t=>t==null)||
            hit.HitTargets.Distinct().Count()!=hit.HitTargets.Count||authority==null||numericalContextCurrent==null||targets is not{Count:>0}||targets.Any(r=>r==null||r.Target==null))return null;
        var key=(hit.Context,hit.CueId);
        var fingerprint=JsonSerializer.Serialize(new{hit,authority,targets,presentation});
        if(retained.TryGetValue(key,out var previous))
        {
            result=previous.Fingerprint==fingerprint?previous.Plan?.Result??previous.Result:
                Reject("The resolved cue was already bound to different input; no repeat or changed target set is allowed.") with{State="conflict"};
            return previous.Fingerprint==fingerprint&&previous.Plan?.Result==null?previous.Plan:null;
        }
        var resultHolder=result;
        CombatEncounterIncomingPlan? Stop(string why)
        {resultHolder=Reject(why);retained.Add(key,(fingerprint,null,resultHolder));return null;}

        if(retained.Count>=16384){result=Reject("Encounter cue retention is full; replace the bridge for a new owned run.");return null;}
        if(!authority.ExplicitlyEnabled||authority.Profile!=ReferenceProfile||authority.GameVersion!=CombatPeriodicDefinitions.GameVersion||
            authority.NumericalProvenance!="controlled-pre-target-defense-reference"||authority.ScenarioRevision!=hit.ScenarioRevision||
            authority.Phase!=hit.Context.Phase||authority.ActionId!=hit.ActionId)
        {Stop("Unknown/disabled encounter numbers, observed post-defense HP or unused practice MaxHP fractions cannot become a retail incoming base.");result=resultHolder;return null;}
        var damageTargets=targets.Select(r=>r.Target).ToArray();
        if(damageTargets.Any(t=>!hit.HitTargets.Contains(t))||targets.Any(r=>r.ExecutionId!=hit.ExecutionId||r.Source!=hit.Source||r.ActionId!=hit.ActionId||
            r.IncomingDamage?.Base?.GameVersion!=authority.GameVersion)||!numericalContextCurrent())
        {Stop("Numerical input must belong to this exact owned resolved hit and complete current reference context.");result=resultHolder;return null;}
        var visual=hit.HitTargets.Except(damageTargets).ToImmutableArray();
        var batch=service.PrepareIncomingBatch(new(hit.ExecutionId,hit.Source,hit.ActionId,targets[0].Delivery,targets,visual,presentation),out result);
        if(batch==null){retained.Add(key,(fingerprint,null,result));return null;}
        var frozen=hit with{HitTargets=hit.HitTargets.ToImmutableArray()};
        var plan=new CombatEncounterIncomingPlan(owner,frozen,batch,numericalContextCurrent);
        retained.Add(key,(fingerprint,plan,result));return plan;
    }
    public CombatIncomingBatchResult Release(CombatEncounterIncomingPlan plan)
    {
        if(plan.Owner!=owner)return new(plan.Hit.ExecutionId,"unsupported","Foreign encounter release plan.",0,false,[]);
        if(plan.Result!=null)return plan.Result;
        if(context()!=plan.Hit.Context||!double.IsFinite(worldTime())||worldTime()<plan.Hit.WorldTime||!plan.Current())
            return plan.Result=new(plan.Hit.ExecutionId,"cancelled","Cue context or numerical ownership changed before its exclusive release; no replay.",0,false,[]);
        return plan.Result=service.ApplyIncomingBatch(plan.Batch);
    }
}
