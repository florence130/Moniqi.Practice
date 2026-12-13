import profile from "../../../Sources/Combat/Rules/cn-2026.10.06/multicenter-healing.json";
import { Potency,Modifiers } from "../../../Sources/Combat/External/xivintheshell/src/Game/Potency";
import { Aspect } from "../../../Sources/Combat/External/xivintheshell/src/Game/Common";
import { actionData } from "./action-data";
import { captureReceivedHealing } from "./received-healing";
export function multiCenterCatalog(){return profile;}
export function multiCenterRule(s:any,key:string){return s.ownedMultiCenter?profile.Rules.find(r=>r.Job===s.game.job&&r.ActionKey===key&&s.game.config.level>=r.MinimumLevel):undefined;}
export function prepareMultiCenter(s:any,node:any,request:any){
 const rule=multiCenterRule(s,node.info.skillName);if(!rule)return;
 const input=request.multiCenter;
 if(actionData(s.game.job,rule.ActionKey)?.id!==rule.ActionId||!input||typeof input.instance!=="string"||!input.instance||input.instance.length>128||!Array.isArray(input.recipients)||input.recipients.length<1||input.recipients.length>8||new Set(input.recipients.map((r:any)=>r.target)).size!==input.recipients.length||input.recipients.some((r:any)=>typeof r.target!=="string"||!r.target||typeof r.krasis!=="boolean"||typeof r.autophysis!=="boolean"))throw Error("Multi-center input lost its actual versioned recipient identities");
 node.nativeMultiCenter={...input,rule,potencies:[]};
}
export function confirmMultiCenter(s:any,skill:any,node:any){
 const effect=node.nativeMultiCenter;if(!effect)return;
 for(let center=0;center<2;center++){
  const p:any=new Potency({config:s.game.config,sourceTime:s.game.getDisplayTime(),sourceSkill:skill.name,aspect:Aspect.Other,basePotency:effect.rule.Potency,snapshotTime:s.game.getDisplayTime(),healTargetCount:effect.recipients.length});
  p.nativeOrigin=node.nativeSequence;p.addModifiers(...skill.jobHealingPotencyModifiers(s.game));if(s.game.hasResourceAvailable("TINCTURE"))p.addModifiers(Modifiers.Tincture);
  p.addTargetSpecificModifiers(new Map(effect.recipients.map((r:any,index:number)=>[index+1,[...(r.krasis?[Modifiers.Krasis]:[]),...(r.autophysis?[Modifiers.Autophysis]:[])]])));
  p.nativeMultiCenter={profile:profile.Profile,instance:effect.instance,center,targets:effect.recipients.map((r:any)=>r.target)};
  captureReceivedHealing(s,p);effect.potencies.push(p);
 }
}
export function applyMultiCenter(s:any,node:any,resolve:(p:any)=>void){
 const effect=node.nativeMultiCenter;if(!effect||effect.retired||node.nativeCancelled)return;
 if(effect.applied||effect.potencies.length!==2)throw Error("Multi-center source application lost its once-only original confirmation");
 effect.applied=true;for(const p of effect.potencies)resolve(p);
}
