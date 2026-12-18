#nullable enable
using System;
using System.Linq;

namespace AnoMech.Core.Combat;

public interface ICombatComboBarrierTransport
{
    CombatNativeHealerBarrierPlan? PrepareComboBarrier(CombatActorToken source,uint action,int level,uint nominalHealing,bool critical,Guid execution,out string reason);
}
public sealed record CombatShieldCopyAssessment(string State,string Reason,Guid? OriginalBarrierExecution,uint? InitialHp,uint? RemainingHp);
public interface ICombatShieldCopyAssessmentTransport
{
    CombatShieldCopyAssessment AssessShieldCopy(CombatActorToken source,CombatActorToken target,uint action,int level);
    CombatShieldCopyAssessment CommitShieldCopy(CombatActorToken source,CombatActorToken target,uint action,int level,Guid original);
}
public sealed partial class OwnedWorldCombatTransport:ICombatComboBarrierTransport,ICombatShieldCopyAssessmentTransport
{
    private CombatHealerBarrierEffects? comboBarrierEffects;
    public CombatNativeHealerBarrierPlan? PrepareComboBarrier(CombatActorToken source,uint action,int level,uint nominalHealing,bool critical,Guid execution,out string reason)
    {
        var rule=CombatComboHealingRules.Embedded.Rules.SingleOrDefault(r=>r.Action==action);
        if(rule==null){reason="No versioned composite barrier action exists.";return null;}
        return PrepareHealingBarrier(source,source,rule.Job,action,level,nominalHealing,critical,false,out reason,execution,CombatHealerBarrierRules.LoadCombo());
    }
    public CombatShieldCopyAssessment AssessShieldCopy(CombatActorToken source,CombatActorToken target,uint action,int level)
    {
        CombatShieldCopyAssessment Refuse(string why)=>new("unsupported",why,null,null,null);
        var rule=CombatComboHealingRules.Embedded.Transfers.SingleOrDefault(r=>r.Action==action&&level>=r.MinimumLevel);
        if(rule==null||!IsFrameworkThread||!ShieldReady(out _)||!TryRead(source,out var from,out _)||from is not{Alive:true,PartyMember:true,Hostile:false}||
            !TryRead(target,out var to,out _)||to is not{Alive:true,PartyMember:true,Hostile:false}||source==target||Get(source).Proxy.ClassJob!=rule.Job)
            return Refuse("Shield copy requires its current owned GNB and a distinct living party recipient.");
        if(!(System.Numerics.Vector3.Distance(from.Position,to.Position)<=rule.Range+from.HitboxRadius+to.HitboxRadius))return Refuse("Shield copy recipient is outside the native action range.");
        shieldOwners.TryGetValue(source,out var ownerShields);shieldOwners.TryGetValue(target,out var targetShields);
        if(!Census(source,ownerShields,out var reason)||!Census(target,targetShields,out reason))return Refuse(reason);
        if(targetShields?.Any(s=>s.Key.StatusId==rule.Status)==true)return Refuse("Existing recipient Brutal Shell is preserved without replacement.");
        var owner=ownerShields?.SingleOrDefault(s=>s.Source==source&&s.Key.StatusId==rule.Status);
        if(owner==null||!HasConfirmedShield(source,source,rule.Status,0))return Refuse("No current native-confirmed source shield instance exists to copy.");
        var remaining=exactShields.Snapshot(ShieldActor(source)).Single(s=>s.Key==owner.Key).RemainingHp;
        var initial=nativeBarrierResults.Where(pair=>pair.Key.Execution==owner.OriginalBarrierExecution&&pair.Key.Target==source&&pair.Value.State=="registered")
            .SelectMany(pair=>pair.Value.Barriers).Where(b=>b.Status==rule.Status).Select(b=>(uint?)b.Amount).SingleOrDefault();
        if(initial==null||remaining>initial.Value)return Refuse("No matching confirmed Brutal Shell amount exists.");
        return new("ready",rule.Reason,owner.OriginalBarrierExecution,initial,remaining);
    }
    public CombatShieldCopyAssessment CommitShieldCopy(CombatActorToken source,CombatActorToken target,uint action,int level,Guid original)
    {
        // Re-read the exact balance after native confirmation. A replacement is a different donor.
        var current=AssessShieldCopy(source,target,action,level);
        if(current.State!="ready")return current;
        if(current.OriginalBarrierExecution!=original || current.RemainingHp is not uint amount || amount==0)
            return current with {State="rejected",Reason="Brutal Shell changed before confirmation."};
        var rule=CombatComboHealingRules.Embedded.Transfers.Single(r=>r.Action==action);
        // A separate execution keeps the copy's break independent of the caster's combo resource.
        if(!RegisterPartyShield(source,[target],rule.Status,amount,world.Events.Elapsed+rule.Duration,Guid.NewGuid(),rule.Reason))
            return current with {State="rejected",Reason="The recipient exact shield ledger declined the copy."};
        return current with {State="registered"};
    }
}
