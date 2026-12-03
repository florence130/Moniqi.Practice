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
        if(rule==null||!ShieldReady(out _)||!TryRead(source,out var from,out _)||from is not{Alive:true,PartyMember:true,Hostile:false}||
            !TryRead(target,out var to,out _)||to is not{Alive:true,PartyMember:true,Hostile:false}||source==target||Get(source).Proxy.ClassJob!=rule.Job)
            return Refuse("Shield copy requires its current owned GNB and a distinct living party recipient.");
        if(System.Numerics.Vector3.Distance(from.Position,to.Position)>rule.Range+from.HitboxRadius+to.HitboxRadius)return Refuse("Shield copy recipient is outside the native action range.");
        shieldOwners.TryGetValue(source,out var ownerShields);shieldOwners.TryGetValue(target,out var targetShields);
        if(!Census(source,ownerShields,out var reason)||!Census(target,targetShields,out reason))return Refuse(reason);
        if(targetShields?.Count>0)return Refuse("Existing recipient shields are preserved; unknown replacement or absorption ordering is not inferred.");
        var owner=ownerShields?.SingleOrDefault(s=>s.Source==source&&s.Key.StatusId==rule.Status);
        if(owner==null)return Refuse("No current native-confirmed source shield instance exists to copy.");
        var remaining=exactShields.Snapshot(ShieldActor(source)).Single(s=>s.Key==owner.Key).RemainingHp;
        var initial=nativeBarrierResults.Where(pair=>pair.Key.Execution==owner.OriginalBarrierExecution&&pair.Key.Target==source)
            .SelectMany(pair=>pair.Value.Barriers).Where(b=>b.Status==rule.Status).Select(b=>(uint?)b.Amount).SingleOrDefault();
        return new("unsupported",rule.Reason,owner.OriginalBarrierExecution,initial,remaining);
    }
}
