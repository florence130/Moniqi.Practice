import superbolideRule from "../../../Sources/Combat/Rules/cn-2026.10.06/superbolide.json";
import immuneRule from "../../../Sources/Combat/Rules/cn-2026.10.06/hallowed-ground.json";
import floorRule from "../../../Sources/Combat/Rules/cn-2026.10.06/holmgang.json";
import livingRule from "../../../Sources/Combat/Rules/cn-2026.10.06/death-protection.json";
import { Event, getResourceInfo } from "../../../Sources/Combat/External/xivintheshell/src/Game/Resources";
import { Potency, Modifiers } from "../../../Sources/Combat/External/xivintheshell/src/Game/Potency";
import { Aspect } from "../../../Sources/Combat/External/xivintheshell/src/Game/Common";
import { getAllSkills } from "../../../Sources/Combat/External/xivintheshell/src/Game/Skills";
import { captureReceivedHealing } from "./received-healing";

function ruleFor(s:any):any{return s.game.job===superbolideRule.Job?superbolideRule:s.game.job===floorRule.Job?floorRule:s.game.job===immuneRule.Job?immuneRule:livingRule;}
export function deathRule(s:any,key:string){const rule=ruleFor(s);return s.ownedDeathProtection&&s.game.job===rule.Job&&key===rule.ActionKey&&s.game.config.level>=rule.MinimumLevel?rule:undefined;}
function resources(s:any){const r=ruleFor(s);return [...new Set([r.LivingResource,r.WalkingResource,r.RebirthResource])];}
function clear(s:any,key:string){const r=s.game.resources.get(key);r.removeTimer();r.consume(r.availableAmountIncludingDisabled());}
function timer(s:any,key:string,duration:number,expire:()=>void){
 const r=s.game.resources.get(key);clear(s,key);r.gain(1);
 s.game.resources.addResourceEvent({rscType:key,name:"owned "+key+" expiry",delay:duration,fnOnRsc:(r:any)=>{r.consume(r.availableAmountIncludingDisabled());expire();}});
}
function current(s:any,request:any){const e=s.deathProtection;if(!e||!e.confirmed||e.retired||request.instance!==e.instance||request.revision!==e.revision)throw Error("Death protection receipt lost its exact confirmed instance/revision");return e;}
function remember(s:any,key:string,request:any,store=false){s.deathReceipts??=new Map();const raw=JSON.stringify(request),prior=s.deathReceipts.get(key);if(prior){if(prior!==raw)throw Error("Death protection receipt changed its frozen payload");return false;}if(s.deathReceipts.size>=16384)throw Error("Death protection receipt capacity reached");if(store)s.deathReceipts.set(key,raw);return true;}
function bounded(value:any,positive=false){if(!Number.isInteger(value)||value<0||value>4294967295||positive&&value===0)throw Error("Invalid confirmed HP/damage bounds");return value;}
export function prepareDeathProtection(s:any,node:any){if(deathRule(s,node.info.skillName))node.nativeDeathInstance="death:"+node.nativeSequence;}
export function applyDeathProtection(s:any,node:any,report:(p:any)=>void){const rule=ruleFor(s);
 if(!node.nativeDeathInstance||node.nativeCancelled||node.nativeDeathCancelled)return;
 // GNB queues its zero-delay gain in onConfirm, while onApplication runs synchronously.
 // Follow that event in the same source tick so we observe the original timer exactly once.
 if(rule===superbolideRule && !s.game.resources.get(rule.LivingResource).availableAmount()){
  s.game.addEvent(new Event("confirm Superbolide gain",0,()=>{
   if(node.nativeCancelled||node.nativeDeathCancelled){clear(s,rule.LivingResource);return;}
   recordApplication(s,node,rule,report);
  }));
  return;
 }
 recordApplication(s,node,rule,report);
}
function recordApplication(s:any,node:any,rule:any,report:(p:any)=>void){
 const r=s.game.resources.get(rule.LivingResource);if(!r.pendingChange||r.availableAmount()!==1||r.pendingChange.timeTillEvent<=0)throw Error("Death protection lost its original application/resource timer");
 if(s.deathProtection&&!s.deathProtection.retired&&s.deathProtection.phase!=="finished")throw Error("A previous death protection instance remains owned");
 s.deathProtection={instance:node.nativeDeathInstance,origin:node.nativeSequence,phase:rule.Mode==="immune"?"immune":rule.Mode==="floor"?"floor":"living",revision:1,confirmed:false,retired:false,threshold:0,credited:0,effective:0,expires:s.game.getDisplayTime()+r.pendingChange.timeTillEvent};
 report({skill:rule.ActionKey,actionId:rule.ActionId,originSequence:node.nativeSequence,instance:node.nativeDeathInstance,applicationTime:s.game.getDisplayTime()});
}
export function confirmDeathProtection(s:any,r:any){const e=s.deathProtection;if(!e||e.retired||e.instance!==r.instance||e.origin!==r.origin||!s.sequence.get(r.origin)?.receipt.accepted||!Number.isInteger(r.global)||r.global<=0)throw Error("Death protection needs its actual native-confirmed original input");e.confirmed=true;return {confirmed:true};}
export function deathProtectionState(s:any){const rule=ruleFor(s);const e=s.deathProtection;if(!e)return null;if((e.phase==="living"||e.phase==="floor"||e.phase==="immune")&&e.confirmed&&s.game.resources.get(rule.LivingResource).availableAmount()===0){e.phase="finished";e.revision++;}const resource=(e.phase==="living"||e.phase==="floor"||e.phase==="immune")?rule.LivingResource:e.phase==="walking"?rule.WalkingResource:e.phase==="rebirth"?rule.RebirthResource:null;return {...e,profile:rule.Profile,statusId:(e.phase==="living"||e.phase==="floor"||e.phase==="immune")?rule.LivingStatus:e.phase==="walking"?rule.WalkingStatus:e.phase==="rebirth"?rule.RebirthStatus:0,remaining:resource?Math.max(0,s.game.resources.get(resource).pendingChange?.timeTillEvent??0):0};}
export function previewDeathDamage(s:any,r:any){const rule=ruleFor(s);
 const e=current(s,r),state=deathProtectionState(s)!;const hp=bounded(r.health,true),max=bounded(r.maximum,true),damage=bounded(r.damage);if(hp>max||state.remaining<=0)throw Error("Death protection snapshot is no longer current");
 if(r.applicability!=="eligible"&&r.applicability!=="bypass")throw Error("The attack's lethal-protection applicability is unreviewed");
 const time=r.time??s.game.getDisplayTime();if(!Number.isFinite(time)||time<s.game.getDisplayTime()||time>=e.expires)throw Error("Death protection receipt is outside its original source window");
 const immune=rule.Mode==="immune"&&r.applicability==="eligible",floor=r.applicability==="eligible"?1:0,after=immune?hp:Math.max(floor,hp-Math.min(damage,hp));return {...(immune?{immune:true}:{}),profile:rule.Profile,instance:e.instance,revision:e.revision,phase:e.phase,time,healthBefore:hp,maximum:max,damage,healthAfter:after,floor,transition:e.phase==="living"&&r.applicability==="eligible"&&damage>=hp?"walking":null,applicability:r.applicability};
}
export function confirmDeathDamage(s:any,r:any,report:(p:any)=>void){const rule=ruleFor(s);
 if(!remember(s,"damage:"+r.receipt,r))return {confirmed:true,duplicate:true};
 const e=current(s,r.quote),q=previewDeathDamage(s,{...r.quote,health:r.quote.healthBefore});if(JSON.stringify(q)!==JSON.stringify(r.quote)||r.healthAfter!==q.healthAfter||!Number.isInteger(r.global)||r.global<=0)throw Error("Death protection differs from its actual native HP confirmation");
 remember(s,"damage:"+r.receipt,r,true);
 if(q.transition==="walking"){
  clear(s,rule.LivingResource);e.phase="walking";e.revision++;e.threshold=q.maximum;e.credited=0;e.effective=0;
  const duration=(getResourceInfo(rule.Job as any,rule.WalkingResource as any) as any).maxTimeout;if(!(duration>0))throw Error("Walking Dead requires its original resource timeout");
  e.startsAt=q.time;e.expires=q.time+duration;const instance=e.instance;
  timer(s,rule.WalkingResource,e.expires-s.game.getDisplayTime(),()=>{if(s.deathProtection===e&&!e.retired&&e.phase==="walking"){e.phase="failed";e.revision++;report({skill:rule.ActionKey,instance,revision:e.revision,originSequence:e.origin,actionId:rule.ActionId,applicationTime:s.game.getDisplayTime()});}});
 }
 return {confirmed:true};
}
export function confirmDeathHealing(s:any,r:any){const rule=ruleFor(s);
 if(!remember(s,"healing:"+r.receipt,r))return {confirmed:true,duplicate:true};
 const e=current(s,r);const time=r.time??s.game.getDisplayTime();if(!Number.isFinite(time)||time<(e.startsAt??-Infinity)||time>=e.expires)throw Error("Healing receipt is outside the confirmed death window");bounded(r.nominal);bounded(r.effective);if(r.effective>r.nominal)throw Error("Healing credit exceeds confirmed nominal recovery");
 remember(s,"healing:"+r.receipt,r,true);
 if(e.phase!=="walking")return {confirmed:true,credited:false};e.credited+=r.fullRestoreMaximum?bounded(r.fullRestoreMaximum,true):r.nominal;e.effective+=r.effective;
 if(e.credited>=e.threshold){const remaining=s.game.resources.get(rule.WalkingResource).pendingChange?.timeTillEvent??0;if(remaining<=0)throw Error("Walking Dead healing arrived after its original deadline");clear(s,rule.WalkingResource);e.phase="rebirth";e.revision++;timer(s,rule.RebirthResource,remaining,()=>{if(s.deathProtection===e&&!e.retired){e.phase="finished";e.revision++;}});}
 return {confirmed:true,credited:true};
}
export function deathRecovery(s:any,r:any){const rule=ruleFor(s);
 const e=current(s,r);if(e.phase!=="walking")return {eligible:false};
 const node=s.nodes.get(r.origin),skill:any=node&&getAllSkills(s.game.job).get(node.info.skillName);if(!skill||!s.sequence.get(r.origin)?.receipt.accepted||r.global<=0)throw Error("Walking Dead recovery requires a successful original weaponskill or spell application");
 if(!(skill.kind==="weaponskill"||skill.kind==="spell"))return {eligible:false};
 s.deathRecoveryOrigins??=new Set();if(s.deathRecoveryOrigins.has(r.origin))return {eligible:false,duplicate:true};s.deathRecoveryOrigins.add(r.origin);
 const game=s.game,time=r.time??game.getDisplayTime();if(!Number.isFinite(time)||time<(e.startsAt??-Infinity)||time>=e.expires)throw Error("Hostile application is outside the confirmed Walking Dead window");const p:any=new Potency({config:game.config,sourceTime:time,sourceSkill:skill.name,aspect:Aspect.Other,basePotency:rule.RecoveryPotency,snapshotTime:time,healTargetCount:1});
 p.nativeOrigin=r.origin;p.nativeReceivedOwnerOnly=true;p.addModifiers(...skill.jobHealingPotencyModifiers(game));if(game.hasResourceAvailable("TINCTURE"))p.addModifiers(Modifiers.Tincture);captureReceivedHealing(s,p);
 const critical=game.triggersEffect(game.config.critRate);return {eligible:true,profile:rule.Profile,base:rule.RecoveryPotency,normalized:p.getNativeBarrierTargetAmounts([critical])[0].potency,critical};
}
export function retireDeathProtection(s:any,r:any){const e=s.deathProtection;if(!e||e.instance!==r.instance)return {retired:false};if(!e.retired){for(const key of resources(s))clear(s,key);e.retired=true;e.revision++;}return {retired:true};}
