#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

public sealed record CombatDsrBenisonCommit(string State,uint Amount,string Reason);
public sealed class CombatNativeDsrBenisonPlan
{
    internal CombatNativeDsrBenisonPlan(CombatActorToken source,CombatActorToken target,Guid execution,uint amount,double expires,CombatOwnedShieldPlan census)
    {Source=source;Target=target;Execution=execution;Amount=amount;Expires=expires;Census=census;}
    public CombatActorToken Source{get;}public CombatActorToken Target{get;}public Guid Execution{get;}public uint Amount{get;}
    internal double Expires{get;}internal CombatOwnedShieldPlan Census{get;}
}
public interface ICombatDsrHealerSupportTransport:ICombatLayeredBarrierTransport
{
    CombatNativeDsrBenisonPlan? PrepareDsrBenison(CombatActorToken source,CombatActorToken target,string profile,int level,uint amount,double remaining,Guid execution,out string reason);
    CombatDsrBenisonCommit CommitDsrBenison(CombatNativeDsrBenisonPlan plan,CombatResolutionResult release);
}
public sealed partial class OwnedWorldCombatTransport:ICombatDsrHealerSupportTransport
{
    private readonly HashSet<CombatNativeDsrBenisonPlan> dsrBenisonPlans=[];
    private readonly Dictionary<CombatNativeDsrBenisonPlan,CombatDsrBenisonCommit> dsrBenisonResults=[];
    private long dsrBenisonGeneration=long.MinValue;
    private void PrepareDsrBenisonGeneration()
    {
        if(dsrBenisonGeneration==generation())return;
        dsrBenisonPlans.Clear();dsrBenisonResults.Clear();dsrBenisonGeneration=generation();
    }
    public CombatNativeDsrBenisonPlan? PrepareDsrBenison(CombatActorToken source,CombatActorToken target,string profile,int level,uint amount,double remaining,Guid execution,out string reason)
    {
        PrepareDsrBenisonGeneration();
        reason="Benison requires a current numerical WHM90 source grant and exact owned recipient census.";
        if(profile!=CombatDsrHealerSupportRules.Profile90||level!=90||amount==0||execution==Guid.Empty||
            !double.IsFinite(remaining)||remaining is <=0 or >15.001||!ShieldReady(out reason)||dsrBenisonPlans.Count>=8192||
            !TryRead(source,out var from,out _)||from is not{Alive:true,PartyMember:true,Hostile:false}||Get(source).Proxy.ClassJob!=24||
            !TryRead(target,out var to,out _)||to is not{Alive:true,PartyMember:true,Hostile:false}||Get(target).Actor is not ISimPartyMember||
            Get(target).Proxy is not ICombatStatusReadback)return null;
        var rows=exactShields.Snapshot(ShieldActor(target));
        if(rows.Any(r=>r.Key.StatusId==CombatDsrHealerSupportRules.BenisonStatus))
        {reason="Same-recipient Benison replacement is not established by this contract.";return null;}
        var sum=rows.Aggregate(0UL,(n,r)=>n+r.RemainingHp);
        if(sum>uint.MaxValue||!TryPrepareShield(target,(uint)sum,0,out var census,out reason))return null;
        var plan=new CombatNativeDsrBenisonPlan(source,target,execution,amount,world.Events.Elapsed+remaining,census!);
        dsrBenisonPlans.Add(plan);return plan;
    }
    public CombatDsrBenisonCommit CommitDsrBenison(CombatNativeDsrBenisonPlan plan,CombatResolutionResult release)
    {
        PrepareDsrBenisonGeneration();
        if(!ShieldReady(out _)||!dsrBenisonPlans.Contains(plan))return new("rejected",0,"Foreign or previous-run Benison plan.");
        if(dsrBenisonResults.TryGetValue(plan,out var prior))return prior;
        if(release.ExecutionId!=plan.Execution||release.ActionId!=CombatDsrHealerSupportRules.BenisonAction||release.SourceEntityId!=plan.Source.EntityId||
            release.TargetEntityId!=plan.Target.EntityId||release.State!="applied"||!release.ResponseEmissionStarted||release.GlobalSequence==0||release.HealthBefore!=release.HealthAfter)
            return new("rejected",0,"Benison requires its matching unchanged-HP native action receipt.");
        CombatDsrBenisonCommit Stop(string why)
        {MarkShieldUncertain(plan.Execution,plan.Census);var result=new CombatDsrBenisonCommit("uncertain",0,why);dsrBenisonResults.Add(plan,result);return result;}
        if(!ShieldPlanCurrent(plan.Census,out var reason)||!TryRead(plan.Source,out var source,out _)||source is not{Alive:true}||
            !TryRead(plan.Target,out var target,out _)||target is not{Alive:true}||target.Health!=release.HealthAfter||world.Events.Elapsed>=plan.Expires)
            return Stop("Benison source, target, original timer or native census changed.");
        var key=new CombatShieldKey(ShieldActor(plan.Target),plan.Source.InstanceId,CombatDsrHealerSupportRules.BenisonStatus);
        if(!exactShields.Register(key,plan.Amount,world.Events.Elapsed,plan.Expires,CombatShieldReplacement.RejectExisting,CombatDsrHealerSupportRules.Profile90))
            return Stop("Benison exact shield registration refused.");
        try
        {
            var actor=Get(plan.Target).Actor;
            var status=actor.AddStatus(CombatDsrHealerSupportRules.BenisonStatus,(float)(plan.Expires-world.Events.Elapsed),1,true,Get(plan.Source).Actor.GameObjectId);
            if(status==null||status.Slot<0||status.Hidden)throw new InvalidOperationException("Benison native status slot unavailable.");
            if(!shieldOwners.TryGetValue(plan.Target,out var tracked))shieldOwners.Add(plan.Target,tracked=[]);
            tracked.Add(new(plan.Source,plan.Target,plan.Execution,key,status,status.Revision,plan.Expires));
            actor.SetExactShieldDisplay(this,()=>ExactShieldHp(plan.Target));actor.RefreshExactShieldDisplay(this);
            if(!Census(plan.Target,tracked,out reason))throw new InvalidOperationException("Benison native readback did not match its exact grant: "+reason);
            var result=new CombatDsrBenisonCommit("registered",plan.Amount,"Original 500-potency Benison registered with its original remaining timer.");
            dsrBenisonResults.Add(plan,result);return result;
        }
        catch(Exception error){return Stop(error.Message);}
    }
}
