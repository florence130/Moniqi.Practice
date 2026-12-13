import profile from "../../../Sources/Combat/Rules/cn-2026.10.06/persistent-pets.json";
import { makeResource } from "../../../Sources/Combat/External/xivintheshell/src/Game/Resources";
import { makeSpell } from "../../../Sources/Combat/External/xivintheshell/src/Game/Skills";
import { RESOURCES } from "../../../Sources/Combat/External/xivintheshell/src/Game/Data";
import { controller } from "./controller";
for(const rule of profile.Rules){
    (RESOURCES as any)[rule.Resource]={name:rule.Resource};
    makeResource(rule.Job as any,rule.Resource as any,1,{});
    makeSpell(rule.Job as any,rule.InputKey as any,rule.MinimumLevel,{
        castTime:(g:any)=>g.config.adjustedCastTime(rule.Cast),recastTime:(g:any)=>g.config.adjustedGCD(rule.Recast),manaCost:rule.Mana,
        isInstantFn:(g:any)=>g.hasResourceAvailable("SWIFTCAST"),
        validateAttempt:(g:any)=>controller.session?.ownedPersistentSummons===true&&!rule.InputBlockedResources.some((key:string)=>g.hasResourceAvailable(key)),
        onConfirm:(g:any)=>g.tryConsumeResource("SWIFTCAST"),
        onApplication:(g:any,node:any)=>{
            const session=controller.session;if(!session.ownedPersistentSummons||node.nativeCancelled||node.nativePersistentCancelled)return;
            node.nativePersistentPrevious=session.persistentPet??null;
            const r=g.resources.get(rule.Resource);r.overrideCurrentValue(1);
            session.nativeGrants??=new Map();session.grantRevision??=0;
            const grant={sequence:node.nativeSequence,actionId:rule.InputActionId,revision:++session.grantRevision,partyStatusId:null,partyStacks:1};
            session.nativeGrants.set(rule.Resource+":self",grant);
            session.persistentPet={rule,grant,visible:true};
        }
    });
}
export function cancelPersistentSummon(session:any,node:any){
    const rule=profile.Rules.find(r=>r.Job===session.game.job&&r.InputKey===node.info.skillName);
    if(!session.ownedPersistentSummons||!rule)return;
    node.nativePersistentCancelled=true;
    if(session.persistentPet?.grant.sequence!==node.nativeSequence)return;
    const previous=node.nativePersistentPrevious;
    const resource=session.game.resources.get(rule.Resource);
    session.persistentPet=previous;
    resource.overrideCurrentValue(previous?1:0);
    resource.enabled=previous?.visible??true;
    if(previous)session.nativeGrants.set(rule.Resource+":self",previous.grant);
    else session.nativeGrants.delete(rule.Resource+":self");
}
export function synchronizePersistentPet(session:any){
    const lease=session.persistentPet;if(!lease)return;
    const g=session.game,rule=lease.rule;
    const visible=!rule.SuppressedResources.some((key:string)=>g.hasResourceAvailable(key))&&
        (!rule.SuppressedCooldown||g.cooldowns.get(rule.SuppressedCooldown).stacksAvailable()>0);
    g.resources.get(rule.Resource).enabled=visible;
    if(visible!==lease.visible){
        lease.visible=visible;
        if(visible){lease.grant={...lease.grant,revision:++session.grantRevision};session.nativeGrants.set(rule.Resource+":self",lease.grant);}
    }
}
