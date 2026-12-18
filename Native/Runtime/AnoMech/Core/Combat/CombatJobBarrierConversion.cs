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
    private void ApplyPercentBarrierConversion(string origin,CombatPercentBarrierRule rule,JsonElement resource)
    {
        var issued=false;uint response=0;var execution=Guid.NewGuid();
        try
        {
            if(transport is not ICombatPercentBarrierConversionTransport converter||rule.Conversion is not{} conversion||
                !transport.TryRead(source,out var actor,out _)||actor is not{Alive:true})
                throw new InvalidOperationException("The source-owned barrier conversion transport is unavailable.");
            var recipients=friendlyParty.Prepend(source).Distinct().Where(token=>transport.TryRead(token,out var member,out _)&&
                member is{Alive:true,PartyMember:true,Hostile:false}&&System.Numerics.Vector3.Distance(actor.Position,member.Position)<=conversion.Radius).ToArray();
            var remaining=resource.GetProperty("remaining").GetDouble();
            var plan=converter.PreparePercentBarrierConversion(source,recipients,rule.Job,rule.Action,profile.Level,remaining,out var reason);
            if(plan==null)throw new InvalidOperationException(reason);
            if(!sourceShields.TryGetValue((plan.ConsumedExecution,source,plan.ConsumedStatus),out var original))
                throw new InvalidOperationException("The converted native shield has no matching source-model registration.");
            var targets=plan.Barriers.Select(barrier=>
            {
                if(!transport.TryRead(barrier.Target,out var target,out _)||target is not{Alive:true})throw new InvalidOperationException("A frozen conversion target departed.");
                return target;
            }).ToArray();
            var native=localPlayer&&nativeSequences.TryGetValue(origin,out var request)?request:(ushort)0;
            issued=true;
            response=EmitInputEffect(origin, source,new(rule.Action,ActionType.Action,0,(ushort)rule.Action,0,0,actor.Rotation,actor.Position,
                AnimationTarget:new GameObjectId{Id=source.GameObjectId},Targets:targets.Select(target=>new ActionEffectTarget(new GameObjectId{Id=target.Token.GameObjectId},
                    [ActionEffectEntry.ActionMarker(rule.Action)])).ToArray(),SourceSequence:native));
            if(response==0)throw new InvalidOperationException("The source conversion response was not emitted.");
            releasedSequences.Add(origin);var receipts=new List<CombatResolutionResult>();
            for(byte index=0;index<targets.Length;index++)
            {
                var target=targets[index];transport.Confirm(target.Token,response,index,target.Health);
                if(!transport.TryRead(target.Token,out var after,out _)||after?.Health!=target.Health)
                    throw new InvalidOperationException("The conversion recipient HP confirmation did not read back.");
                receipts.Add(new(plan.Barriers[index].Execution,"applied","Source conversion confirmed with unchanged recipient HP.",
                    HealthBefore:target.Health,HealthAfter:target.Health,GlobalSequence:response,ResponseEmissionStarted:true,FormulaRevision:Revision,
                    ActionId:rule.Action,SourceEntityId:source.EntityId,TargetEntityId:target.Token.EntityId));
            }
            var committed=converter.CommitPercentBarrierConversion(plan,receipts);BarrierReason=committed.Reason;
            if(committed.State!="registered")throw new InvalidOperationException(committed.Reason);
            var retired=dispatch(new{op="retireConfirmedShield",id,instance=original.Instance,target=source.InstanceId.ToString("N"),statusId=plan.ConsumedStatus,conversionOrigin=origin});
            if(!retired.GetProperty("retired").GetBoolean())throw new InvalidOperationException("The consumed shield did not retire from its source model.");
            sourceShields.Remove((plan.ConsumedExecution,source,plan.ConsumedStatus));
            ReadState(retired.GetProperty("state"));ConfirmNativeInput(origin);
            foreach(var barrier in plan.Barriers)
            {
                RegisterSourceShield(barrier.Execution,barrier.Target,barrier.StatusId,barrier.Amount,remaining,origin);
                AppliedBarriers++;AppliedEvents++;
                completed(receipts.Single(receipt=>receipt.TargetEntityId==barrier.Target.EntityId) with{ShieldRemaining=barrier.Amount,Reason=committed.Reason});
            }
        }
        catch(Exception error)
        {
            Faulted=true;Failure=error.Message;BarrierReason=error.Message;
            completed(new(execution,issued?"partial":"failed","Source barrier conversion stopped without rollback or replay: "+error.Message,
                GlobalSequence:response,ResponseEmissionStarted:issued,ActionId:rule.Action,SourceEntityId:source.EntityId));
        }
    }
}
