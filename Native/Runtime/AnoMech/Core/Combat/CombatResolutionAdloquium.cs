#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed class CombatAdloquiumPlan
{
    internal CombatAdloquiumPlan(object owner,CombatResolutionPlan healing,CombatNativeHealerBarrierPlan barrier)
    {Owner=owner;Healing=healing;Barrier=barrier;}
    internal object Owner {get;}
    internal CombatResolutionPlan Healing {get;}
    internal CombatNativeHealerBarrierPlan Barrier {get;}
    public CombatResolutionRequest Request=>Healing.Request;
}

public sealed record CombatAdloquiumResult(CombatResolutionResult Healing,CombatHealerBarrierCommit? Barrier)
{
    public bool Applied=>Healing.State=="applied"&&Barrier?.State=="registered";
}

public sealed class CombatAdloquiumService
{
    public const string Profile="cn-2026.10.06-sch-adlo-input-v1";
    private readonly object owner=new();
    private readonly OwnedWorldCombatTransport native;
    private readonly CombatResolutionService healing;
    private readonly Dictionary<Guid,(string Fingerprint,CombatAdloquiumPlan Plan)> prepared=new();
    private readonly Dictionary<(CombatActorToken Source,ushort Sequence),Guid> sequences=new();
    private readonly Dictionary<CombatAdloquiumPlan,CombatAdloquiumResult> results=new();

    public CombatAdloquiumService(CombatActionCatalog catalog,OwnedWorldCombatTransport native):this(catalog,native,native) {}
    internal CombatAdloquiumService(CombatActionCatalog catalog,OwnedWorldCombatTransport native,ICombatResolutionTransport delivery)
    {
        if(!catalog.TryGet(185,out var definition)||!ReviewedDefinition(definition))throw new ArgumentException("Adloquium source definition changed; a new reviewed input profile is required.");
        this.native=native;
        // This private primary resolver can only be reached through the paired barrier transaction.
        var primary=definition! with {SecondaryEffects=[],Effects=definition!.Effects.Select(e=>e with {UnresolvedConditions=e.UnresolvedConditions?.ToArray()}).ToArray(),
            RemainingGaps=["Paired barrier adapter; ordinary noncritical reference healing only"]};
        healing=new(new CombatActionCatalog([primary]),delivery);
    }

    public static bool ReviewedDefinition(CombatActionSpec? definition)
    {
        static string Hash(string value)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
        if(definition is not{ActionId:185,Range:30,CastType:1,EffectRange:0,CanTargetSelf:true,CanTargetParty:true,CanTargetHostile:false,
            ComboActionId:0,Effects.Length:1,SecondaryEffects.Length:1})return false;
        var effect=definition.Effects[0];var secondary=definition.SecondaryEffects[0];
        return effect is{Kind:CombatEffectKind.Heal,PotencyExpression:"300",Confidence:CombatDataConfidence.ClientDescription,
                RequiredComboActionId:null,DurationSeconds:null,TickIntervalSeconds:null,TargetRule:"selected"}&&
            effect.UnresolvedConditions is not{Length:>0}&&effect.Source is{RowId:185,Sheet:"ActionTransient",Field:"Description"}&&
            effect.Source.GameVersion==CombatPeriodicDefinitions.GameVersion&&
            !string.IsNullOrEmpty(effect.Source.RawExpression)&&
            Hash(effect.Source.RawExpression)=="8E1A3348B7093621A6580E08B8C9637C5AB4DB6607923B6A9E6EC9C500C75EE0"&&
            secondary.Key==CombatSecondaryEffects.UnknownDescription&&secondary.Source is{RowId:185,Sheet:"ActionTransient",Field:"Description"}&&
            secondary.Source.GameVersion==effect.Source.GameVersion&&
            !string.IsNullOrEmpty(secondary.Source.RawExpression)&&
            Hash(secondary.Source.RawExpression)=="FCA39608C62978AEBFB6436079B188F863F87510ADFFD9EE07835A3DA81DB072";
    }

    private static string Fingerprint(CombatResolutionRequest request)=>JsonSerializer.Serialize(request with
        {ExecutionId=Guid.Empty,GlobalNumbers=request.GlobalNumbers.ToImmutableSortedDictionary()});

    public CombatAdloquiumPlan? Prepare(CombatResolutionRequest request,out CombatAdloquiumResult result)
    {
        result=new(new(request.ExecutionId,"unsupported","Only native SCH90 ordinary noncritical Adloquium with paired barrier coverage is supported.",
            ActionId:request.ActionId,SourceEntityId:request.Source.EntityId,TargetEntityId:request.Target.EntityId),null);
        if(request.ActionId!=185||request.SourceSequence==0||request.Profile is not{Level:90}||request.Profile.GameVersion!=CombatPeriodicDefinitions.GameVersion||
            request.Formula!=CombatResolutionFormula.Level90DirectHealing||request.NpcActionDefinition!=null||request.IncomingDamage!=null||
            request.Delivery is not{SpellId:185,AnimationLock:0,AnimationVariation:0,Flags:0,AttackType:0}||
            request.GlobalNumbers==null||!request.GlobalNumbers.TryGetValue(68,out var job)||job!=28||
            !request.GlobalNumbers.TryGetValue(72,out var level)||level!=90||request.Modifiers is not{Complete:true,Critical:false,DirectHit:false,Variance:1,ExtraDamageMultiplier:1}||
            !native.TryRead(request.Source,out var source,out _)||source is not{LocalPlayer:true,Alive:true})return null;
        var fingerprint=Fingerprint(request);
        if(sequences.TryGetValue((request.Source,request.SourceSequence),out var prior))
        {
            var earlier=prepared[prior];
            if(earlier.Fingerprint!=fingerprint){result=result with {Healing=result.Healing with {State="conflict",Reason="Source sequence was rebound; original action is retained."}};return null;}
            if(results.TryGetValue(earlier.Plan,out var completed)){result=completed;return null;}
            result=new(new(earlier.Plan.Request.ExecutionId,"planned","Retained paired action plan."),null);return earlier.Plan;
        }
        if(prepared.Count>=CombatResolutionService.MaximumExecutions||prepared.ContainsKey(request.ExecutionId))return null;
        var direct=healing.Prepare(request,out var quoted);result=new(quoted,null);if(direct==null)return null;
        var barrier=native.PrepareHealerBarrier(request.Source,request.Target,28,185,90,direct.Amount,false,false,out var reason,request.ExecutionId);
        if(barrier==null){result=new(quoted with {State="unsupported",Reason=reason},null);return null;}
        var plan=new CombatAdloquiumPlan(owner,direct,barrier);
        prepared.Add(request.ExecutionId,(fingerprint,plan));sequences.Add((request.Source,request.SourceSequence),request.ExecutionId);return plan;
    }

    public bool IsCurrent(CombatAdloquiumPlan plan,out string reason)
    {
        reason="Foreign or completed paired Adloquium plan.";
        return ReferenceEquals(plan.Owner,owner)&&!results.ContainsKey(plan)&&healing.IsCurrent(plan.Healing,out reason)&&
            native.HealerBarrierPlanCurrent(plan.Barrier,out reason);
    }

    public CombatAdloquiumResult Apply(CombatAdloquiumPlan plan)
    {
        CombatAdloquiumResult Refused(string reason)=>new(new(plan.Request.ExecutionId,"stale",reason,ActionId:185,
            SourceEntityId:plan.Request.Source.EntityId,TargetEntityId:plan.Request.Target.EntityId),null);
        if(!ReferenceEquals(plan.Owner,owner))return Refused("Foreign paired action plan.");
        if(results.TryGetValue(plan,out var completed))return completed;
        if(!IsCurrent(plan,out var reason)){var stale=Refused(reason);results.Add(plan,stale);return stale;}
        results.Add(plan,Refused("Paired action reserved; no reentrant replay."));
        var resolved=healing.Apply(plan.Healing);
        var barrier=resolved.ResponseEmissionStarted?native.CommitHealerBarrier(plan.Barrier,resolved):null;
        var result=new CombatAdloquiumResult(resolved,barrier);results[plan]=result;return result;
    }
}
