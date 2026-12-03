#nullable enable
using System.Linq;
using System;
using System.Collections.Generic;
using AnoMech.Core.Combat;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    public CombatJobModelAction? PlayerSupportProbeAction(uint actionId,bool selfTarget=true)
    {
        if(!OwnsJobState||playerModel is not{Faulted:false}||playerModelFailure!=null||
            ConfirmedPracticeProfile?.JobId!=playerModelJob||playerModelActor?.Proxy is not{Exists:true})return null;
        var job=CombatJobCatalog.Find(playerModelJob)?.Key;
        return job==null?null:SelectSupportProbeAction(playerModel.Actions(),ModelActionMetadata,job,actionId,ConfirmedPracticeProfile?.Level??0,selfTarget);
    }
    internal static CombatJobModelAction? SelectSupportProbeAction(IReadOnlyList<CombatJobModelAction> actions,
        Func<uint,CombatJobActionMetadata?> metadata,string job,uint actionId,int level,bool selfTarget=true)
    {
        var action=actions.SingleOrDefault(a=>a.ActionId==actionId);
        if(action is not{Ready:true,ComboReady:true,DamagePotency:0}||action.Kind is not("ability" or "spell")||
            !action.HotbarEntry&&!actions.Any(slot=>slot.HotbarEntry&&(slot.ResolvedKey==action.Key||slot.LevelResolvedKey==action.Key))||
            metadata(actionId) is not{HasTargetPermissions:true} native||!(selfTarget?native.CanTargetSelf:native.CanTargetParty))return null;
        var percent=CombatJobCatalog.Jobs.FirstOrDefault(identity=>identity.Key==job) is{} identity&&
            CombatPercentBarrierRules.Embedded.Find(identity.JobId,actionId,level)!=null;
        var mitigation=selfTarget&&CombatPartyMitigationRules.Embedded.Rules.Any(rule=>rule.Job==job&&rule.ActionId==actionId&&level>=rule.UnlockLevel);
        var resource=selfTarget&&native.Range==0&&!native.CanTargetHostile&&action.GrantedResource!=null;
        var vital=action.VitalState&&CombatMaxHealthRules.Embedded.Find(job,actionId,level) is{} vitalRule&&(!vitalRule.SelfOnly||selfTarget);
        var deathProtection=action.DeathProtection&&selfTarget&&CombatDeathProtectionRule.Find(job,actionId,level)!=null;
        var resurrection=action.Resurrection&&!selfTarget&&CombatResurrectionRules.Embedded.Find(job,actionId,level) is{} raiseRule&&native.DeadTargetBehaviour==raiseRule.DeadTargetBehaviour;
        var command=CombatPetCommandRules.Embedded.FindAction(job,actionId,level);
        var pet=action.PetCommandEffectActionId!=0&&command!=null&&
            (command.InputTarget=="selected"||command.InputTarget=="self"&&selfTarget&&native.Range==0)||
            selfTarget&&native.Range==0&&(CombatPersistentPetRules.Embedded.Find(job,actionId,level)!=null||
                CombatPersistentPetRules.Embedded.FindTemporary(job,actionId,level)!=null);
        return HasRecoveryPayload(action)||action.HitRecovery||action.FriendlyLink||action.LayeredBarrier||action.AbsoluteHealing||percent||mitigation||pet||resource||vital||deathProtection||resurrection||CombatConditionalHealingRules.Embedded.Find(job,actionId,level)!=null?action:null;
    }
}
