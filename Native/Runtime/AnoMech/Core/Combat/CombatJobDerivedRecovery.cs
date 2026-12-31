#nullable enable
using System;
using System.Text.Json;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    public string? DependentRecoveryReason{get;private set;}
    public int AppliedDependentRecoveries{get;private set;}
    private bool ApplyDerivedSelfRecovery(CombatResolutionResult parent,uint amount,ICombatPeriodicTransport presentation,string calibration,string reason)
        =>ApplyDerivedRecovery(parent,source,amount,presentation,calibration,reason);
    private bool ApplyDerivedRecovery(CombatResolutionResult parent,CombatActorToken recipient,uint amount,ICombatPeriodicTransport presentation,string calibration,string reason)
    {
        if(amount==0||!transport.TryRead(recipient,out var owner,out _)||owner is not{Alive:true,Hostile:false})return false;
        if(amount>0xFFFFFF||parent.State!="applied"||parent.GlobalSequence==0||parent.SourceEntityId!=source.EntityId)
            throw new InvalidOperationException("Derived recovery requires its actual bounded native parent receipt.");
        return ApplyRecoveryAmount(owner,amount,presentation,calibration,reason,parent.ActionId,parent.ExecutionId,parent.GlobalSequence);
    }
    private bool ApplyRecoveryAmount(CombatActorState owner,uint amount,ICombatPeriodicTransport presentation,
        string calibration,string reason,uint action,Guid? parentExecution=null,uint parentSequence=0)
    {
        var recipient=owner.Token;
        var expected=Math.Min(amount,owner.MaxHealth-owner.Health);var after=owner.Health+expected;
        var delta=transport.ApplyHealing(recipient,amount);
        if(delta!=expected||!transport.TryRead(recipient,out var applied,out _)||applied?.Health!=after)
            throw new InvalidOperationException("Derived recovery HP application failed its bounded readback.");
        presentation.PresentPeriodicTick(recipient,amount,true);
        if(!transport.TryRead(recipient,out applied,out _)||applied?.Health!=after)
            throw new InvalidOperationException("Derived recovery presentation changed the confirmed HP.");
        var recovery=new CombatResolutionResult(Guid.NewGuid(),"applied",reason,amount,delta,owner.Health,after,0,false,Revision,calibration,false,action,source.EntityId,recipient.EntityId,
            ParentExecutionId:parentExecution,ParentGlobalSequence:parentSequence);
        ConfirmHealingFeedback(recovery,recipient);completed(recovery);
        return true;
    }
    private void ApplyConfirmedHealingDependency(JsonElement potency,CombatResolutionResult receipt,CombatActorToken target)
    {
        if(!potency.TryGetProperty("healingPayload",out var payload)||payload.ValueKind!=JsonValueKind.Object||
            OriginOf(potency) is not{} origin||!healingPayloadInputs.TryGetValue(origin,out var input)||input.Rule.DependentRecovery==null)return;
        if(target!=input.Target||receipt.ActionId!=input.Rule.ActionId||payload.GetProperty("instance").GetString()!=input.Instance||
            payload.GetProperty("kind").GetString()!="direct")throw new InvalidOperationException("Dependent recovery lost its confirmed primary recipient.");
        DependentRecoveryReason="Native dependent recovery transport or neutral receiver context is unavailable.";
        if(transport is not ICombatHitRecoveryTransport native)return;
        if(!native.HasNeutralRecoveryContext(source,0,out var reason)){DependentRecoveryReason=reason;return;}
        var result=dispatch(new{op="confirmedPayloadRecovery",id,profile=CombatHealingPayloadRules.Profile,instance=input.Instance,
            origin,target=target.InstanceId.ToString("N"),receipt=receipt.ExecutionId.ToString("N"),nominal=receipt.NominalAmount,effective=receipt.AppliedDelta});
        DependentRecoveryReason=result.GetProperty("reason").GetString();
        if(!result.GetProperty("supported").GetBoolean()||result.TryGetProperty("duplicate",out var duplicate)&&duplicate.GetBoolean())return;
        if(ApplyDerivedSelfRecovery(receipt,result.GetProperty("amount").GetUInt32(),native,"source-dependent-healing-reference-unvalidated",
            "The confirmed friendly healing produced one source-owned dependent self recovery."))AppliedDependentRecoveries++;
    }
}
