import profile from "../../../Sources/Combat/Rules/cn-2026.10.06/max-health.json";
import { actionData } from "./action-data";
export function vitalRule(session:any,key:string){return session.ownedVitals?profile.Rules.find(r=>r.Job===session.game.job&&r.ActionKey===key&&session.game.config.level>=r.MinimumLevel):undefined;}
export function prepareVital(session:any,node:any,request:any){const rule=vitalRule(session,node.info.skillName);if(!rule)return;if(typeof request.vitalTarget!=="string"||!request.vitalTarget||request.vitalTarget.length>128)throw Error("Vital input requires its exact frozen receiver");node.nativeVital={rule,before:session.game.resources.get(rule.Resource).availableAmount(),target:request.vitalTarget,instance:"vital:"+node.nativeSequence,retired:false};}
export function applyVital(session:any,node:any){
 const v=node.nativeVital;if(!v||node.nativeCancelled||v.retired)return null;if(v.applied)throw Error("Vital input applied twice");
 if(actionData(session.game.job,v.rule.ActionKey)?.id!==v.rule.ActionId)throw Error("Vital action differs from versioned identity");
 const resource=session.game.resources.get(v.rule.Resource);if(resource.availableAmount()<=0||!resource.pendingChange||resource.pendingChange.timeTillEvent<=0)throw Error("Vital effect lacks its original live resource timer");
 v.applied=true;v.time=session.game.getDisplayTime();session.vitalEffects??=new Map();session.vitalEffects.set(v.instance,v);
 return {skill:v.rule.ActionKey,originSequence:node.nativeSequence,actionId:v.rule.ActionId,vital:{profile:profile.Profile,instance:v.instance,target:v.target,statusId:v.rule.StatusId,remaining:resource.pendingChange.timeTillEvent},snapshotTime:v.time,applicationTime:v.time};
}
export function vitalStates(session:any){return [...(session.vitalEffects?.values()??[])].map((v:any)=>{const r=session.game.resources.get(v.rule.Resource);return {instance:v.instance,target:v.target,statusId:v.rule.StatusId,origin:v.instance.slice(6),active:!v.retired&&r.availableAmount()>0,remaining:Math.max(0,r.pendingChange?.timeTillEvent??0)};});}
export function retireVital(session:any,instance:string){const v=session.vitalEffects?.get(instance);if(!v)return;v.retired=true;session.vitalEffects.delete(instance);if(![...(session.vitalEffects?.values()??[])].some((e:any)=>e.rule.Resource===v.rule.Resource&&!e.retired)){const r=session.game.resources.get(v.rule.Resource);r.removeTimer();r.consume(r.availableAmountIncludingDisabled());}}
function uint(value:any,nonzero=false){if(!Number.isInteger(value)||value<0||value>4294967295||nonzero&&value===0)throw Error("Vital HP input is outside uint bounds");return value;}
function maximum(base:number,statuses:number[]){let numerator=base,denominator=1;if(!Array.isArray(statuses)||statuses.length>profile.Rules.length||new Set(statuses).size!==statuses.length)throw Error("Vital status factors must be reviewed and unique");for(const sid of [...statuses].sort((a,b)=>a-b)){const rule=profile.Rules.find(r=>r.StatusId===sid);if(!rule)throw Error("Unknown maximum HP modifier");numerator*=100+rule.Percent;denominator*=100;if(!Number.isSafeInteger(numerator))throw Error("Vital rational projection exceeded safe integer range");}return uint(Math.floor(numerator/denominator),true);}
export function vitalPlan(session:any,request:any){
 if(!session.ownedVitals)throw Error("Vital projection requires its owned adapter");
 const base=uint(request.baseMaximum,true),hp=uint(request.health),old=uint(request.maximum,true);if(hp>old||old!==maximum(base,request.before))throw Error("Native maximum differs from the exact source lease");
 const next=maximum(base,request.after);let nominal=0;
 if(request.applicationStatus!=null){const rule=profile.Rules.find(r=>r.StatusId===request.applicationStatus);if(!rule||!request.after.includes(rule.StatusId))throw Error("Vital recovery has no confirmed application");nominal=Math.floor(old*rule.Percent/100);}
 const after=Math.min(next,hp+nominal);return {profile:profile.Profile,baseMaximum:base,healthBefore:hp,maximumBefore:old,healthAfter:after,maximumAfter:next,nominalRecovery:nominal,actualRecovery:Math.max(0,after-hp),clampedHealth:Math.max(0,hp-after),stackPolicy:profile.StackPolicy,sameStatusPolicy:profile.SameStatusPolicy};
}

export function vitalReady(session:any,key:string){return !session.ownedVitals||!profile.Rules.some(r=>r.Job===session.game.job&&r.ActionKey===key&&session.game.config.level<r.MinimumLevel);}

export function vitalApplicationAllowed(node:any){return !node.nativeVital?.retired;}
export function cancelVital(session:any,node:any){const v=node.nativeVital;if(!v||v.applied)return;v.retired=true;if(v.before===0){const r=session.game.resources.get(v.rule.Resource);r.removeTimer();r.consume(r.availableAmountIncludingDisabled());}}
