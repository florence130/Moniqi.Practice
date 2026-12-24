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
    private sealed class ThreeHitApplication(CombatActorToken target,int targetNumber,uint actionId)
    {
        public readonly CombatActorToken Target=target;
        public readonly int TargetNumber=targetNumber;
        public readonly uint ActionId=actionId;
        public readonly Guid Group=Guid.NewGuid();
        public readonly Guid[] Executions=Enumerable.Range(0,3).Select(_=>Guid.NewGuid()).ToArray();
        public bool Retired;
        public int Next;
        public uint Sequence;
        public bool EmissionStarted;
        public string? Input;
        public CombatHitResult[]? Hits;
    }
    private readonly Dictionary<string,ThreeHitApplication> threeHitApplications=[];

    private void CaptureThreeHitInput(CombatJobModelAction skill,string origin,IReadOnlyList<CombatActorToken> targets,bool healing)
    {
        var selected=skill.ActionId==7409&&BarrageProfileId!=null&&Resource("BARRAGE")>0||skill.ActionId==3566&&DreamProfileId!=null;
        if(!selected)return;
        if(healing||targets.Count!=1)throw new InvalidOperationException("A three-hit action requires one original hostile target.");
        var application=new ThreeHitApplication(targets[0],enemyNumbers[targets[0]],skill.ActionId);
        threeHitApplications.Add(origin,application);
        ((ICombatSourceLifeObserver)transport).RegisterSourceLifeObserver(application.Target,application,()=>application.Retired=true);
    }

    private void RetireThreeHitApplications()
    {
        foreach(var application in threeHitApplications.Values)
        {
            application.Retired=true;
            ((ICombatSourceLifeObserver)transport).UnregisterSourceLifeObserver(application.Target,application);
        }
    }

    private bool ApplyThreeHit(JsonElement emitted,JsonElement potency,CombatActorState actor,CombatJobActionMetadata action,
        CombatNumericProfile numeric,int primaryPercent,IReadOnlyDictionary<int,CombatHitInput> inputs)
    {
        var dream=potency.TryGetProperty("dream",out var tag);
        if(dream&&potency.TryGetProperty("barrage",out _))throw new InvalidOperationException("Three-hit action tags are exclusive.");
        if(!dream)tag=potency.GetProperty("barrage");
        var profile=dream?DreamProfileId:BarrageProfileId;
        var actionId=dream?3566u:7409u;
        var revision=dream?CombatDreamSettlement.Revision:CombatBarrageSettlement.Revision;
        var origin=Origin(emitted);
        var index=tag.GetProperty("index").GetInt32();
        var first=tag.GetProperty("firstApplicationTime").GetDouble();
        if(profile==null||origin==null||!threeHitApplications.TryGetValue(origin,out var plan)||plan.ActionId!=actionId||
            tag.GetProperty("profile").GetString()!=profile||tag.GetProperty("instance").GetString()!=(dream?"dream:":"barrage:")+origin||
            tag.GetProperty("count").GetInt32()!=3||index is <0 or >2||index!=plan.Next||inputs.Count!=1||
            action.ActionId!=actionId||potency.GetProperty("skill").GetString()!=(dream?"DREAM_WITHIN_A_DREAM":"REFULGENT_ARROW")||
            !double.IsFinite(first)||Math.Abs(potency.GetProperty("applicationTime").GetDouble()-first-(dream?CombatDreamSettlement.Offset(index):CombatBarrageSettlement.Offset(index)))>1e-7)
            throw new InvalidOperationException("Three-hit delivery lost its original action, order or timing identity.");
        var input=inputs.Single().Value;
        if(input.Target!=plan.TargetNumber)
            throw new InvalidOperationException("Three-hit delivery lost its original numerical target binding.");
        var fingerprint=JsonSerializer.Serialize(input with{ApplicationTime=first});
        if(index==0)plan.Input=fingerprint;
        else if(plan.Input!=fingerprint)throw new InvalidOperationException("A later hit changed the cast snapshot.");
        plan.Next++;
        var execution=plan.Executions[index];
        try
        {
            if(plan.Retired||!transport.TryRead(plan.Target,out var target,out _)||target==null||!target.Alive||!target.Targetable||
                target.LocalPlayer||target.Hostile==actor.Hostile||index==0&&System.Numerics.Vector3.Distance(actor.Position,target.Position)>action.EffectiveRange+actor.HitboxRadius+target.HitboxRadius)
            {
                plan.Retired=true;CancelledTargets++;
                completed(new(execution,"cancelled","The original three-hit target is no longer eligible; later hits are retired.",
                    GlobalSequence:plan.Sequence,ResponseEmissionStarted:plan.EmissionStarted,FormulaRevision:revision,
                    ActionId:actionId,SourceEntityId:source.EntityId,TargetEntityId:plan.Target.EntityId,ParentExecutionId:plan.Group));
                return false;
            }
            var admission=CombatDamageAdmission.Quote(transport,source,plan.Target,actionId,CombatDamageCategory.Direct);
            if(index==0)
            {
                ActionEffectEntry[] effects;
                if(admission.Decision.State==CombatDamageAdmissionState.Allowed)
                {
                    plan.Hits=dream?CombatDreamSettlement.Calculate(numeric,input,hitSettlement!.DreamRoll!,MedicineAt(input),primaryPercent):
                        CombatBarrageSettlement.Calculate(numeric,input,hitSettlement!.BarrageRoll!,MedicineAt(input),primaryPercent);
                    var bonus = BonusForInput(origin);
                    for (int i = 0; i < plan.Hits.Length; i++)
                        plan.Hits[i] = bonus.Apply(admission.Decision.Adjust(plan.Hits[i]));
                    effects=plan.Hits.Select(hit=>WithHitFlags(ActionEffectEntry.Damage(target.PracticeProtected?0:hit.Amount,action.AttackType),hit))
                        .Append(ActionEffectEntry.ActionMarker(actionId)).ToArray();
                }
                else effects=CombatBlockedDamage.Effects(admission).ToArray();
                plan.EmissionStarted=true;
                plan.Sequence=EmitInputEffect(origin, source,new(actionId,ActionType.Action,0,checked((ushort)actionId),0,0,actor.Rotation,actor.Position,
                    AnimationTarget:new GameObjectId{Id=plan.Target.GameObjectId},
                    Targets:[new(new GameObjectId{Id=plan.Target.GameObjectId},effects)],SourceSequence:NativeSequence(emitted,false)));
                if(plan.Sequence==0)throw new InvalidOperationException("Three-hit response was not emitted.");
            }
            if(admission.Decision.State!=CombatDamageAdmissionState.Allowed)
            {
                if(!CombatDamageAdmission.Current(transport,admission))throw new InvalidOperationException("Three-hit admission changed before confirmation.");
                transport.Confirm(plan.Target,plan.Sequence,0,target.Health);
                if(!transport.TryRead(plan.Target,out var blockedAfter,out _)||blockedAfter?.Health!=target.Health)
                    throw new InvalidOperationException("Blocked three-hit confirmation changed target HP.");
                ReportBlockedDamage(admission,execution,plan.Sequence,target.Health);
                plan.Retired=true;
                if(index==0)ConfirmNativeInput(origin,input.ApplicationTime);
                return false;
            }
            if(plan.Retired||plan.Hits==null||!transport.TryRead(plan.Target,out var before,out _)||before?.Health!=target.Health)
                throw new InvalidOperationException("Three-hit target changed during response emission.");
            var hit=plan.Hits[index];
            var delta=CombatDamageAdmission.Apply(transport,admission,hit.Amount,execution);
            var expected=target.BoundedDamage(hit.Amount);
            var health=target.Health-expected;
            if(delta!=expected||!transport.TryRead(plan.Target,out var after,out _)||after?.Health!=health)
                throw new InvalidOperationException("Three-hit HP application did not match its bounded per-hit delta.");
            transport.Confirm(plan.Target,plan.Sequence,0,health);
            if(!transport.TryRead(plan.Target,out after,out _)||after?.Health!=health)
                throw new InvalidOperationException("Three-hit HP confirmation was not readable.");
            var receipt=new CombatResolutionResult(execution,"applied","One hit applied under its original three-hit action response.",hit.Amount,delta,
                target.Health,health,plan.Sequence,true,ActionId:actionId,SourceEntityId:source.EntityId,TargetEntityId:plan.Target.EntityId,
                ParentExecutionId:plan.Group,ParentGlobalSequence:plan.Sequence,NativeEmitterEntityId:source.EntityId);
            receipt=WithHitEvidence(receipt,hit,false);
            RecordHostileApplication(potency,plan.Target,plan.Sequence,CombatDamageAdmissionState.Allowed,false);
            if(index==0)
            {
                PublishConfirmedAction(potency,receipt,false,false);
                ConfirmNativeInput(origin,input.ApplicationTime);
                SynchronizeJobState();ConfirmHostileStatusApplications(potency);
            }
            completed(receipt);
            return true;
        }
        catch(Exception error)
        {
            plan.Retired=true;
            completed(new(execution,plan.EmissionStarted?"partial":"failed","Three-hit action stopped without replay: "+error.Message,
                GlobalSequence:plan.Sequence,ResponseEmissionStarted:plan.EmissionStarted,FormulaRevision:revision,
                ActionId:actionId,SourceEntityId:source.EntityId,TargetEntityId:plan.Target.EntityId,ParentExecutionId:plan.Group));
            throw;
        }
        finally
        {
            if(index==2||plan.Retired)((ICombatSourceLifeObserver)transport).UnregisterSourceLifeObserver(plan.Target,plan);
        }
    }
}
