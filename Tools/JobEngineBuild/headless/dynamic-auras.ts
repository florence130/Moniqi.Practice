import profile from "../../../Sources/Combat/Rules/cn-2026.10.06/dynamic-auras.json";
import { skillNode } from "../../../Sources/Combat/External/xivintheshell/src/Controller/Record";
import { OverTimeBuff,ResourceState,getResourceInfo } from "../../../Sources/Combat/External/xivintheshell/src/Game/Resources";
import { captureReceivedHealing } from "./received-healing";
export function auraCatalog(){return profile;}
export function auraRule(s:any,key:string,game:any=s.game){return s.ownedAuras?profile.Rules.find(r=>r.Job===game.job&&r.ActionKey===key&&game.config.level>=r.MinimumLevel):undefined;}
export function auraGroups(s:any,game:any){return s.ownedAuras?profile.Rules.filter(r=>r.Job===game.job&&game.config.level>=r.MinimumLevel).map(r=>({isHealing:true,groupedEffects:[{effectName:r.PeriodicResource,appliedBy:[r.ActionKey]}]})):[];}
export function prepareAura(s:any,node:any,request:any){
 const rule=auraRule(s,node.info.skillName);if(!rule)return;
 const input=request.aura;
 if(!input||typeof input.instance!=="string"||!input.instance||!Array.isArray(input.recipients)||input.recipients.length<1||input.recipients.length>8||new Set(input.recipients.map((t:any)=>t.token)).size!==input.recipients.length||input.recipients.some((t:any)=>typeof t.token!=="string"||!t.token||typeof t.inside!=="boolean"))throw Error("Dynamic aura needs its exact owned party tokens and current geometry");
 const info:any=getResourceInfo(s.game.job,rule.PeriodicResource as any);
 const effect={rule,node,instance:input.instance,origin:node.nativeSequence,applied:false,retired:false,recipients:input.recipients.map((t:any,index:number)=>({...t,index:index+1,valid:true,resource:new OverTimeBuff(rule.PeriodicResource as any,info.maxValue,0)}))};
 s.auras??=new Map();s.auras.set(effect.instance,effect);node.nativeAura=effect;
}
function scope(s:any,t:any,callback:()=>any):any{
 const game=s.game,base=game.resources,add=game.addEvent,facade:any=Object.create(base);facade.get=(key:string)=>key===t.resource.type?t.resource:base.get(key);
 facade.addResourceEvent=(props:any)=>props.rscType===t.resource.type?ResourceState.prototype.addResourceEvent.call(facade,props):base.addResourceEvent(props);
 game.resources=facade;game.addEvent=function(event:any){const original=event.effectFn;event.effectFn=()=>scope(s,t,original);add.call(game,event);};try{return callback();}finally{game.resources=base;game.addEvent=add;}
}
export function auraRefresh(s:any,game:any,node:any,resource:string,callback:()=>void){
 callback();const e=node.nativeAura;if(!e||e.retired||resource!==e.rule.PeriodicResource||!game.hasResourceAvailable(e.rule.ChannelResource))return;
 for(const t of e.recipients)if(t.valid&&t.inside)scope(s,t,()=>{
  t.resource.node?.removeUnresolvedOvertimePotencies("healing");callback();const child:any=skillNode(e.rule.ActionKey,[1]);child.nativeSequence=e.origin;child.setHealTargetCount(e.recipients.length);
  game.addHoTPotencies({node:child,skillName:e.rule.ActionKey,effectName:e.rule.PeriodicResource,speedStat:e.rule.SpeedStat,tickPotency:e.rule.Potency});
  for(const p of child.getHotPotencies(e.rule.PeriodicResource)){p.nativeAura={profile:profile.Profile,instance:e.instance,index:t.index,token:t.token,origin:e.origin};p.nativeAuraOwner=e;p.nativeAuraRecipient=t;captureReceivedHealing(s,p);}
  const remaining=t.resource.pendingChange?.timeTillEvent??e.rule.RecipientDuration;game.tryConsumeResource(e.rule.PeriodicResource,true);game.applyHoT(e.rule.PeriodicResource,child,remaining);
 });
}
export function applyAura(s:any,node:any,report:(p:any)=>void){const e=node.nativeAura;if(!e||e.retired||node.nativeCancelled)return;if(e.applied)throw Error("Aura original input applied twice");e.applied=true;report({skill:e.rule.ActionKey,actionId:e.rule.ActionId,originSequence:e.origin,aura:{profile:profile.Profile,instance:e.instance}});}
export function auraGeometry(s:any,request:any){
 const e=s.auras?.get(request.instance);if(!e||e.retired)return {updated:false};
 if(!Array.isArray(request.inside)||!Array.isArray(request.valid)||request.inside.some((i:any)=>!Number.isInteger(i)||i<1||i>e.recipients.length)||request.valid.some((i:any)=>!Number.isInteger(i)||i<1||i>e.recipients.length))throw Error("Dynamic aura geometry lost exact recipient indexes");
 for(const t of e.recipients){t.inside=request.inside.includes(t.index);t.valid=t.valid&&request.valid.includes(t.index);if(!t.valid){t.resource.removeTimer();t.resource.overrideCurrentValue(0);}}
 if(request.cancelChannel===true)s.game.cancelChanneledSkills();return {updated:true};
}
export function auraTick(s:any,game:any,resource:string,tick:()=>void){
 if(!s.ownedAuras||!profile.Rules.some(r=>r.Job===game.job&&r.PeriodicResource===resource))return false;
 for(const e of s.auras?.values()??[])if(!e.retired)for(const t of e.recipients)if(t.valid&&t.resource.availableAmount()>0)scope(s,t,tick);return true;
}
export function auraPotencyAllowed(p:any){return !p.nativeAura||p.nativeAuraOwner.applied&&!p.nativeAuraOwner.retired&&p.nativeAuraRecipient.valid&&p.nativeAuraRecipient.resource.availableAmount()>0;}
export function auraState(s:any){return [...(s.auras?.values()??[])].map((e:any)=>({profile:profile.Profile,instance:e.instance,origin:e.origin,applied:e.applied,retired:e.retired,channel:s.game.hasResourceAvailable(e.rule.ChannelResource),remaining:s.game.resources.timeTillReady(e.rule.ChannelResource),recipients:e.recipients.map((t:any)=>({index:t.index,token:t.token,inside:t.inside,valid:t.valid,value:t.resource.availableAmount(),remaining:t.resource.pendingChange?.timeTillEvent??0}))}));}
export function retireAura(s:any,instance:string){const e=s.auras?.get(instance);if(!e||e.retired)return {retired:false};e.retired=true;s.game.cancelChanneledSkills();for(const t of e.recipients){t.resource.removeTimer();t.resource.overrideCurrentValue(0);}return {retired:true};}
export function cancelAuraInput(s:any,node:any){if(node.nativeAura)retireAura(s,node.nativeAura.instance);}
export function confirmAura(s:any,node:any){if(!node.nativeAura)return;if(s.game.resources.get("AUTOS_ENGAGED").availableAmount()>0)s.game.toggleAutosEngaged();for(const p of [node.getInitialPotency(),node.getInitialHealingPotency()])if(p&&p.base===0)p.nativeGroundSuppressed=true;}

export function auraSuppressesAutos(s:any){return s.ownedAuras&&[...(s.auras?.values()??[])].some((e:any)=>!e.retired&&s.game.hasResourceAvailable(e.rule.ChannelResource));}
