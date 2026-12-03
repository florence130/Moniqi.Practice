#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using AnoMech.Core.Native.Interfaces;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    public string? CompositeHealingReason{get;private set;}
    public CombatShieldCopyAssessment? ShieldCopyAssessment{get;private set;}
    private void AssessShieldCopy(uint action,CombatActorToken target)
    {
        if(target==source||!CombatComboHealingRules.Embedded.Transfers.Any(r=>r.Action==action))return;
        ShieldCopyAssessment=transport is ICombatShieldCopyAssessmentTransport copy?copy.AssessShieldCopy(source,target,action,profile.Level):
            new("unsupported","Native exact source-instance assessment is unavailable.",null,null,null);
        BarrierReason=ShieldCopyAssessment.Reason;
    }
    private bool ApplyComboHealing(JsonElement emitted)
    {
        var potency=emitted.GetProperty("args")[0];var attached=potency.GetProperty("comboHealing");
        var action=potency.GetProperty("actionId").GetUInt32();var origin=Origin(emitted)??throw new InvalidOperationException("Composite input lost its sequence.");
        if(releasedSequences.Contains(origin))return false;
        var rule=CombatComboHealingRules.Embedded.Find(job,action,profile.Level);
        if(rule==null||attached.GetProperty("profile").GetString()!=CombatComboHealingRules.Profile||
            attached.GetProperty("base").GetInt32()!=rule.HealingPotency||attached.GetProperty("trigger").GetString()!=rule.Trigger||
            rule.Trigger=="combo"&&!ComboContinuation(emitted)||
            !transport.TryRead(source,out var actor,out _)||actor is not{Alive:true,PartyMember:true}||actor.LocalPlayer!=localPlayer||
            metadata(action) is not{} native||!float.IsFinite(native.Range)||native.Range<0||native.AttackType is <1 or >6)
            throw new InvalidOperationException("Composite healing lost its accepted original combo or native source.");
        var damageEntries=potency.GetProperty("perTarget").EnumerateArray().ToArray();
        if(damageEntries.Length is <1 or >16||rule.Trigger=="combo"&&damageEntries.Length!=1)
            throw new InvalidOperationException("Composite recovery exceeds its original hostile target contract.");
        var damageBase=potency.GetProperty("base").GetInt32();
        var numericProfile=NumericProfileAt(potency,out var primaryPercent);
        var configuredTank = job is "WAR" or "PLD" && NumericProfileId == CombatHitSettlement.Level90 &&
            profile.Source.StartsWith(CombatConfiguredPartyAttributes.NpcContract90 + ";", StringComparison.Ordinal);
        var recordedEdenTank = EdenRecordedParty100 && NumericProfileId == CombatHitSettlement.Level100 && job is ("PLD" or "DRK");
        var settleDirectHit = configuredTank || recordedEdenTank;
        var directInputs = settleDirectHit ? DirectHitInputs(potency, false, false, false, false, false) : null;
        var damage=DirectCombatCalculator.Calculate(new(damageFormula,damageBase,numericProfile));
        var healingBase=attached.GetProperty("base").GetInt32();var healing=CombatSourceHealingCalculator.Calculate(healingBase,numericProfile);
        if(!damage.Supported||!healing.Supported)throw new InvalidOperationException(damage.Supported?healing.Reason:damage.Reason);
        static uint Amount(uint baseline,decimal normalized,int raw)
        {var value=decimal.Floor(baseline*normalized/raw);return value is >0 and <=0xFFFFFF?(uint)value:throw new InvalidOperationException("Composite amount exceeds the reviewed native encoding.");}
        var selected=new List<(CombatActorToken Target,CombatActorState Actor,CombatDamageAdmissionQuote Admission,uint Amount,CombatHitResult? Hit)>();
        foreach(var entry in damageEntries)
        {
            if(!enemies.TryGetValue(entry.GetProperty("target").GetInt32(),out var target))throw new InvalidOperationException("Composite recovery lost its original hostile identity.");
            if(!transport.TryRead(target,out var enemy,out _)||enemy is not{Alive:true,Targetable:true,Hostile:true}||
                System.Numerics.Vector3.Distance(actor.Position,enemy.Position)>native.EffectiveRange+actor.HitboxRadius+enemy.HitboxRadius)
            {CancelledTargets++;continue;}
            var admission = CombatDamageAdmission.Quote(transport, source, target, action, CombatDamageCategory.Direct);
            CombatHitResult? hit = null;
            if (settleDirectHit && admission.Decision.State == CombatDamageAdmissionState.Allowed)
            {
                if (directInputs == null || !directInputs.TryGetValue(entry.GetProperty("target").GetInt32(), out var input))
                    throw new InvalidOperationException("Missing the configured tank's direct damage snapshot.");
                hit = CombatHitSettlement.Direct(numericProfile, damageFormula, input, hitSettlement!.Roll(), MedicineAt(input), primaryPercent);
            }
            var amount = hit?.Amount ?? Amount(damage.Amount, entry.GetProperty("potency").GetDecimal(), damageBase);
            selected.Add((target, enemy, admission, amount, hit));
        }
        if(selected.Count==0)return false;
        if(selected.Select(s=>s.Target).Distinct().Count()!=selected.Count)throw new InvalidOperationException("Composite recovery contains repeated hostile recipients.");
        var heal=!rule.RequireAllowedApplication||selected.Any(s=>s.Admission.Decision.State==CombatDamageAdmissionState.Allowed);
        CompositeHealingReason=heal?"One source-derived recovery follows its original native application.":
            "Self recovery on entirely denied or unresolved applications is not established by this version profile.";
        var healingAmount=Amount(healing.Baseline,attached.GetProperty("healingPotency").GetDecimal(),healingBase);
        var critical=attached.GetProperty("critical").GetBoolean();var execution=Guid.NewGuid();
        CombatNativeHealerBarrierPlan? plan=null;
        if(heal&&attached.GetProperty("shield").GetBoolean())
        {
            var reason="Exact composite barrier transport is unavailable.";
            plan=(transport as ICombatComboBarrierTransport)?.PrepareComboBarrier(source,action,profile.Level,healingAmount,critical,execution,out reason);
            if(plan==null){RejectedBarriers++;BarrierReason=reason;}
        }
        var targets=selected.Select(s=>new ActionEffectTarget(new GameObjectId{Id=s.Target.GameObjectId},
            s.Admission.Decision.State!=CombatDamageAdmissionState.Allowed?CombatBlockedDamage.Effects(s.Admission,ComboContinuation(emitted)):
                [WithHitFlags(ActionEffectEntry.Damage(s.Actor.PracticeProtected?0:s.Amount,native.AttackType),s.Hit),ActionEffectEntry.ActionMarker(action,ComboContinuation(emitted))])).ToList();
        if(heal)targets.Add(new(new GameObjectId{Id=source.GameObjectId},[ActionEffectEntry.Healing(healingAmount)]));
        var weaponHits=new List<(CombatResolutionResult Receipt,CombatActorToken Target)>();
        uint sequence=0;
        try
        {
            releasedSequences.Add(origin);
            sequence=transport.Emit(source,new(action,ActionType.Action,0,(ushort)action,0,0,actor.Rotation,actor.Position,
                AnimationTarget:targets[0].Id,Targets:targets,SourceSequence:localPlayer&&nativeSequences.TryGetValue(origin,out var input)?input:(ushort)0));
            if(sequence==0)throw new InvalidOperationException("Composite input emitted no native response.");
            for(byte index=0;index<selected.Count;index++)
            {
                var item=selected[index];var damageExecution=Guid.NewGuid();var permitted=item.Admission.Decision.State==CombatDamageAdmissionState.Allowed;
                if(!CombatDamageAdmission.Current(transport,item.Admission))throw new InvalidOperationException("Composite damage admission changed after emission.");
                var damageDelta=permitted?CombatDamageAdmission.Apply(transport,item.Admission,item.Amount,damageExecution):0;
                var expectedDamage=!permitted?0:BoundedSourceDamage(item.Actor,item.Amount);var enemyAfter=item.Actor.Health-expectedDamage;
                if(damageDelta!=expectedDamage)throw new InvalidOperationException("Composite damage delta differs from its native receipt.");
                transport.Confirm(item.Target,sequence,index,enemyAfter);
                if(!transport.TryRead(item.Target,out var afterDamage,out _)||afterDamage?.Health!=enemyAfter)throw new InvalidOperationException("Composite damage confirmation failed readback.");
                var damageResult=new CombatResolutionResult(damageExecution,"applied","Original damage and derived self recovery share one native release.",
                    item.Amount,damageDelta,item.Actor.Health,enemyAfter,sequence,true,Revision,"source-composite-reference-unvalidated",false,action,source.EntityId,item.Target.EntityId);
                if (permitted) damageResult = WithHitEvidence(damageResult, item.Hit, false);
                RecordHostileApplication(potency,item.Target,sequence,item.Admission.Decision.State,false);
                if(permitted){PublishConfirmedAction(potency,damageResult,false,false);completed(damageResult);weaponHits.Add((damageResult,item.Target));}
                else ReportBlockedDamage(item.Admission,damageExecution,sequence,enemyAfter);
            }
            if(!heal){ConfirmNativeInput(origin);foreach(var hit in weaponHits)ApplyConfirmedWeaponRecovery(potency,hit.Receipt,hit.Target);return true;}
            if(!transport.TryRead(source,out var currentOwner,out _)||currentOwner is not{Alive:true}||currentOwner.Health!=actor.Health||currentOwner.MaxHealth!=actor.MaxHealth)
                throw new InvalidOperationException("Composite recovery source changed after its damage confirmation.");
            var healingDelta=transport.ApplyHealing(source,healingAmount);var expectedHealing=Math.Min(healingAmount,actor.MaxHealth-actor.Health);
            var healthAfter=actor.Health+expectedHealing;
            if(healingDelta!=expectedHealing)throw new InvalidOperationException("Composite healing delta differs from its native receipt.");
            transport.Confirm(source,sequence,checked((byte)selected.Count),healthAfter);
            if(!transport.TryRead(source,out var after,out _)||after?.Health!=healthAfter)throw new InvalidOperationException("Composite healing confirmation failed readback.");
            var result=new CombatResolutionResult(execution,"applied","Derived self healing confirmed with the source-frozen critical result.",
                healingAmount,healingDelta,actor.Health,healthAfter,sequence,true,Revision,"source-composite-reference-unvalidated",false,action,source.EntityId,source.EntityId,
                CalculationSteps:new Dictionary<string,decimal>{{"sourceCritical",critical?1:0}});
            if(plan!=null)
            {
                var committed=((ICombatHealerBarrierTransport)transport).CommitHealerBarrier(plan,result);BarrierReason=committed.Reason;
                if(committed.State=="registered")
                {
                    AppliedBarriers+=committed.Barriers.Count;
                    foreach(var shield in committed.Barriers)RegisterSourceShield(plan.Execution,source,shield.Status,shield.Amount,shield.Duration,origin);
                }
                else RejectedBarriers++;
                if(committed.State=="uncertain")throw new InvalidOperationException(committed.Reason);
                result=result with{ShieldRemaining=checked((uint)committed.Barriers.Sum(b=>(long)b.Amount)),Reason=committed.Reason};
            }
            ConfirmHealingFeedback(result,source);completed(result);ConfirmNativeInput(origin);foreach(var hit in weaponHits)ApplyConfirmedWeaponRecovery(potency,hit.Receipt,hit.Target);return true;
        }
        catch(Exception error)
        {
            completed(new(execution,"partial","Composite response stopped without replay: "+error.Message,GlobalSequence:sequence,
                ResponseEmissionStarted:sequence!=0,ActionId:action,SourceEntityId:source.EntityId,TargetEntityId:source.EntityId));throw;
        }
    }
}
