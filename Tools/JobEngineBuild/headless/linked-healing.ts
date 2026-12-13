import profile from "../../../Sources/Combat/Rules/cn-2026.10.06/linked-healing.json";
import { Modifiers } from "../../../Sources/Combat/External/xivintheshell/src/Game/Potency";
import { getSkill } from "../../../Sources/Combat/External/xivintheshell/src/Game/Skills";
export function linkedHealingCatalog(){return profile;}
function rule(s:any){return s.ownedFriendlyLinks?profile.Rules.find(r=>r.Job===s.game.job):undefined;}
function removeAggregate(p:any,r:any){const mods=p.getDisplayedModifiers();const identity=(Modifiers as any)[r.SnapshotFilter].source;for(let i=mods.length-1;i>=0;i--)if(mods[i].source===identity)mods.splice(i,1);}
export function snapshotLinkedHealing(s:any,node:any){
 const r=rule(s);if(!r)return;
 const p=node.getInitialHealingPotency();if(p)removeAggregate(p,r);
 for(const ps of node.getAllHotPotencies().values())for(const hot of ps)removeAggregate(hot,r);
}
export function linkedHealingApplication(s:any,p:any,kind:string){
 const r=rule(s);if(!r||kind!=="healing"||p.nativeOverTime||p.nativePetCommand||p.nativeGround||p.nativeConditional)return null;
 const node=s.nodes.get(p.nativeOrigin);if(!node||node.nativeCancelled||p!==node.getInitialHealingPotency())return null;
 const skill=getSkill(s.game.job,node.info.skillName);if(skill.kind!=="spell"||skill.aoeHeal||p.targetCount!==1||skill.healingPotencyFn(s.game)<=0)return null;
 const link=s.friendlyLinks?.get(r.Resource);if(!link||!s.game.hasResourceAvailable(r.Resource))return null;
 const payload={profile:profile.Profile,resource:r.Resource,instance:link.instance,grant:link.originSequence,origin:p.nativeOrigin,actionId:r.LinkActionId,triggerAction:node.info.skillName,time:p.applicationTime};
 s.linkedHealingApplications??=new Map();s.linkedHealingApplications.set(p.nativeOrigin,payload);return payload;
}
export function confirmedLinkedHealing(s:any,request:any){
 const r=rule(s),event=s.linkedHealingApplications?.get(request.origin);
 if(!r||!event||request.profile!==profile.Profile||request.instance!==event.instance||request.grant!==event.grant||request.time!==event.time||typeof request.target!=="string"||!request.target||typeof request.receipt!=="string"||!request.receipt||!Number.isInteger(request.nominal)||request.nominal<0||request.nominal>0xFFFFFF||!Number.isInteger(request.effective)||request.effective<0||request.effective>request.nominal)throw Error("Linked recovery lost its confirmed original direct spell receipt");
 const fingerprint=JSON.stringify([request.instance,request.target,request.receipt,request.nominal,request.effective]);
 if(event.receipt){if(event.receipt!==fingerprint)throw Error("Linked recovery primary receipt changed");return {...event.result,duplicate:true};}
 event.receipt=fingerprint;event.result={supported:true,amount:Math.floor(request.nominal*r.Percent/100),reason:profile.Calibration};return event.result;
}
