import rules from "../../../Sources/Combat/Rules/cn-2026.10.06/ground-fields.json";
import { Resource,ResourceState,getResourceInfo } from "../../../Sources/Combat/External/xivintheshell/src/Game/Resources";
export function prepareFieldInput(session:any,node:any,request:any){
    if(!session.ownedGround)return;const rule=rules.Rules.find(r=>r.Job===session.game.job&&r.PlacementKey===node.info.skillName&&session.game.config.level>=r.MinimumLevel);if(!rule)return;
    const targets=request.fieldTargets;
    if(!Array.isArray(targets)||targets.length<1||targets.length>8||new Set(targets.map(t=>t.token)).size!==targets.length||targets.some(t=>typeof t.token!=="string"||!t.token||t.token.length>128||typeof t.inside!=="boolean"))throw Error("Ground field requires its frozen actual party identities");
    const effect={rule,node,instance:node.nativeGroundInstance,origin:node.nativeSequence,retired:false,applied:false,recipients:targets.map((t,index)=>({...t,index:index+1,resources:new Map()}))};
    for(const target of effect.recipients)if(rule.RecipientResource){const info:any=getResourceInfo(session.game.job,rule.RecipientResource as any);target.resources.set(rule.RecipientResource,new Resource(rule.RecipientResource as any,info.maxValue,0));}
    session.fieldInputs??=new Map();session.fieldInputs.set(effect.instance,effect);node.nativeField=effect;
}
export function fieldGeometry(session:any,request:any){
    const effect=session.fieldInputs?.get(request.instance);if(!effect||effect.retired)return {updated:false};
    if(!Array.isArray(request.inside)||new Set(request.inside).size!==request.inside.length||request.inside.some((i:any)=>!Number.isInteger(i)||i<1||i>effect.recipients.length))throw Error("Invalid ground field recipient indexes");
    for(const target of effect.recipients)target.inside=request.inside.includes(target.index);return {updated:true};
}
function scope(game:any,target:any,callback:()=>void){
    const base=game.resources,facade:any=Object.create(base);facade.get=(key:string)=>target.resources.get(key)??base.get(key);
    facade.addResourceEvent=(props:any)=>target.resources.has(props.rscType)?ResourceState.prototype.addResourceEvent.call(facade,props):base.addResourceEvent(props);
    game.resources=facade;try{callback();}finally{game.resources=base;}
}
function refresh(session:any,effect:any){
    if(!effect.rule.RecipientResource)return;
    for(const target of effect.recipients)if(target.inside)scope(session.game,target,()=>session.game.gainStatus(effect.rule.RecipientResource));
}
export function applyFieldInput(session:any,node:any,apply:()=>void,report:(value:any)=>void){
    const effect=node.nativeField;if(!effect)return false;if(node.nativeCancelled||effect.retired)return true;
    apply();effect.applied=true;refresh(session,effect);
    report({skill:effect.rule.PlacementKey,actionId:effect.rule.PlacementAction,originSequence:effect.origin,groundField:{resource:effect.rule.Resource,instance:effect.instance},base:0,targets:[]});return true;
}
export function refreshGroundField(session:any,resource:string,callback:()=>void){
    callback();if(!session.ownedGround)return;
    for(const effect of session.fieldInputs?.values()??[])if(effect.applied&&!effect.retired&&effect.rule.Resource===resource)refresh(session,effect);
}
export function tagFieldPotency(session:any,p:any){
    const effect=session.nodes.get(p.nativeOrigin)?.nativeField;if(!effect||p.nativeOverTime!==effect.rule.PeriodicResource)return true;
    if(effect.retired||!effect.applied)return false;
    const zone=session.game.hasResourceAvailable(effect.rule.Resource);
    const targets=effect.recipients.filter((t:any)=>effect.rule.RecipientResource?t.resources.get(effect.rule.RecipientResource).availableAmount()>0:zone&&t.inside).map((t:any)=>t.index);
    if(targets.length===0)return false;
    p.nativeGround={resource:effect.rule.Resource,instance:effect.instance};p.nativeFieldRecipients=targets;return true;
}
export function fieldState(session:any){
    return [...(session.fieldInputs?.values()??[])].map((e:any)=>({instance:e.instance,origin:e.origin,resource:e.rule.Resource,applied:e.applied,retired:e.retired,
        remaining:session.game.resources.timeTillReady(e.rule.Resource),recipients:e.recipients.map((t:any)=>{const r=e.rule.RecipientResource?t.resources.get(e.rule.RecipientResource):session.game.resources.get(e.rule.Resource);return {index:t.index,token:t.token,inside:t.inside,value:e.retired?0:e.rule.RecipientResource?r.availableAmount():t.inside?r.availableAmount():0,remaining:r.pendingChange?.timeTillEvent??0};})}));
}
export function retireField(session:any,instance:string){const e=session.fieldInputs?.get(instance);if(!e||e.retired)return;e.retired=true;for(const t of e.recipients)for(const resource of t.resources.values()){resource.removeTimer();resource.overrideCurrentValue(0);}session.fieldInputs.delete(instance);session.retiredGroundFields=(session.retiredGroundFields??0)+1;}

export function confirmFieldInput(node:any){if(!node.nativeField)return;for(const p of [node.getInitialPotency(),node.getInitialHealingPotency()])if(p&&p.base===0)p.nativeGroundSuppressed=true;}
