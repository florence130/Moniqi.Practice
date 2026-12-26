#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

public interface ICombatHealerBarrierTransport
{
    CombatNativeHealerBarrierPlan? PrepareHealerBarrier(CombatActorToken source,CombatActorToken target,uint job,uint action,int level,
        uint nominalHealing,bool critical,bool emergencyTactics,out string reason,Guid? executionId=null);
    CombatNativeHealerBarrierPlan? PrepareDsrPetBarrierAtApplication(CombatActorToken source,CombatActorToken target,uint nominalHealing,bool critical,double remaining,out string reason,Guid executionId)
    {reason="Selected DSR pet stacking is not supported by this transport.";return null;}
    CombatHealerBarrierCommit CommitHealerBarrier(CombatNativeHealerBarrierPlan plan,CombatResolutionResult healing);
    CombatNativeHealerBarrierPlan? PrepareHealerBarrierAtApplication(CombatActorToken source,CombatActorToken target,uint job,uint action,int level,
        uint nominalHealing,bool critical,bool emergencyTactics,double remaining,out string reason,Guid? executionId=null)
        =>PrepareHealerBarrier(source,target,job,action,level,nominalHealing,critical,emergencyTactics,out reason,executionId);
}

public sealed class CombatNativeHealerBarrierPlan
{
    internal CombatNativeHealerBarrierPlan(CombatActorToken source,CombatActorToken target,CombatHealerBarrierPlan effect,CombatHealerBarrierEffects service)
    {Source=source;Target=target;Effect=effect;Service=service;}
    internal CombatHealerBarrierEffects Service{get;}
    internal CombatActorToken Source {get;}
    internal CombatActorToken Target {get;}
    internal CombatHealerBarrierPlan Effect {get;}
    public CombatHealerBarrierAmount Amount=>Effect.Amount;
    public Guid Execution=>Effect.Execution;
}

public sealed partial class OwnedWorldCombatTransport:ICombatHealerBarrierTransport
{
    private readonly HashSet<CombatActorToken> dsrPetStackTargets=[];
    private CombatHealerBarrierEffects? healerBarrierEffects;
    private CombatHealerBarrierEffects? petHealerBarrierEffects;
    private readonly HashSet<CombatNativeHealerBarrierPlan> nativeBarrierPlans=new();
    private readonly Dictionary<CombatNativeHealerBarrierPlan,CombatHealerBarrierCommit> nativeBarrierResults=new();

    public CombatNativeHealerBarrierPlan? PrepareHealerBarrier(CombatActorToken source,CombatActorToken target,uint job,uint action,
        int level,uint nominalHealing,bool critical,bool emergencyTactics,out string reason,Guid? executionId=null)
        =>PrepareHealingBarrier(source,target,job,action,level,nominalHealing,critical,emergencyTactics,out reason,executionId);
    public CombatNativeHealerBarrierPlan? PrepareHealerBarrierAtApplication(CombatActorToken source,CombatActorToken target,uint job,uint action,int level,
        uint nominalHealing,bool critical,bool emergencyTactics,double remaining,out string reason,Guid? executionId=null)
        =>PrepareHealingBarrier(source,target,job,action,level,nominalHealing,critical,emergencyTactics,out reason,executionId,remainingDuration:remaining);
    public CombatNativeHealerBarrierPlan? PrepareDsrPetBarrierAtApplication(CombatActorToken source,CombatActorToken target,uint nominalHealing,bool critical,double remaining,out string reason,Guid executionId)
        =>PrepareHealingBarrier(source,target,28,16547,90,nominalHealing,critical,false,out reason,executionId,remainingDuration:remaining,stackingProfile:CombatHealerBarrierRules.DsrPetStacking90);
    private CombatNativeHealerBarrierPlan? PrepareHealingBarrier(CombatActorToken source,CombatActorToken target,uint job,uint action,int level,
        uint nominalHealing,bool critical,bool emergencyTactics,out string reason,Guid? executionId,CombatHealerBarrierRules? selectedRules=null,double? remainingDuration=null,string? stackingProfile=null)
    {
        reason="A current owned healer and NPC recipient with a complete native shield census are required.";
        if(!ShieldReady(out reason)||!TryRead(source,out var from,out _)||from is not{Alive:true}||
            !TryRead(target,out var to,out _)||to is not{Alive:true,PartyMember:true}||Get(source).Proxy.ClassJob!=job||
            Get(target).Actor is not ISimPartyMember||Get(target).Proxy is not ICombatStatusReadback||nativeBarrierPlans.Count>=8192)return null;
        shieldOwners.TryGetValue(target,out var tracked);
        if(!Census(target,tracked,out reason, reconcileDisplay: JobSync.IsSynchronized()))return null;
        var rules=selectedRules??CombatHealerBarrierRules.ForAction(job,action);
        var service=rules.Profile==CombatHealerBarrierRules.ComboProfile?comboBarrierEffects!:rules.Profile==CombatHealerBarrierRules.PetProfile?petHealerBarrierEffects!:healerBarrierEffects!;
        var amount=rules.Calculate(rules.Profile,job,action,level,nominalHealing,critical,emergencyTactics);
        if (UsesLevel90Rules && stackingProfile == null && amount != null &&
            tracked?.Any(s => s.Key.StatusId == 1362) == true &&
            tracked.All(s => s.Key.StatusId == 1362 || s.SelectedDsrShake) &&
            CombatHealerBarrierRules.CanStackHealerBarriers(CombatShieldDefinitions.DivineVeil90, amount,
                ShieldActor(source), exactShields.Snapshot(ShieldActor(target))))
            stackingProfile = CombatShieldDefinitions.DivineVeil90;
        // The reviewed Shake/Galvanize pair consumes Shake first in either application order.
        if (UsesLevel90Rules && stackingProfile == null && tracked is [{ SelectedDsrShake: true, Key.StatusId: 1457 }] &&
            amount is { Job: 28, Level: 90, Action: 185 or 186, Barriers: [{ Status: 297 }] })
            stackingProfile = CombatHealerBarrierRules.ShakeGalvanize90;
        if (UsesLevel90Rules && stackingProfile == CombatHealerBarrierRules.DsrPetStacking90 &&
            tracked is [{ SelectedDsrShake: true, Key.StatusId: 1457 }] && amount is { Action: 16547 })
            stackingProfile = CombatHealerBarrierRules.ShakeConsolation90;
        if (stackingProfile == null && amount is { Job: 28, Level: 90, Action: 185 or 186, EmergencyTactics: false } &&
            tracked is [{ SelectedDsrSeraphicVeil: true, Key.StatusId: 1917 } veil] && veil.Source == source)
            stackingProfile = CombatHealerBarrierRules.DsrPetStacking90;
        if (UsesLevel90Rules && stackingProfile == null && source == target && amount is { Job: 37, Action: 16139 } &&
            tracked is [{ SelectedDsrShake: true, Key.StatusId: 1457 }])
            stackingProfile = CombatHealerBarrierRules.DsrShellShake90;
        if (UsesLevel90Rules && stackingProfile == null && amount is { Job: 40, Action: 24310 } &&
            CombatHealerBarrierRules.CanStackHealerBarriers(CombatHealerBarrierRules.DsrHolosBenison90,
                amount, ShieldActor(source), exactShields.Snapshot(ShieldActor(target))))
            stackingProfile = CombatHealerBarrierRules.DsrHolosBenison90;
        if (UsesLevel100Rules && amount != null && CombatHealerBarrierRules.CanStackHealerBarriers(
            CombatHealerBarrierRules.AdloStacking100, amount, ShieldActor(source), exactShields.Snapshot(ShieldActor(target))))
            stackingProfile = CombatHealerBarrierRules.AdloStacking100;
        if (stackingProfile == null && JobSync.IsSynchronized() && amount != null &&
            CombatHealerBarrierRules.CanStackHealerBarriers(CombatHealerShieldPolicy.Profile, amount,
                ShieldActor(source), exactShields.Snapshot(ShieldActor(target))))
            stackingProfile = CombatHealerShieldPolicy.Profile;
        if(amount==null||amount.Barriers.Aggregate(0UL,(sum,b)=>sum+b.Amount)>uint.MaxValue||
            amount.Barriers.Count>0&&exactShields.Snapshot(ShieldActor(target)).Count>0&&
            !CombatHealerBarrierRules.CanStackHealerBarriers(stackingProfile,amount,ShieldActor(source),exactShields.Snapshot(ShieldActor(target))))
        {reason="Unsupported barrier context or an existing shield would require a reviewed replacement rule.";return null;}
        var keys=exactShields.Snapshot(ShieldActor(target)).Select(s=>s.Key).ToArray();
        var effect=service.Prepare(executionId??Guid.NewGuid(),ShieldActor(source),ShieldActor(target),job,action,level,
            nominalHealing,critical,emergencyTactics,world.Events.Elapsed,new(true,keys,"Fresh source-aware native/logical status and exact HUD census"),remainingDuration:remainingDuration,stackingProfile:stackingProfile);
        if(effect==null){reason="Barrier preparation refused without native writes.";return null;}
        var plan=new CombatNativeHealerBarrierPlan(source,target,effect,service);nativeBarrierPlans.Add(plan);
        reason="Prepared; only a matching confirmed healing result can deliver these barriers.";return plan;
    }

    public bool HealerBarrierPlanCurrent(CombatNativeHealerBarrierPlan plan,out string reason)
    {
        reason="Foreign, completed or stale healer barrier plan.";
        if(!ShieldReady(out _)||!nativeBarrierPlans.Contains(plan)||nativeBarrierResults.ContainsKey(plan)||
            !exactShields.IsCurrent(plan.Effect.Census)||!TryRead(plan.Source,out var source,out _)||source is not{Alive:true}||
            Get(plan.Source).Proxy.ClassJob!=plan.Amount.Job||!TryRead(plan.Target,out var target,out _)||target is not{Alive:true})return false;
        shieldOwners.TryGetValue(plan.Target,out var tracked);return Census(plan.Target,tracked,out reason);
    }

    public CombatHealerBarrierCommit CommitHealerBarrier(CombatNativeHealerBarrierPlan plan,CombatResolutionResult healing)
    {
        CombatHealerBarrierCommit Refused(string reason)=>new("rejected",0,Array.Empty<CombatHealerBarrierGrant>(),reason);
        if(!ShieldReady(out var reason)||!nativeBarrierPlans.Contains(plan)||healerBarrierEffects==null)
            return Refused("Foreign or previous-run native barrier plan.");
        if(nativeBarrierResults.TryGetValue(plan,out var retained))return retained;
        CombatHealerBarrierCommit Stop(string message)
        {
            if(healing.ExecutionId!=plan.Execution||healing.ActionId!=plan.Amount.Action||healing.SourceEntityId!=plan.Source.EntityId||
                healing.TargetEntityId!=plan.Target.EntityId||!healing.ResponseEmissionStarted)return Refused(message);
            var stopped=new CombatHealerBarrierCommit("uncertain",0,Array.Empty<CombatHealerBarrierGrant>(),message+"; healing response issued, no replay permitted.");
            exactShields.MarkUncertain(plan.Execution,plan.Effect.Census);nativeBarrierResults.Add(plan,stopped);return stopped;
        }
        if(!TryRead(plan.Source,out var from,out _)||from is not{Alive:true}||Get(plan.Source).Proxy.ClassJob!=plan.Amount.Job||
            !TryRead(plan.Target,out var to,out _)||to is not{Alive:true})return Stop("The healer or recipient is no longer current.");
        shieldOwners.TryGetValue(plan.Target,out var tracked);
        if(!Census(plan.Target,tracked,out reason, reconcileDisplay: JobSync.IsSynchronized()))return Stop(reason);
        if(healing.HealthAfter!=to.Health)return Stop("Healing receipt no longer matches native recipient HP.");
        var result=plan.Service.CommitAfterHealing(plan.Effect,healing,world.Events.Elapsed);
        if(result.State=="rejected")return Stop(result.Reason);
        if(result.State=="registered"&&result.Barriers.Count>0)
        {
            try
            {
                var actor=Get(plan.Target).Actor;
                if(!shieldOwners.TryGetValue(plan.Target,out var statuses))shieldOwners.Add(plan.Target,statuses=new());
                if (plan.Effect.Replaced.Count != 0)
                    RetireReplacedShields(statuses, plan.Effect.Replaced, result.Barriers.Select(g =>
                        new CombatShieldKey(ShieldActor(plan.Target), plan.Source.InstanceId, g.Status)).ToArray());
                var petStack = plan.Effect.StackingProfile is CombatHealerBarrierRules.DsrPetStacking90 or CombatHealerBarrierRules.ShakeConsolation90;
                if (petStack) dsrPetStackTargets.Add(plan.Target);
                actor.SetExactShieldDisplay(this,()=>exactShields.Snapshot(ShieldActor(plan.Target)).Aggregate(0u,(sum,s)=>checked(sum+s.RemainingHp)));
                foreach(var grant in result.Barriers)
                {
                    var status=actor.AddStatus(checked((ushort)grant.Status),(float)grant.Duration,1,true,Get(plan.Source).Actor.GameObjectId);
                    if(status==null||status.Slot<0||status.Hidden)throw new InvalidOperationException("Native barrier status slot unavailable.");
                    statuses.Add(new(plan.Source,plan.Target,plan.Execution,new(ShieldActor(plan.Target),plan.Source.InstanceId,grant.Status),
                        status,status.Revision,world.Events.Elapsed+grant.Duration, DsrCriticalAdlo: UsesLevel90Rules &&
                            plan.Amount is { Job: 28, Action: 185, Level: 90, Critical: true },
                        SelectedDsrSeraphicVeil: grant.Status == 1917 && petStack));
                }
                actor.RefreshExactShieldDisplay(this);
                if(!Census(plan.Target,statuses,out reason))throw new InvalidOperationException(reason);
                result=result with {Reason="Confirmed healing committed source-owned native barrier statuses and exact HUD; shared incoming settlement owns absorption."};
            }
            catch(Exception error)
            {result=result with {State="uncertain",Reason="Native barrier delivery stopped without replay: "+error.Message};}
        }
        if(result.State=="uncertain")exactShields.MarkUncertain(plan.Effect.Execution,plan.Effect.Census);
        nativeBarrierResults.Add(plan,result);return result;
    }

    private static void RetireReplacedShields(List<ExactShield> tracked, IReadOnlyList<CombatShieldKey> replaced,
        IReadOnlyList<CombatShieldKey> incoming)
    {
        if (replaced.Count == 0) return;
        foreach (var old in tracked.Where(s => replaced.Contains(s.Key)).ToArray())
        {
            tracked.Remove(old);
            // Reapply a matching status in its existing slot without an artificial loss event.
            if (!incoming.Contains(old.Key) && old.Status.IsActive && old.Status.Revision == old.StatusRevision)
                old.Status.Despawn();
        }
    }
}
