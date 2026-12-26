#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

public interface ICombatDsrShakeTransport
{
    CombatNativePercentBarrierPlan? PrepareDsrShake(CombatActorToken source,CombatActorToken target,string profile,int level,int percent,double remaining,Guid execution,out string reason);
}
public interface ICombatPercentBarrierTransport
{
    CombatNativePercentBarrierPlan? PreparePercentBarrier(CombatActorToken source,CombatActorToken target,uint job,uint action,
        int level,double remaining,out string reason,Guid? executionId=null);
    CombatPercentBarrierCommit CommitPercentBarrier(CombatNativePercentBarrierPlan plan,CombatResolutionResult release);
}
public sealed class CombatNativePercentBarrierPlan
{
    internal CombatNativePercentBarrierPlan(CombatActorToken source,CombatActorToken target,CombatPercentBarrierRule rule,
        Guid execution,uint maximum,uint amount,double expires,CombatOwnedShieldPlan census)
    {Source=source;Target=target;Rule=rule;Execution=execution;Maximum=maximum;Amount=amount;Expires=expires;Census=census;}
    internal CombatActorToken Source {get;}
    internal CombatActorToken Target {get;}
    internal CombatPercentBarrierRule Rule {get;}
    internal bool UsesCasterMaximum => ReferenceEquals(Rule, CombatShieldDefinitions.DivineVeilRule);
    internal uint Maximum {get;}
    internal double Expires {get;}
    internal CombatOwnedShieldPlan Census {get;}
    public Guid Execution {get;}
    public ushort StatusId=>Rule.Status;
    public uint Amount {get; private set;}
    internal void SetPercent(int percent)
    {
        if(percent is <=0 or >100)throw new ArgumentOutOfRangeException(nameof(percent));
        Amount=checked((uint)((ulong)Maximum*(uint)percent/100));
        if(Amount==0)throw new InvalidOperationException("The absolute barrier amount is zero.");
    }
}
public sealed record CombatPercentBarrierCommit(string State,uint Amount,string Reason);

public sealed partial class OwnedWorldCombatTransport:ICombatPercentBarrierTransport,ICombatDsrShakeTransport
{
    private readonly HashSet<CombatNativePercentBarrierPlan> percentBarrierPlans=[];
    private readonly Dictionary<CombatNativePercentBarrierPlan,CombatPercentBarrierCommit> percentBarrierResults=[];
    public CombatNativePercentBarrierPlan? PreparePercentBarrier(CombatActorToken source,CombatActorToken target,uint job,uint action,
        int level,double remaining,out string reason,Guid? executionId=null)
    {
        if(CombatPercentBarrierRules.Embedded.Find(job,action,level)?.Conversion!=null)
        {reason="This barrier requires a confirmed conversion of its source-owned original shield.";return null;}
        if (!ShieldReady(out reason)) return null;
        var current = job == 25 && action == 157 && level == 90 && source == target &&
            shieldOwners.TryGetValue(target, out var shields) && shields is [{ SelectedDsrShake: true, Key.StatusId: 1457 }]
            ? ExactShieldHp(target) : 0u;
        if (UsesLevel90Rules && level == 90 && job == 32 && action == 7393 && source == target &&
            shieldOwners.TryGetValue(target, out var pending) &&
            ReviewedDsrHealerShields(pending, exactShields.Snapshot(ShieldActor(target))))
            current = ExactShieldHp(target);
        if (UsesPartyBarrierOrder100 && level == 100 && (job, action) is (32, 7393) or (30, 2241) or (39, 24404) or (38, 25789) &&
            CombatPercentBarrierRules.Embedded.Find(job, action, level) is { } rule &&
            shieldOwners.TryGetValue(target, out var existing) &&
            (CombatPartyBarrierOrder100.Find(existing.Select(s => s.Key.StatusId).Append((uint)rule.Status).ToArray()) != null ||
             rule.Status == 2697 && CombatPartyBarrierOrder100.HasScholarPartyOrder(existing.Select(s => s.Key.StatusId).Append((uint)rule.Status).ToArray())))
            current = ExactShieldHp(target);
        return PreparePercentBarrierCore(source,target,job,action,level,remaining,current,out reason,executionId);
    }
    public CombatNativePercentBarrierPlan? PrepareDsrShake(CombatActorToken source,CombatActorToken target,string profile,int level,int percent,double remaining,Guid execution,out string reason)
    {
        reason="Selected WAR90 original Shake contract required.";
        if(profile!=CombatShieldDefinitions.DsrShakeProfile||level!=90||percent is not(15 or 17 or 19 or 21))return null;
        if(!ShieldReady(out reason))return null;
        var plan=PreparePercentBarrierCore(source,target,21,7388,level,remaining,ExactShieldHp(target),out reason,execution,CombatShieldDefinitions.DsrShakeRule);
        plan?.SetPercent(percent);return plan;
    }
    internal CombatNativePercentBarrierPlan? PrepareDivineVeil90(CombatActorToken source, CombatActorToken target,
        Guid execution, out string reason)
    {
        reason = "Divine Veil requires an owned level 90 party.";
        if (!UsesLevel90Rules || !ShieldReady(out reason)) return null;
        return PreparePercentBarrierCore(source, target, 19, 3540, 90, 30, ExactShieldHp(target),
            out reason, execution, CombatShieldDefinitions.DivineVeilRule);
    }
    private CombatNativePercentBarrierPlan? PreparePercentBarrierCore(CombatActorToken source,CombatActorToken target,uint job,uint action,
        int level,double remaining,uint expectedShield,out string reason,Guid? executionId,CombatPercentBarrierRule? selectedRule=null)
    {
        reason="A reviewed source-confirmed percent barrier with a compatible native shield census is required.";
        var rule=selectedRule??CombatPercentBarrierRules.Embedded.Find(job,action,level);
        if(rule==null||!double.IsFinite(remaining)||remaining<=0||remaining>rule.MaximumDuration+.001||
            executionId==Guid.Empty||!ShieldReady(out reason)||percentBarrierPlans.Count>=8192||
            !TryRead(source,out var from,out _)||from is not{Alive:true,PartyMember:true}||Get(source).Proxy.ClassJob!=job||
            !TryRead(target,out var to,out _)||to is not{Alive:true,PartyMember:true,MaxHealth:>0}||
            Get(target).Actor is not ISimPartyMember||Get(target).Proxy is not ICombatStatusReadback||
            target!=source&&!rule.PartyTarget)return null;
        if (JobSync.IsSynchronized() && rule.PartyRadius > 0)
        {
            if (shieldOwners.TryGetValue(target, out var tracked) && tracked.Any(layer => layer.Key.StatusId == rule.Status))
            { reason = "The party barrier is already active on this recipient."; return null; }
            expectedShield = ExactShieldHp(target);
        }
        else if(expectedShield==0)expectedShield=TankSupplementBalance(target);
        if(!TryPrepareShield(target,expectedShield,0,null,"",out var census,out reason, reconcileDisplay: JobSync.IsSynchronized()))return null;
        var maximum = ReferenceEquals(rule, CombatShieldDefinitions.DivineVeilRule) ? from.MaxHealth : to.MaxHealth;
        var amount=(uint)((ulong)maximum*(uint)rule.Percent/100);
        if(amount==0){reason="The absolute barrier amount is zero.";return null;}
        if(amount>uint.MaxValue-expectedShield){reason="The combined barrier amount exceeds the exact ledger range.";return null;}
        var plan=new CombatNativePercentBarrierPlan(source,target,rule,executionId??Guid.NewGuid(),maximum,amount,
            world.Events.Elapsed+remaining,census!);
        percentBarrierPlans.Add(plan);reason="Prepared without native writes; source owns duration, MP and cooldown.";return plan;
    }
    public CombatPercentBarrierCommit CommitPercentBarrier(CombatNativePercentBarrierPlan plan,CombatResolutionResult release)
    {
        CombatPercentBarrierCommit Refuse(string reason)=>new("rejected",0,reason);
        if(!ShieldReady(out _)||!percentBarrierPlans.Contains(plan))return Refuse("Foreign or previous-run percent barrier plan.");
        if(percentBarrierResults.TryGetValue(plan,out var retained))return retained;
        if(release.ExecutionId!=plan.Execution||release.ActionId!=plan.Rule.Action||release.SourceEntityId!=plan.Source.EntityId||
            release.TargetEntityId!=plan.Target.EntityId||!release.ResponseEmissionStarted)return Refuse("The receipt does not identify this prepared native barrier release.");
        CombatPercentBarrierCommit Stop(string reason)
        {
            MarkShieldUncertain(plan.Execution,plan.Census);
            var result=new CombatPercentBarrierCommit("uncertain",0,reason+"; issued release cannot be replayed.");
            percentBarrierResults.Add(plan,result);return result;
        }
        if(release.State!="applied"||release.GlobalSequence==0||!ShieldPlanCurrent(plan.Census,out var why))
            return Stop("Native release or the original shield census did not confirm.");
        if(!TryRead(plan.Source,out var source,out _)||source is not{Alive:true}||Get(plan.Source).Proxy.ClassJob!=plan.Rule.Job||
            !TryRead(plan.Target,out var target,out _)||target is not{Alive:true}||
            (plan.UsesCasterMaximum ? source.MaxHealth : target.MaxHealth)!=plan.Maximum||
            target.Health!=release.HealthAfter||world.Events.Elapsed>=plan.Expires)return Stop("The source, target, maximum HP, expiry or confirmed HP changed.");
        if(plan.Amount>uint.MaxValue-plan.Census.TotalBefore)return Stop("The adjusted shield exceeds the exact ledger range.");
        var key=new CombatShieldKey(ShieldActor(plan.Target),plan.Source.InstanceId,plan.StatusId);
        if(!exactShields.Register(key,plan.Amount,world.Events.Elapsed,plan.Expires,CombatShieldReplacement.RejectExisting,
            plan.UsesCasterMaximum ? CombatShieldDefinitions.DivineVeil90 : CombatPercentBarrierRules.CurrentProfile))
            return Stop("The exact ledger rejected registration.");
        try
        {
            var actor=Get(plan.Target).Actor;
            var status=actor.AddStatus(plan.StatusId,(float)(plan.Expires-world.Events.Elapsed),1,true,Get(plan.Source).Actor.GameObjectId);
            if(status==null||status.Slot<0||status.Hidden)throw new InvalidOperationException("Native percent barrier status slot unavailable.");
            var tracked=new ExactShield(plan.Source,plan.Target,plan.Execution,key,status,status.Revision,plan.Expires,
                SelectedDsrShake: ReferenceEquals(plan.Rule, CombatShieldDefinitions.DsrShakeRule));
            if(shieldOwners.TryGetValue(plan.Target,out var existing))existing.Add(tracked);
            else shieldOwners.Add(plan.Target,[tracked]);
            actor.SetExactShieldDisplay(this,()=>ExactShieldHp(plan.Target));actor.RefreshExactShieldDisplay(this);
            if(!Census(plan.Target,shieldOwners[plan.Target],out why))throw new InvalidOperationException(why);
            var result=new CombatPercentBarrierCommit("registered",plan.Amount,"Confirmed release installed an exact native percent barrier; HP floor remains an uncalibrated reference.");
            percentBarrierResults.Add(plan,result);return result;
        }
        catch(Exception error){return Stop(error.Message);}
    }
    internal uint ExactShieldHp(CombatActorToken target, double at = double.NegativeInfinity)
    {
        uint total = 0;
        foreach (var shield in exactShields.Snapshot(ShieldActor(target)))
            if (shield.ExpiresAt > at) total = checked(total + shield.RemainingHp);
        return total;
    }
}
