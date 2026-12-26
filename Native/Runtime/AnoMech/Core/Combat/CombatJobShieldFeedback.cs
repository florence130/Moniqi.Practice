#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private sealed record SourceShield(Guid Execution,CombatActorToken Target,uint Status,string Instance,uint Amount);
    private readonly Dictionary<(Guid Execution,CombatActorToken Target,uint Status),SourceShield> sourceShields=[];
    private readonly Dictionary<Guid,CombatConfirmedShieldBreak> shieldReceipts=[];
    private readonly HashSet<string> shieldHealingOrigins=[];
    public int ConfirmedShieldBreaks{get;private set;}
    public int ShieldResourceCallbacks{get;private set;}
    public string? ShieldFeedbackReason{get;private set;}

    private void RegisterSourceShields(CombatNativeHealerBarrierPlan plan,CombatActorToken target,CombatHealerBarrierCommit result,string? origin)
    {
        if(job!="SGE"||origin==null)return;
        foreach(var shield in result.Barriers)
        {
            if(shield.Status is not (2607 or 2609)&&!CombatHealerBarrierRules.LoadEmbedded().RulesForFeedback(plan.Amount.Job,plan.Amount.Action,shield.Status))continue;
            RegisterSourceShield(plan.Execution,target,shield.Status,shield.Amount,shield.Duration,origin);
        }
    }
    private void RegisterSourceShield(Guid execution,CombatActorToken target,uint status,uint amount,double duration,string origin,string? payloadInstance=null)
    {
            var instance=execution.ToString("N")+":"+target.InstanceId.ToString("N")+":"+status;
            var reply=dispatch(new{op="registerConfirmedShield",id,instance,origin,target=target.InstanceId.ToString("N"),
                statusId=status,self=target==source,amount,duration,payloadInstance,
                replaceEukrasian=CombatHealerShieldPolicy.Eukrasian(status) && transport is OwnedWorldCombatTransport owned && owned.JobSync.IsSynchronized()});
            if(!reply.GetProperty("registered").GetBoolean())throw new InvalidOperationException("A confirmed native barrier was not registered with its source model.");
            sourceShields.Add((execution,target,status),new(execution,target,status,instance,amount));
            ReadState(reply.GetProperty("state"));
    }
    // Party transports deliver these receipts immediately. The local level 90 clock drains its own queue.
    internal static void RouteShieldBreak<T>(Dictionary<T, CombatJobModelBridge> models,
        CombatConfirmedShieldBreak receipt, Action<T, string> report, Func<CombatJobModelBridge, double> eventTime) where T : notnull
    {
        foreach (var (actor, model) in models)
        {
            if (model.SourceActor != receipt.Source || model.Faulted) continue;
            try { model.ObserveShieldBroken(receipt, receipt.StatusId is 2612 or 2613 ? eventTime(model) : null); }
            catch (Exception error) { report(actor, error.Message); }
            return;
        }
    }

    public bool ObserveShieldBroken(CombatConfirmedShieldBreak receipt,double? sourceEventTime=null)
    {
        Guard();
        if(receipt.Source!=source||receipt.ReceiptId==Guid.Empty||receipt.ExecutionId==Guid.Empty||receipt.OriginalBarrierExecution==Guid.Empty||receipt.Absorbed==0)
        {ShieldFeedbackReason="The receipt is not a positive shield break owned by this source model.";return false;}
        if(shieldReceipts.TryGetValue(receipt.ReceiptId,out var prior))
        {
            if(prior!=receipt)throw new InvalidOperationException("A shield break receipt changed its frozen payload.");
            return false;
        }
        if(receipt.StatusId<=ushort.MaxValue&&CombatLayeredBarrierRules.Embedded.IsShield((ushort)receipt.StatusId))return ObserveLayeredBreak(receipt,sourceEventTime);
        if(!sourceShields.TryGetValue((receipt.OriginalBarrierExecution,receipt.Target,receipt.StatusId),out var shield)||receipt.Absorbed>shield.Amount)
        {ShieldFeedbackReason="No matching source-owned per-target native shield registration exists.";return false;}
        if(shieldReceipts.Count>=16384)throw new InvalidOperationException("Source native shield receipt capacity reached.");
        shieldReceipts.Add(receipt.ReceiptId,receipt);
        try
        {
            var effect=CombatPercentBarrierRules.Embedded.Rules.FirstOrDefault(rule=>rule.Status==receipt.StatusId)?.BreakHealing;
            var healingTargets=ImmutableArray<CombatActorToken>.Empty;
            if(effect!=null&&profile.Level>=effect.MinimumLevel&&receipt.Target==source&&transport.TryRead(source,out var actor,out _)&&actor is{Alive:true})
            {
                healingTargets=friendlyParty.Where(token=>transport.TryRead(token,out var target,out _)&&target is{Alive:true,PartyMember:true}&&
                    !target.Hostile&&System.Numerics.Vector3.Distance(actor.Position,target.Position)<=effect.Radius).ToImmutableArray();
                if(!healingTargets.Contains(source))healingTargets=healingTargets.Insert(0,source);
                var origin="shield-break:"+receipt.ReceiptId.ToString("N");
                SetFriendlySequence(origin, healingTargets);
                friendlyEffects[effect.Resource]=healingTargets;confirmedInputs.Add(origin);shieldHealingOrigins.Add(origin);
            }
            var reply=dispatch(new{op="confirmedShieldBreak",id,receipt=receipt.ReceiptId.ToString("N"),execution=receipt.ExecutionId.ToString("N"),
                instance=shield.Instance,target=receipt.Target.InstanceId.ToString("N"),statusId=receipt.StatusId,absorbed=receipt.Absorbed,healTargetCount=healingTargets.Length});
            ConfirmedShieldBreaks++;
            var triggered=reply.GetProperty("triggered").GetBoolean();
            if(triggered)ShieldResourceCallbacks++;
            ReadState(reply.GetProperty("state"));
            ShieldFeedbackReason=triggered?"Confirmed native depletion invoked the original source POP resource callback.":"The confirmed shield instance retired without a resource-granting condition.";
            return triggered;
        }
        catch(Exception error){Faulted=true;Failure=error.Message;throw;}
    }
    private bool CancelUnavailableShieldHealing(System.Text.Json.JsonElement emitted)
    {
        if(Origin(emitted) is not{} origin||!shieldHealingOrigins.Contains(origin)||
            transport.TryRead(source,out var actor,out _)&&actor is{Alive:true})return false;
        CancelledTargets+=friendlySequences[origin].Length;
        completed(new(Guid.NewGuid(),"cancelled","The confirmed shield healing source is no longer alive or owned; its pending periodic result was cancelled.",
            FormulaRevision:Revision,SourceEntityId:source.EntityId));
        return true;
    }
}
