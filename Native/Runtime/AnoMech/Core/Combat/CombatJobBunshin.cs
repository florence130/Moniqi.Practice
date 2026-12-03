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
    private sealed class BunshinApplication(CombatActorToken target,int number,CombatBunshinAction rule,double time)
    {
        public readonly CombatActorToken Target=target;
        public readonly int TargetNumber=number;
        public readonly CombatBunshinAction Rule=rule;
        public readonly double SourceTime=time;
        public readonly Guid Execution=Guid.NewGuid();
        public bool Retired;
        public bool Attempted;
    }
    private readonly Dictionary<string,BunshinApplication> bunshinApplications=[];

    private void CaptureBunshinInput(CombatJobModelAction skill,string origin,IReadOnlyList<CombatActorToken> targets,bool healing)
    {
        if(BunshinProfileId==null||Resource("BUNSHIN")<=0||CombatBunshinSettlement.Action(skill.Key) is not{} rule)return;
        if(healing||targets.Count!=1||skill.ActionId!=rule.ParentAction)
            throw new InvalidOperationException("Bunshin requires its original single hostile weapon input.");
        var plan=new BunshinApplication(targets[0],enemyNumbers[targets[0]],rule,snapshot.GetProperty("time").GetDouble());
        bunshinApplications.Add(origin,plan);
        ((ICombatSourceLifeObserver)transport).RegisterSourceLifeObserver(plan.Target,plan,()=>plan.Retired=true);
    }

    private void RetireBunshinApplications(string? origin=null)
    {
        foreach(var pair in bunshinApplications)
        {
            if(origin!=null&&pair.Key!=origin)continue;
            pair.Value.Retired=true;
            ((ICombatSourceLifeObserver)transport).UnregisterSourceLifeObserver(pair.Value.Target,pair.Value);
        }
    }

    private bool ApplyBunshin(JsonElement emitted)
    {
        var potency=emitted.GetProperty("args")[0];var tag=potency.GetProperty("bunshin");
        var origin=Origin(emitted);
        if(BunshinProfileId==null||origin==null||!bunshinApplications.TryGetValue(origin,out var plan)||
            tag.GetProperty("profile").GetString()!=BunshinProfileId||tag.GetProperty("origin").GetString()!=origin||
            tag.GetProperty("instance").GetString()!="bunshin:"+origin||tag.GetProperty("target").GetInt32()!=plan.TargetNumber||
            tag.GetProperty("parentAction").GetUInt32()!=plan.Rule.ParentAction||tag.GetProperty("actionId").GetUInt32()!=plan.Rule.PetAction||
            potency.GetProperty("skill").GetString()!=plan.Rule.Key||potency.GetProperty("actionId").GetUInt32()!=plan.Rule.PetAction||
            potency.GetProperty("base").GetDecimal()!=plan.Rule.Potency||tag.GetProperty("sourceTime").GetDouble()!=plan.SourceTime)
            throw new InvalidOperationException("Bunshin lost its original action and target identity.");
        if(plan.Attempted)return false;
        plan.Attempted=true;
        uint sequence=0;var started=false;
        try
        {
            if(plan.Retired||cancelledInputs.Contains(origin)){CancelledTargets++;return false;}
            if(!transport.IsFrameworkThread||!transport.Ready||!transport.TryRead(source,out var actor,out _)||actor==null||!actor.Alive||actor.LocalPlayer!=localPlayer)
                throw new InvalidOperationException("Bunshin source ownership is unavailable.");
            var inputArray=potency.GetProperty("numericTargets").EnumerateArray().Select(CombatHitInput.Read).ToArray();
            if(inputArray.Length!=1)throw new InvalidOperationException("Bunshin requires exactly one numerical target.");
            var input=inputArray[0];
            var numeric=NumericProfileAt(potency,out var primaryPercent);
            if(input.Target!=plan.TargetNumber||input.Profile!=NumericProfileId||!MatchesAttributeFrame(input)||
                input.Pet?.ActionId!=plan.Rule.PetAction||input.SourceTime!=plan.SourceTime||
                input.SourceTime!=potency.GetProperty("sourceTime").GetDouble()||
                input.SnapshotTime!=potency.GetProperty("snapshotTime").GetDouble()||input.SnapshotTime!=tag.GetProperty("snapshotTime").GetDouble()||
                input.ApplicationTime!=potency.GetProperty("applicationTime").GetDouble()||
                Math.Abs(input.SnapshotTime-input.SourceTime-CombatBunshinSettlement.CalculationDelaySeconds)>1e-7||
                Math.Abs(input.ApplicationTime-input.SnapshotTime-plan.Rule.ApplicationDelaySeconds)>1e-7||
                !potency.GetProperty("perTarget").EnumerateArray().Select(t=>t.GetProperty("target").GetInt32()).SequenceEqual(new[]{plan.TargetNumber})||
                !potency.GetProperty("targets").EnumerateArray().Select(t=>t.GetInt32()).SequenceEqual(new[]{plan.TargetNumber}))
                throw new InvalidOperationException("Bunshin numerical snapshot differs from its retained application.");
            var action=metadata(plan.Rule.PetAction);
            var parent=metadata(plan.Rule.ParentAction);
            if(action==null||action.ActionId!=plan.Rule.PetAction||action.AttackType is <1 or >6||parent==null||
                parent.ActionId!=plan.Rule.ParentAction||!float.IsFinite(parent.EffectiveRange)||parent.EffectiveRange<0)
                throw new InvalidOperationException("Bunshin requires explicit pet action and original weapon range metadata.");
            if(!transport.TryRead(plan.Target,out var target,out _)||target==null||!target.Alive||!target.Targetable||
                target.LocalPlayer||target.Hostile==actor.Hostile||System.Numerics.Vector3.Distance(actor.Position,target.Position)>parent.EffectiveRange+actor.HitboxRadius+target.HitboxRadius)
            {CancelledTargets++;return false;}
            var admission=CombatDamageAdmission.Quote(transport,source,plan.Target,plan.Rule.PetAction,CombatDamageCategory.Pet);
            var allowed=admission.Decision.State==CombatDamageAdmissionState.Allowed;
            var hit=allowed?CombatBunshinSettlement.Damage(BunshinProfileId,numeric,hitSettlement!.Timeline!.At(input.SnapshotTime).Attributes,
                input,hitSettlement.BunshinRoll!(),MedicineAt(input),primaryPercent):null;
            var effects=hit==null?CombatBlockedDamage.Effects(admission).ToArray():
                new[]{WithHitFlags(ActionEffectEntry.Damage(target.PracticeProtected?0:hit.Amount,action.AttackType),hit),ActionEffectEntry.ActionMarker(plan.Rule.PetAction)};
            // Owner emission is an explicit reference path; an independent rendered Bunshin pawn is not certified.
            started=true;
            sequence=transport.Emit(source,new(plan.Rule.PetAction,ActionType.Action,0,checked((ushort)plan.Rule.PetAction),0,0,actor.Rotation,actor.Position,
                AnimationTarget:new GameObjectId{Id=plan.Target.GameObjectId},Targets:[new(new GameObjectId{Id=plan.Target.GameObjectId},effects)],SourceSequence:0));
            if(sequence==0||plan.Retired||!transport.TryRead(source,out var currentOwner,out _)||currentOwner is not{Alive:true}||
                !transport.TryRead(plan.Target,out var before,out _)||before is not{Alive:true,Targetable:true}||before.Health!=target.Health||
                !CombatDamageAdmission.Current(transport,admission))throw new InvalidOperationException("Bunshin target or admission changed during response emission.");
            var delta=allowed?CombatDamageAdmission.Apply(transport,admission,hit!.Amount,plan.Execution):0;
            var expected=!allowed||target.PracticeProtected?0:Math.Min(hit!.Amount,target.Health);
            var health=target.Health-expected;
            if(delta!=expected||!transport.TryRead(plan.Target,out var after,out _)||after?.Health!=health)
                throw new InvalidOperationException("Bunshin HP application differs from its bounded delta.");
            transport.Confirm(plan.Target,sequence,0,health);
            if(!transport.TryRead(plan.Target,out after,out _)||after?.Health!=health)
                throw new InvalidOperationException("Bunshin HP confirmation was not readable.");
            var confirmation=dispatch(new{op="confirmedBunshin",id,profile=BunshinProfileId,origin,instance="bunshin:"+origin,target=plan.TargetNumber,
                snapshotTime=input.SnapshotTime,applicationTime=input.ApplicationTime,receipt=plan.Execution.ToString("N"),landed=allowed});
            ReadState(confirmation.GetProperty("state"));
            if(!allowed){ReportBlockedDamage(admission,plan.Execution,sequence,target.Health);return false;}
            var receipt=new CombatResolutionResult(plan.Execution,"applied","Independent Bunshin reference hit; owner emitter, rendered pawn unvalidated.",hit!.Amount,delta,
                target.Health,health,sequence,true,ActionId:plan.Rule.PetAction,SourceEntityId:source.EntityId,TargetEntityId:plan.Target.EntityId,NativeEmitterEntityId:source.EntityId);
            completed(WithHitEvidence(receipt,hit,false));
            return true;
        }
        catch(Exception error)
        {
            completed(new(plan.Execution,started?"partial":"failed","Bunshin stopped without replay: "+error.Message,GlobalSequence:sequence,
                ResponseEmissionStarted:started,FormulaRevision:CombatBunshinSettlement.Revision,ActionId:plan.Rule.PetAction,SourceEntityId:source.EntityId,TargetEntityId:plan.Target.EntityId));
            throw;
        }
        finally
        {
            plan.Retired=true;
            ((ICombatSourceLifeObserver)transport).UnregisterSourceLifeObserver(plan.Target,plan);
        }
    }
}
