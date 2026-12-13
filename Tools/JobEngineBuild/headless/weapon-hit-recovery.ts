import rules from "../../../Sources/Combat/Rules/cn-2026.10.06/weapon-hit-recovery.json";
import { Potency,Modifiers } from "../../../Sources/Combat/External/xivintheshell/src/Game/Potency";
import { Aspect } from "../../../Sources/Combat/External/xivintheshell/src/Game/Common";
import { captureReceivedHealing } from "./received-healing";
export function weaponRecoveryCatalog(){return rules;}
export function weaponRecoveryRule(s:any,key:string){return s.ownedWeaponRecovery?rules.Rules.find(r=>r.Job===s.game.job&&r.ActionKey===key&&s.game.config.level>=r.MinimumLevel):undefined;}
export function captureWeaponRecovery(s:any,p:any,kind:string){
 if(!s.ownedWeaponRecovery||kind!=="damage"||p.base<=0||!p.nativeOrigin||p.nativeOverTime||p.nativePetCommand)return null;
 const node=s.nodes.get(p.nativeOrigin),skill=node&&s.game.skillsList.get(node.info.skillName);if(!node||skill.kind!=="weaponskill"||p.sourceSkill!==skill.name)return null;
 const rule=rules.Rules.find(r=>r.Job===s.game.job&&s.game.config.level>=r.MinimumLevel&&s.game.hasResourceAvailable(r.Resource as any));if(!rule)return null;
 const grant=s.nativeGrants?.get(rule.Resource+":self");if(!grant||grant.actionId!==rule.ActionId)return null;
 s.weaponRecoveryEvents??=new Map();s.weaponRecoverySequence??=0;if(s.weaponRecoveryEvents.size>=8192)throw Error("Confirmed weaponskill recovery retention reached");
 const instance="weapon-recovery-"+(++s.weaponRecoverySequence),link=(rule as any).LinkedResource?s.friendlyLinks?.get((rule as any).LinkedResource):undefined;
 const healing:any=new Potency({config:s.game.config,sourceTime:s.game.getDisplayTime(),sourceSkill:p.sourceSkill,aspect:Aspect.Other,basePotency:rule.Potency,snapshotTime:s.game.getDisplayTime(),healTargetCount:1});
 healing.nativeOrigin=p.nativeOrigin;healing.nativeReceivedOwnerOnly=true;captureReceivedHealing(s,healing);
 const event={profile:rules.Profile,instance,origin:p.nativeOrigin,grant:grant.sequence,revision:grant.revision,time:p.applicationTime,resource:rule.Resource,statusId:rule.StatusId,targets:p.getNativeTargetAmounts(true).map((t:any)=>t.target),link:link?{resource:(rule as any).LinkedResource,instance:link.instance,grant:link.originSequence}:null};
 s.weaponRecoveryEvents.set(instance,{...event,rule,healing,forceCritical:rules.ForcedCriticalActions.includes(p.sourceSkill),consumed:new Map()});return event;
}
export function confirmedWeaponRecovery(s:any,request:any){
 const e=s.weaponRecoveryEvents?.get(request.instance);
 if(!e||request.profile!==rules.Profile||request.origin!==e.origin||request.grant!==e.grant||request.time!==e.time||!e.targets.includes(request.target)||!Number.isInteger(request.target)||typeof request.receipt!=="string"||!request.receipt||request.receipt.length>128||request.successfulApplication!==true)throw Error("Weapon recovery needs its exact successful original hostile application receipt");
 const fingerprint=JSON.stringify([request.receipt,request.successfulApplication]);const previous=e.consumed.get(request.target);if(previous){if(previous.fingerprint!==fingerprint)throw Error("Weapon recovery target receipt changed");return {...previous.result,duplicate:true};}
 const critical=e.forceCritical||s.game.triggersEffect(s.game.config.critRate);const normalized=e.healing.getNativeBarrierTargetAmounts([critical])[0].potency;
 const result={supported:true,base:e.rule.Potency,normalized,critical,forcedCritical:e.forceCritical,link:e.link,reason:rules.PairBasis};e.consumed.set(request.target,{fingerprint,result});return result;
}
