#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

public sealed record CombatLayeredRecipientModifiers(bool Krasis,bool Autophysis);
public sealed record CombatLayeredBarrierCommit(string State,uint Amount,int Stacks,string Reason);
public sealed class CombatNativeLayeredBarrierPlan
{
    internal CombatNativeLayeredBarrierPlan(CombatActorToken source,CombatActorToken target,CombatLayeredBarrierRule rule,Guid execution,
        uint amount,int stacks,double expires,CombatOwnedShieldPlan census,CombatConfirmedShieldBreak? renewal)
    {Source=source;Target=target;Rule=rule;Execution=execution;Amount=amount;Stacks=stacks;Expires=expires;Census=census;Renewal=renewal;}
    public CombatActorToken Source{get;}public CombatActorToken Target{get;}public Guid Execution{get;}public uint Amount{get;}
    public int Stacks{get;}public ushort StatusId=>Rule.Status;
    internal CombatLayeredBarrierRule Rule{get;}internal double Expires{get;}internal CombatOwnedShieldPlan Census{get;}
    internal CombatConfirmedShieldBreak? Renewal{get;}
}
public interface ICombatLayeredBarrierTransport:ICombatPeriodicTransport
{
    double LayeredWorldTime{get;}
    CombatLayeredRecipientModifiers ReadLayeredModifiers(CombatActorToken target);
    CombatNativeLayeredBarrierPlan? PrepareLayeredBarrier(CombatActorToken source,CombatActorToken target,string job,uint action,int level,
        uint amount,int stacks,double remaining,Guid execution,CombatConfirmedShieldBreak? renewal,out string reason);
    CombatLayeredBarrierCommit CommitLayeredBarrier(CombatNativeLayeredBarrierPlan plan,CombatResolutionResult? release);
    bool LayeredBarrierCurrent(CombatActorToken source,CombatActorToken target,Guid execution,ushort status);
    bool LayeredCounterCurrent(CombatActorToken source,CombatActorToken target,ushort counter,int stacks);
    void RetireLayeredBarrier(CombatActorToken source,CombatActorToken target,Guid execution,ushort status,ushort counter);
}
public sealed partial class OwnedWorldCombatTransport:ICombatLayeredBarrierTransport
{
    private readonly HashSet<CombatNativeLayeredBarrierPlan> layeredPlans=[];
    private readonly Dictionary<CombatNativeLayeredBarrierPlan,CombatLayeredBarrierCommit> layeredResults=[];
    private readonly HashSet<Guid> layeredRenewalReceipts=[];
    private sealed record LayeredCounter(Guid Execution,SimStatus Status);
    private readonly Dictionary<(CombatActorToken Source,CombatActorToken Target,ushort Counter),LayeredCounter> layeredCounters=[];
    public double LayeredWorldTime=>world.Events.Elapsed;
    public CombatLayeredRecipientModifiers ReadLayeredModifiers(CombatActorToken target)
    {
        var binding=Get(target);if(binding.Proxy is not ICombatStatusReadback read)throw new InvalidOperationException("Native healing modifier status readback required.");
        if (JobSync.IsSynchronized()) binding.Actor.FlushPendingStatuses();
        var native=read.ReadCombatStatuses()??throw new InvalidOperationException("Native healing modifier statuses are unavailable.");
        bool Has(ushort id)
        {
            var logical=binding.Actor.ActiveStatuses.Any(s=>s.StatusId==id&&s.IsActive);
            if(logical!=native.Any(s=>s.StatusId==id))throw new InvalidOperationException("Incoming-heal modifier status differs between logical and native recipient.");
            return logical;
        }
        return new(Has(2622),Has(2621));
    }
    public CombatNativeLayeredBarrierPlan? PrepareLayeredBarrier(CombatActorToken source,CombatActorToken target,string job,uint action,int level,
        uint amount,int stacks,double remaining,Guid execution,CombatConfirmedShieldBreak? renewal,out string reason)
    {
        reason="A current owned pure-potency layered barrier and compatible exact shield census are required.";
        var rule=CombatLayeredBarrierRules.Embedded.Find(job,action,level);
        if(rule==null||execution==Guid.Empty||amount==0||stacks is <0 or >5||!double.IsFinite(remaining)||remaining is <=0 or >15.001||
            !ShieldReady(out reason)||layeredPlans.Count>=8192||!TryRead(source,out var from,out _)||from is not{Alive:true,PartyMember:true}||
            Get(source).Proxy.ClassJob!=rule.JobId||!TryRead(target,out var to,out _)||to is not{Alive:true,PartyMember:true}||
            Get(target).Actor is not ISimPartyMember||Get(target).Proxy is not ICombatStatusReadback)return null;
        if(renewal!=null&&(!confirmedShieldReceipts.TryGetValue(renewal.ReceiptId,out var proof)||proof!=renewal||
            renewal.Source!=source||renewal.Target!=target||renewal.StatusId!=rule.Status||layeredRenewalReceipts.Contains(renewal.ReceiptId)))
        {reason="Replenishment requires an unused exact native-confirmed depletion receipt.";return null;}
        // A layer or its replenishment quotes every other shield without spending it.
        if (shieldOwners.TryGetValue(target, out var layers) &&
            layers.Any(s => s.Source == source && s.Key.StatusId == rule.Status))
        { reason = "This source already has an active layer on the recipient."; return null; }
        var balance = JobSync.IsSynchronized() && rule.Status is 2612 or 2613
            ? ExactShieldHp(target) : TankSupplementBalance(target);
        if(amount>uint.MaxValue-balance){reason="The combined barrier amount exceeds the exact ledger range.";return null;}
        if(!TryPrepareShield(target,balance,0,null,"",out var census,out reason, reconcileDisplay: JobSync.IsSynchronized()))return null;
        var expiry=world.Events.Elapsed+remaining;
        if(renewal?.RoomExpiry is { } original)expiry=Math.Min(expiry,original);
        var plan=new CombatNativeLayeredBarrierPlan(source,target,rule,execution,amount,stacks,expiry,census!,renewal);
        layeredPlans.Add(plan);return plan;
    }
    public CombatLayeredBarrierCommit CommitLayeredBarrier(CombatNativeLayeredBarrierPlan plan,CombatResolutionResult? release)
    {
        CombatLayeredBarrierCommit Refuse(string reason)=>new("rejected",0,plan.Stacks,reason);
        if(!ShieldReady(out _)||!layeredPlans.Contains(plan))return Refuse("Foreign or previous-run layered plan.");
        if(layeredResults.TryGetValue(plan,out var old))return old;
        if(plan.Renewal==null&&(release==null||release.ExecutionId!=plan.Execution||release.ActionId!=plan.Rule.ActionId||
            release.SourceEntityId!=plan.Source.EntityId||release.TargetEntityId!=plan.Target.EntityId||release.State!="applied"||
            !release.ResponseEmissionStarted||release.GlobalSequence==0||release.HealthAfter!=release.HealthBefore))return Refuse("Initial layer requires its matching unchanged-HP native release.");
        CombatLayeredBarrierCommit Stop(string reason)
        {
            MarkShieldUncertain(plan.Execution,plan.Census);var stopped=new CombatLayeredBarrierCommit("uncertain",0,plan.Stacks,reason);
            layeredResults.Add(plan,stopped);return stopped;
        }
        if(!ShieldPlanCurrent(plan.Census,out var why)||!TryRead(plan.Source,out var from,out _)||from is not{Alive:true}||
            !TryRead(plan.Target,out var to,out _)||to is not{Alive:true}||world.Events.Elapsed>=plan.Expires||
            plan.Renewal==null&&to.Health!=release!.HealthAfter)return Stop("Layered native source, target, original lifetime or census changed.");
        if(plan.Renewal!=null&&!layeredRenewalReceipts.Add(plan.Renewal.ReceiptId))return Refuse("Native depletion receipt already consumed.");
        var key=new CombatShieldKey(ShieldActor(plan.Target),plan.Source.InstanceId,plan.Rule.Status);
        if(!exactShields.Register(key,plan.Amount,world.Events.Elapsed,plan.Expires,CombatShieldReplacement.RejectExisting,CombatLayeredBarrierRules.Profile))return Stop("Exact ledger refused layer registration.");
        try
        {
            var actor=Get(plan.Target).Actor;var source=Get(plan.Source).Actor.GameObjectId;var duration=(float)(plan.Expires-world.Events.Elapsed);
            var status=actor.AddStatus(plan.Rule.Status,duration,1,true,source);
            if(status==null||status.Slot<0||status.Hidden)throw new InvalidOperationException("Layered barrier native status slot unavailable.");
            var tracked=new ExactShield(plan.Source,plan.Target,plan.Execution,key,status,status.Revision,plan.Expires);
            if(!shieldOwners.TryGetValue(plan.Target,out var layers))shieldOwners.Add(plan.Target,layers=[]);
            layers.Add(tracked);
            var counterKey=(plan.Source,plan.Target,plan.Rule.CounterStatus);
            if(layeredCounters.Remove(counterKey,out var previous)&&previous.Status.IsActive)previous.Status.Despawn();
            if(plan.Stacks>0)
            {
                var counter=actor.AddStatus(plan.Rule.CounterStatus,duration,plan.Stacks,true,source);
                if(counter==null||counter.Slot<0||counter.Hidden)throw new InvalidOperationException("Layered reserve status slot unavailable.");
                layeredCounters.Add(counterKey,new(plan.Execution,counter));
            }
            actor.SetExactShieldDisplay(this,()=>ExactShieldHp(plan.Target));actor.RefreshExactShieldDisplay(this);
            if(!Census(plan.Target,layers,out why)||!LayeredCounterCurrent(plan.Source,plan.Target,plan.Rule.CounterStatus,plan.Stacks))
                throw new InvalidOperationException("Layer/counter native readback did not match the exact source grant: "+why);
            var result=new CombatLayeredBarrierCommit("registered",plan.Amount,plan.Stacks,"Exact source layer registered; original source timer owns its remaining duration.");
            layeredResults.Add(plan,result);return result;
        }
        catch(Exception error){return Stop(error.Message);}
    }
    public bool LayeredBarrierCurrent(CombatActorToken source,CombatActorToken target,Guid execution,ushort status)
        =>ShieldReady(out _)&&shieldOwners.TryGetValue(target,out var rows)&&rows.Any(s=>s.Source==source&&s.OriginalBarrierExecution==execution&&s.Key.StatusId==status&&s.Status.IsActive)&&Census(target,rows,out _);
    public bool LayeredCounterCurrent(CombatActorToken source,CombatActorToken target,ushort counter,int stacks)
    {
        if(!TryRead(target,out _,out _)||Get(target).Proxy is not ICombatStatusReadback read||read.ReadCombatStatuses() is not{} statuses)return false;
        var actual=statuses.Where(s=>s.StatusId==counter&&s.SourceEntityId==source.EntityId).ToArray();
        return stacks==0?actual.Length==0:layeredCounters.TryGetValue((source,target,counter),out var tracked)&&tracked.Status.IsActive&&tracked.Status.Stacks==stacks&&actual.Length==1&&actual[0].Param==stacks;
    }
    public void RetireLayeredBarrier(CombatActorToken source,CombatActorToken target,Guid execution,ushort status,ushort counter)
    {
        if(shieldOwners.TryGetValue(target,out var rows))
        {
            foreach(var old in rows.Where(s=>s.Source==source&&s.OriginalBarrierExecution==execution&&s.Key.StatusId==status).ToArray())
            {exactShields.Dispel(old.Key);old.Status.Despawn();rows.Remove(old);}
            if(rows.Count==0)shieldOwners.Remove(target);
            if(TryRead(target,out _,out _))Get(target).Actor.RefreshExactShieldDisplay(this);
        }
        if(layeredCounters.TryGetValue((source,target,counter),out var reserve)&&reserve.Execution==execution)
        {layeredCounters.Remove((source,target,counter));if(reserve.Status.IsActive)reserve.Status.Despawn();}
    }
    private void ClearLayeredBarrierPlans()
    {
        foreach(var status in layeredCounters.Values)if(status.Status.IsActive)status.Status.Despawn();
        layeredCounters.Clear();layeredPlans.Clear();layeredResults.Clear();layeredRenewalReceipts.Clear();
    }
}
