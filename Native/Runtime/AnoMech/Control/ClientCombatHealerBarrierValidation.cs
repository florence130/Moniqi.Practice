#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    public object ValidateHealerBarrierReference()
    {
        if(!CanValidateNpcHealing||!EnsureOwner())throw new InvalidOperationException("The fixed healer barrier fixture requires early unprotected owned P1.");
        var healer=game.World.Party.AllMembers().OfType<SimPartyNpc>().SingleOrDefault(bot=>bot.ClassJob==28);
        var target=game.World.Party.AllMembers().OfType<SimPartyNpc>().SingleOrDefault(bot=>bot.ClassJob==21);
        var enemy=game.World.Children.OfType<SimEnemy>().FirstOrDefault(e=>e.IsActive&&!e.Dead&&e.Targetable&&e.SpawnConfig.IsHostile);
        if(healer==null||target==null||enemy==null||!transport!.TryBind(healer,out var source)||!transport.TryBind(target,out var recipient)||
            !transport.TryBind(enemy,out var hostile)||!transport.TryRead(recipient!,out var fresh,out _)||fresh==null||
            !NpcCombatPresets.TryGet(28,out var preset)||preset==null||!NpcDefensiveProfiles.TryGet(21,90,out var defensive,out _)||defensive==null||
            !catalog.TryGet(185,out var action)||action is not{Effects.Length:1}||action.Effects[0].Kind!=CombatEffectKind.Heal||
            !action.Effects[0].TryResolvePotency(new Dictionary<uint,int>{[68]=28,[72]=90},out var potency,out _)||
            !CombatHealingProbeDefinition.TryBuild(25300,recipient!,fresh,21,defensive,IncomingDamageType.Magical,
                DsrCombatModifiers.ProbeIncomingContextKnown(enemy.ActiveStatuses.Select(s=>s.StatusId),target.ActiveStatuses.Select(s=>s.StatusId)),out var input,out _,out _))
            throw new InvalidOperationException("Fresh owned SCH/WAR, installed Adloquium primary and reviewed neutral incoming context are required.");
        var calculated=Level90HealingCandidate.Calculate(potency,preset.Profile);
        if(!calculated.Supported)throw new InvalidOperationException(calculated.Reason);
        var barrier=transport.PrepareHealerBarrier(source!,recipient!,28,185,90,calculated.Baseline,false,false,out var rejection);
        if(barrier==null)throw new InvalidOperationException("Barrier fixture refused before healing emission: "+rejection);
        healingProbeReserved=true;
        var label=CombatHealingProbeDefinition.Source+"; fixed Adloquium healing/barrier component and synthetic incoming pulses; not full skill input, MP/cast execution or original DSR damage";
        var primary=action with {SecondaryEffects=[],FullActionModelled=false,RemainingGaps=[label]};
        var healingService=new CombatResolutionService(new CombatActionCatalog([primary]),transport);
        var request=new CombatResolutionRequest(barrier.Execution,source!,recipient!,185,preset.Profile,
            new Dictionary<uint,int>{[68]=28,[72]=90},CombatResolutionFormula.Level90DirectHealing,new(true,label),
            new(185,0,0,0,0,label),new(true,100,label),ExclusiveResponseOwnership:true);
        var healing=healingService.Resolve(request);Retain(healing);
        var committed=transport.CommitHealerBarrier(barrier,healing);
        if(committed.State!="registered")throw new InvalidOperationException("Barrier component stopped without replay: "+committed.Reason);
        var initial=transport.CaptureExactShields();var initialNative=CaptureNativePeriodicStatuses();
        var hp=barrier.Amount.Barriers.Single().Amount;
        var first=Pulse(10000,hp);var partial=transport.CaptureExactShields();var partialNative=CaptureNativePeriodicStatuses();
        var second=Pulse(100000,first.Targets.Single().Result.ShieldRemaining);
        healingValidation=new {Source=label,ComponentOnly=true,OriginalDsrDamageCalibrated=false,Target=recipient,Healer=source,
            RuleProfile=barrier.Amount.Profile,Healing=healing,BarrierCommit=committed,InitialShieldHp=hp,
            Initial=initial,InitialNative=initialNative,First=first,Partial=partial,PartialNative=partialNative,
            Second=second,Depleted=transport.CaptureExactShields(),NativeStatuses=CaptureNativePeriodicStatuses(),Time=game.World.Events.Elapsed};
        return healingValidation;

        CombatIncomingBatchResult Pulse(uint basis,uint expectedShield)
        {
            var configured=input! with {Base=input!.Base! with {AmountBeforeTargetDefense=basis,Source=label},ShieldAmount=expectedShield,ShieldSource=label};
            var prediction=IncomingDamageCalculator.Calculate(configured);
            if(!prediction.Supported||prediction.HealthDamage>=target.Health)throw new InvalidOperationException("The barrier fixture must remain nonlethal.");
            var id=Guid.NewGuid();var delivery=new CombatDeliverySpec(25300,0,0,0,5,label);
            var incoming=new CombatResolutionRequest(id,hostile!,recipient!,25300,null,new Dictionary<uint,int>(),CombatResolutionFormula.IncomingDamage,null,
                delivery,new(false,100,label),ExclusiveResponseOwnership:true,IncomingDamage:configured);
            var plan=settlement!.PrepareIncomingBatch(new(id,hostile!,25300,delivery,[incoming]),out var result);
            if(plan!=null)result=settlement.ApplyIncomingBatch(plan);
            foreach(var row in result.Targets)Retain(row.Result);
            if(result.State!="applied")throw new InvalidOperationException("Barrier incoming fixture stopped without replay: "+result.Reason);
            return result;
        }
    }
}
