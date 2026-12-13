import { Resource,ResourceState,getResourceInfo } from "../../../Sources/Combat/External/xivintheshell/src/Game/Resources";
import { Potency,Modifiers } from "../../../Sources/Combat/External/xivintheshell/src/Game/Potency";
import { Aspect } from "../../../Sources/Combat/External/xivintheshell/src/Game/Common";
import { captureReceivedHealing } from "./received-healing";
import { snapshotAttributeConfig } from "./attribute-timeline";
import { healingCriticalBonus } from "./numeric-inputs";

export const dsrWhmProfile="cn-2026.10.06-dsr-whm-support90-v1";
export function validateDsrWhm(profile:any,job:string,level:number,numeric:any){
    if(profile==null)return null;
    if(profile!==dsrWhmProfile||job!=="WHM"||level!==90||numeric!=="cn-2026.10.06-numeric90-v1")
        throw Error("DSR WHM support requires its independently selected numerical WHM90 contract");
    return profile;
}
const valid=(value:any)=>typeof value==="string"&&value.length>0&&value.length<=128;
function scoped(session:any,effect:any,callback:()=>any):any{
    const game=session.game,base=game.resources,add=game.addEvent,facade:any=Object.create(base);
    let globalEvent=false;
    facade.get=(key:string)=>key==="DIVINE_BENISON"?effect.resource:base.get(key);
    facade.addResourceEvent=(props:any)=>{
        if(props.rscType!=="DIVINE_BENISON"){
            globalEvent=true;try{return base.addResourceEvent(props);}finally{globalEvent=false;}
        }
        ResourceState.prototype.addResourceEvent.call(facade,props);
    };
    game.resources=facade;
    game.addEvent=function(event:any){
        if(!globalEvent){const original=event.effectFn;event.effectFn=()=>{if(!effect.retired)scoped(session,effect,original);};effect.events.add(event);}
        add.call(game,event);
    };
    try{return callback();}finally{game.resources=base;game.addEvent=add;}
}
function retire(effect:any){effect.retired=true;effect.pending=false;for(const event of effect.events)event.canceled=true;effect.resource.removeTimer();effect.resource.overrideCurrentValue(0);}
export function prepareDsrWhm(session:any,node:any,request:any){
    if(!session.dsrHealerSupportProfile||node.info.skillName!=="DIVINE_BENISON")return;
    const target=request.dsrWhmTarget;
    if(!target||!valid(target.target)||typeof target.krasis!=="boolean"||typeof target.autophysis!=="boolean")
        throw Error("Benison requires its frozen actual self/party recipient and modifiers");
    const instance="benison:"+node.nativeSequence;
    session.dsrBenisons??=new Map();
    if(session.dsrBenisons.has(instance)||session.dsrBenisons.size>=4096)throw Error("Duplicate or full Benison retention");
    const info:any=getResourceInfo(session.game.job,"DIVINE_BENISON");
    const effect={...target,instance,origin:node.nativeSequence,node,resource:new Resource("DIVINE_BENISON",info.maxValue,0),
        events:new Set(),retired:false,pending:false,confirmed:false,applied:false};
    session.dsrBenisons.set(instance,effect);node.nativeDsrBenison=effect;
}
export function confirmDsrWhm(session:any,skill:any,node:any,confirm:()=>void,markers:any[]){
    const effect=node.nativeDsrBenison;if(!effect)return false;
    const game=session.game;
    scoped(session,effect,()=>{
        confirm();
        const p:any=new Potency({config:game.config,sourceTime:game.getDisplayTime(),sourceSkill:skill.name,
            aspect:Aspect.Other,basePotency:500,snapshotTime:game.getDisplayTime(),healTargetCount:1});
        const modifiers:any[]=[];game.addHealingActionPotencyModifiers(modifiers);
        if(effect.krasis)modifiers.push(Modifiers.Krasis);if(effect.autophysis)modifiers.push(Modifiers.Autophysis);
        if(game.hasResourceAvailable("TINCTURE"))modifiers.push(Modifiers.Tincture);
        p.addModifiers(...modifiers);p.nativeOrigin=node.nativeSequence;
        captureReceivedHealing(session,p);snapshotAttributeConfig(session,p);
        effect.critical=game.triggersEffect(Math.min(1,game.config.critRate+healingCriticalBonus(session,p,markers)));
        effect.potency=p;effect.shieldPotency=p.getNativeBarrierTargetAmounts([effect.critical])[0].potency;
    });
    return true;
}
export function applyDsrWhm(session:any,node:any,apply:()=>void){
    const effect=node.nativeDsrBenison;if(!effect)return false;
    if(effect.retired||node.nativeCancelled)return true;
    if(effect.applied)throw Error("Benison original application repeated");
    scoped(session,effect,apply);
    const remaining=effect.resource.pendingChange?.timeTillEvent;
    if(!(remaining>0&&remaining<=15.000001)||effect.resource.availableAmount()!==1||!effect.potency)
        throw Error("Benison lost its original resource, duration or potency snapshot");
    effect.start=session.game.getDisplayTime();effect.end=effect.start+remaining;
    effect.potency.resolve(effect.start);effect.applied=true;effect.pending=true;
    return true;
}
export function cancelDsrWhm(node:any){if(node.nativeDsrBenison)retire(node.nativeDsrBenison);}
export function dsrWhmState(session:any){
    return [...(session.dsrBenisons?.values()??[])].filter((e:any)=>e.applied&&!e.retired).map((e:any)=>({
        profile:dsrWhmProfile,instance:e.instance,origin:e.origin,target:e.target,actionId:7432,statusId:1218,
        pending:e.pending,confirmed:e.confirmed,start:e.start,end:e.end,remaining:Math.max(0,e.end-session.game.getDisplayTime()),
        base:500,shieldPotency:e.shieldPotency,critical:e.critical,snapshotTime:e.potency.snapshotTime,
        sourceTime:e.potency.sourceTime,applicationTime:e.potency.applicationTime,
        numericTargets:e.potency.getNativeNumericTargets(false)}));
}
export function confirmDsrBenison(session:any,request:any){
    const effect=session.dsrBenisons?.get(request.instance);
    if(!effect||effect.retired||!effect.applied||effect.origin!==request.origin||effect.target!==request.target||!valid(request.execution)||effect.end<=session.game.getDisplayTime())
        throw Error("Benison confirmation lost the original target, execution or lifetime");
    if(effect.confirmed){if(effect.execution!==request.execution)throw Error("Benison execution changed");return {confirmed:true,duplicate:true};}
    if(!effect.pending)throw Error("Benison has no pending source application");
    effect.pending=false;effect.confirmed=true;effect.execution=request.execution;return {confirmed:true};
}
export function retireDsrBenison(session:any,request:any){
    const effect=session.dsrBenisons?.get(request.instance);
    if(!effect||effect.origin!==request.origin||effect.target!==request.target)return {retired:false};
    retire(effect);return {retired:true};
}
