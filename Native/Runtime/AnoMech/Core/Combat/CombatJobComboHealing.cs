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
    private (CombatShieldTransferRule Rule,CombatActorToken Target,Guid Original,string Origin)? pendingShieldCopy;
    private void AssessShieldCopy(uint action,CombatActorToken target)
    {
        if(job!="GNB"||CombatComboHealingRules.Embedded.Transfers.SingleOrDefault(r=>r.Action==action) is not {} rule)return;
        pendingShieldCopy=null;
        if(target==source){ShieldCopyAssessment=null;return;}
        ShieldCopyAssessment=transport is ICombatShieldCopyAssessmentTransport copy?copy.AssessShieldCopy(source,target,action,profile.Level):
            new("unsupported","Native exact source-instance assessment is unavailable.",null,null,null);
        BarrierReason=ShieldCopyAssessment.Reason;
        if(ShieldCopyAssessment is not {State:"ready",OriginalBarrierExecution:Guid original})return;
        // ReleaseStatusInput runs after completion and just before the native response. Only
        // bind an unambiguous accepted input that has not already issued its response.
        var candidates=inputActions.Where(pair=>pair.Value==rule.ActionKey&&sequences.TryGetValue(pair.Key,out var input)&&input.Accepted&&
            !pendingInputs.Contains(pair.Key)&&!cancelledInputs.Contains(pair.Key)&&!nativeInputGlobals.ContainsKey(pair.Key)&&
            (action==25758
                ? conditionalInputs.TryGetValue(pair.Key,out var pending)&&pending.Rule.ActionId==action&&pending.Target==target
                : friendlySequences.TryGetValue(pair.Key,out var recipients)&&recipients.Length==1&&recipients[0]==target))
            .Select(pair=>pair.Key).Take(2).ToArray();
        if(candidates.Length==1)pendingShieldCopy=(rule,target,original,candidates[0]);
        else ShieldCopyAssessment=ShieldCopyAssessment with {State="rejected",Reason="No unique completed shield copy input."};
    }
    private void ApplyConfirmedShieldCopy()
    {
        if(pendingShieldCopy is not {} pending||transport is not ICombatShieldCopyAssessmentTransport copy)return;
        var origin=pending.Origin;
        if(!confirmedInputs.Contains(origin)||!nativeInputGlobals.ContainsKey(origin)||cancelledInputs.Contains(origin))return;
        // GNB refreshBuff queues a separate zero-delay event, so its resource can lack grant metadata.
        // Stone must actually be active. Corundum must have attached this input's conditional effect.
        if(pending.Rule.Action==25758)
        {
            if(!conditionalBindings.Values.Any(b=>b.Origin==origin&&b.Rule.ActionId==pending.Rule.Action&&b.Target==pending.Target))return;
        }
        else if(!snapshot.GetProperty("resources").EnumerateArray().Any(r=>r.GetProperty("key").ValueEquals(pending.Rule.ActionKey)&&
            r.GetProperty("enabled").GetBoolean()&&r.GetProperty("value").GetDecimal()>0&&
            r.GetProperty("remaining") is {ValueKind:JsonValueKind.Number} timer&&timer.GetDouble()>0))return;
        pendingShieldCopy=null;
        ShieldCopyAssessment=copy.CommitShieldCopy(source,pending.Target,pending.Rule.Action,profile.Level,pending.Original);
        BarrierReason=ShieldCopyAssessment.Reason;
        if(ShieldCopyAssessment.State=="registered")AppliedBarriers++;
        else RejectedBarriers++;
    }
    private bool ApplyComboHealing(JsonElement emitted)
    {
        var potency=emitted.GetProperty("args")[0];var attached=potency.GetProperty("comboHealing");
        var action=potency.GetProperty("actionId").GetUInt32();var origin=Origin(emitted)??throw new InvalidOperationException("Composite input lost its sequence.");
        // Release acknowledges input. Only a confirmed impact can retire the composite payload.
        var impactOnly = presentedActions.TryGetValue((origin, action), out var sequence) && transport is ICombatPeriodicTransport;
        if (confirmedInputs.Contains(origin) || releasedSequences.Contains(origin) && !impactOnly) return false;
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
        // Equipped i635 seats supply the same numerical snapshot for a composite
        // hit as for an ordinary attack. The attached heal still resolves once.
        var equippedTank = UsesLevel80JobRules || NumericProfileId == CombatHitSettlement.Level90 &&
            transport is OwnedWorldCombatTransport { JobSync: CombatJobSync.Level90Item635V1 };
        var level100Tank = UsesLevel100JobRules && NumericProfileId == CombatHitSettlement.Level100 && job is ("PLD" or "DRK");
        var settleDirectHit = configuredTank || equippedTank || level100Tank;
        var directInputs = settleDirectHit ? DirectHitInputs(potency, false, false, false, false, false) : null;
        var damage=DirectCombatCalculator.Calculate(new(damageFormula,damageBase,numericProfile));
        var healingBase=attached.GetProperty("base").GetInt32();var healing=CombatSourceHealingCalculator.Calculate(healingBase,numericProfile);
        if(!damage.Supported||!healing.Supported)throw new InvalidOperationException(damage.Supported?healing.Reason:damage.Reason);
        static uint Amount(uint baseline,decimal normalized,int raw)
        {var value=decimal.Floor(baseline*normalized/raw);return value is >0 and <=0xFFFFFF?(uint)value:throw new InvalidOperationException("Composite amount exceeds the reviewed native encoding.");}
        var aiBonus = BonusForInput(origin);
        var selected=new List<(CombatActorToken Target,CombatActorState Actor,CombatDamageAdmissionQuote Admission,uint Amount,CombatHitResult? Hit)>();
        foreach(var entry in damageEntries)
        {
            var index = entry.GetProperty("target").GetInt32();
            var frozen = directTargetSnapshots.GetValueOrDefault(origin);
            var target = frozen != null ? frozen.Targets.GetValueOrDefault(index) : enemies.GetValueOrDefault(index);
            if (target == null) { CancelledTargets++; continue; }
            if(!transport.TryRead(target,out var enemy,out _)||enemy is not{Alive:true,Targetable:true,Hostile:true}||
                frozen is not { Confirmed: true } && System.Numerics.Vector3.Distance(actor.Position,enemy.Position)>native.EffectiveRange+actor.HitboxRadius+enemy.HitboxRadius)
            {CancelledTargets++;continue;}
            var admission = CombatDamageAdmission.Quote(transport, source, target, action, CombatDamageCategory.Direct);
            CombatHitResult? hit = null;
            if (settleDirectHit && admission.Decision.State == CombatDamageAdmissionState.Allowed)
            {
                if (directInputs == null || !directInputs.TryGetValue(entry.GetProperty("target").GetInt32(), out var input))
                    throw new InvalidOperationException("Missing the configured tank's direct damage snapshot.");
                hit = CombatHitSettlement.Direct(numericProfile, damageFormula, input, hitSettlement!.Roll(), MedicineAt(input), primaryPercent);
            }
            if (hit != null) hit = aiBonus.Apply(admission.Decision.Adjust(hit));
            var amount = hit?.Amount ?? aiBonus.Damage(admission.Decision.Adjust(Amount(damage.Amount, entry.GetProperty("potency").GetDecimal(), damageBase)));
            selected.Add((target, enemy, admission, amount, hit));
        }
        if(selected.Count==0)return false;
        if(selected.Select(s=>s.Target).Distinct().Count()!=selected.Count)throw new InvalidOperationException("Composite recovery contains repeated hostile recipients.");
        var heal=!rule.RequireAllowedApplication||selected.Any(s=>s.Admission.Decision.State==CombatDamageAdmissionState.Allowed);
        CompositeHealingReason=heal?"One source-derived recovery follows its original native application.":
            "Self recovery on entirely denied or unresolved applications is not established by this version profile.";
        var critical=attached.GetProperty("critical").GetBoolean();var execution=Guid.NewGuid();
        var (healingAmount, healingSteps) = aiBonus.Apply(
            Amount(healing.Baseline, attached.GetProperty("healingPotency").GetDecimal(), healingBase), healing: true,
            original: new Dictionary<string, decimal> { ["sourceCritical"] = critical ? 1 : 0 });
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

        try
        {
            releasedSequences.Add(origin);
            if (!impactOnly) sequence=EmitInputEffect(origin, source,new(action,ActionType.Action,0,(ushort)action,0,0,actor.Rotation,actor.Position,
                AnimationTarget:targets[0].Id,Targets:targets,SourceSequence:localPlayer&&nativeSequences.TryGetValue(origin,out var input)?input:(ushort)0));
            if(sequence==0)throw new InvalidOperationException("Composite input emitted no native response.");
            for(byte index=0;index<selected.Count;index++)
            {
                var item=selected[index];var damageExecution=Guid.NewGuid();var permitted=item.Admission.Decision.State==CombatDamageAdmissionState.Allowed;
                if(!CombatDamageAdmission.Current(transport,item.Admission))throw new InvalidOperationException("Composite damage admission changed after emission.");
                var damageDelta=permitted?CombatDamageAdmission.Apply(transport,item.Admission,item.Amount,damageExecution):0;
                var expectedDamage=!permitted?0:item.Actor.BoundedDamage(item.Amount);var enemyAfter=item.Actor.Health-expectedDamage;
                if(damageDelta!=expectedDamage)throw new InvalidOperationException("Composite damage delta differs from its native receipt.");
                if (!impactOnly) transport.Confirm(item.Target,sequence,index,enemyAfter);
                else if (permitted && !item.Actor.PracticeProtected)
                    ((ICombatPeriodicTransport)transport).PresentDirectDamage(source, item.Target, action, item.Amount, item.Hit?.EffectFlags ?? 0);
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
            if (!impactOnly) transport.Confirm(source,sequence,checked((byte)selected.Count),healthAfter);
            else ((ICombatPeriodicTransport)transport).PresentPeriodicTick(source, healingAmount, true);
            if(!transport.TryRead(source,out var after,out _)||after?.Health!=healthAfter)throw new InvalidOperationException("Composite healing confirmation failed readback.");
            var result=new CombatResolutionResult(execution,"applied","Derived self healing confirmed with the source-frozen critical result.",
                healingAmount,healingDelta,actor.Health,healthAfter,sequence,true,Revision,"source-composite-reference-unvalidated",false,action,source.EntityId,source.EntityId,
                CalculationSteps:healingSteps);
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
