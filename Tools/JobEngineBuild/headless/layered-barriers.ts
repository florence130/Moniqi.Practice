import rules from "../../../Sources/Combat/Rules/cn-2026.10.06/layered-barriers.json";
import { Resource, ResourceState, getResourceInfo } from "../../../Sources/Combat/External/xivintheshell/src/Game/Resources";
import { getAllSkills } from "../../../Sources/Combat/External/xivintheshell/src/Game/Skills";
import { Potency } from "../../../Sources/Combat/External/xivintheshell/src/Game/Potency";
import { Aspect } from "../../../Sources/Combat/External/xivintheshell/src/Game/Common";
import { skillNode } from "../../../Sources/Combat/External/xivintheshell/src/Controller/Record";

const validId=(id:any)=>typeof id==="string"&&id.length>0&&id.length<=128;
export function layeredRule(session:any,key:string){
    return session.ownedLayered?rules.Rules.find(r=>r.Job===session.game.job&&r.ActionKey===key&&session.game.config.level>=r.MinimumLevel):undefined;
}
function store(session:any){session.layeredEffects??=new Map();session.layeredReceipts??=new Map();}
function scoped(session:any,effect:any,callback:()=>any):any{
    const game=session.game,base=game.resources,add=game.addEvent;
    const facade:any=Object.create(base);
    facade.get=(key:string)=>effect.resources.get(key)??base.get(key);
    facade.addResourceEvent=(props:any)=>ResourceState.prototype.addResourceEvent.call(facade,props);
    game.resources=facade;
    game.addEvent=function(event:any){
        const original=event.effectFn;
        event.effectFn=()=>{if(!effect.retired)scoped(session,effect,original);};
        effect.events.add(event);add.call(game,event);
    };
    try{return callback();}finally{game.resources=base;game.addEvent=add;}
}
function retire(effect:any){
    effect.retired=true;effect.pending=false;
    for(const event of effect.events)event.canceled=true;
}
export function prepareLayeredInput(session:any,node:any,request:any){
    const rule=layeredRule(session,node.info.skillName);if(!rule)return;
    const recipients=request.layeredRecipients;
    if(!Array.isArray(recipients)||recipients.length<1||recipients.length>8||!rule.PartyArea&&recipients.length!==1||
        new Set(recipients.map((r:any)=>r.target)).size!==recipients.length||recipients.some((r:any)=>!validId(r.target)||typeof r.krasis!=="boolean"||typeof r.autophysis!=="boolean"))
        throw Error("Layered barriers need frozen owned party recipients and confirmed incoming-heal modifiers");
    node.nativeLayeredRecipients=recipients;
}
export function confirmLayeredInput(session:any,skill:any,node:any){
    const rule=layeredRule(session,skill.name);if(!rule)return false;
    store(session);
    if(!node.nativeLayeredRecipients)throw Error("Layered confirmation lost the frozen party targets");
    const game=session.game;
    for(const recipient of node.nativeLayeredRecipients){
        const instance="layered:"+node.nativeSequence+":"+recipient.target;
        if(session.layeredEffects.has(instance)||session.layeredEffects.size>=4096)throw Error("Duplicate or full layered-effect retention");
        const child:any=skillNode(rule.ActionKey as any,[1]);child.nativeSequence=node.nativeSequence;child.setHealTargetCount(1);
        const resources=new Map();
        for(const key of [rule.Resource,rule.Counter,"PARTY_SIZE","KRASIS","AUTOPHYSIS"]){
            const info:any=getResourceInfo(game.job,key as any);
            resources.set(key,new Resource(key as any,info.maxValue,key==="PARTY_SIZE"?1:key==="KRASIS"&&recipient.krasis||key==="AUTOPHYSIS"&&recipient.autophysis?1:0));
        }
        const effect:any={instance,rule,origin:node.nativeSequence,target:recipient.target,node:child,resources,events:new Set(),
            confirmed:false,retired:false,pending:false,layer:0,revision:0,snapshotTime:game.getDisplayTime(),start:0,end:0,latest:game.time,execution:null};
        session.layeredEffects.set(instance,effect);
        scoped(session,effect,()=>skill.onConfirm(game,child));
        const expiration=child.getHotPotencies(rule.Resource).filter((p:any)=>p.targetCount>0);
        if(expiration.length!==1||expiration[0].targetCount!==1)throw Error("Original per-recipient expiration potency was not isolated");
        for(const p of child.getHotPotencies(rule.Resource))p.nativeLayered={instance,target:recipient.target,kind:"expiry"};
        const shield:any=new Potency({config:game.config,sourceTime:game.getDisplayTime(),sourceSkill:rule.ActionKey as any,
            aspect:Aspect.Other,basePotency:rule.BarrierPotency,snapshotTime:game.getDisplayTime(),healTargetCount:1});
        shield.addModifiers(...expiration[0].getDisplayedModifiers());
        effect.critical=game.triggersEffect(game.config.critRate);
        effect.shieldPotency=shield.getNativeBarrierTargetAmounts([effect.critical])[0].potency;
    }
    return true;
}
export function applyLayeredInput(session:any,node:any){
    const rule=layeredRule(session,node.info.skillName);if(!rule)return false;
    const skill:any=getAllSkills(session.game.job).get(rule.ActionKey as any);
    for(const effect of session.layeredEffects.values())if(effect.origin===node.nativeSequence&&!effect.retired){
        if(effect.revision!==0)throw Error("Layered input applied twice");
        scoped(session,effect,()=>skill.onApplication(session.game,effect.node));
        const remaining=effect.resources.get(rule.Resource).pendingChange?.timeTillEvent;
        if(!(remaining>0))throw Error("Layered barrier lost its original resource expiry");
        effect.start=effect.latest=session.game.time;effect.end=session.game.time+remaining;
        effect.pending=true;effect.revision=1;
    }
    return true;
}
export function layeredState(session:any){
    if(!session.ownedLayered)return [];
    return [...(session.layeredEffects?.values()??[])].filter((e:any)=>!e.retired&&e.revision>0).map((e:any)=>({
        instance:e.instance,origin:e.origin,target:e.target,actionId:e.rule.ActionId,resource:e.rule.Resource,counter:e.rule.Counter,
        statusId:e.rule.Status,counterStatusId:e.rule.CounterStatus,stacks:e.resources.get(e.rule.Counter).availableAmount(),
        barrierActive:e.resources.get(e.rule.Resource).availableAmount()>0,layer:e.layer,revision:e.revision,confirmed:e.confirmed,pending:e.pending,
        snapshotTime:e.snapshotTime,start:e.start,end:e.end,remaining:Math.max(0,e.end-Math.max(session.game.time,e.latest)),base:e.rule.BarrierPotency,
        shieldPotency:e.shieldPotency,critical:e.critical,profile:rules.Profile}));
}
export function confirmLayer(session:any,request:any){
    const effect=session.layeredEffects?.get(request.instance);
    if(!effect||effect.retired||effect.target!==request.target||request.layer!==effect.layer||!effect.pending||!validId(request.execution))
        throw Error("Layer confirmation does not match a current per-recipient source grant");
    if(effect.end<=Math.max(session.game.time,effect.latest))throw Error("Layer confirmation is past original expiry");
    effect.confirmed=true;effect.pending=false;effect.execution=request.execution;
    return {confirmed:true};
}
export function breakLayer(session:any,request:any){
    store(session);
    if(!validId(request.receipt)||!validId(request.execution)||!Number.isFinite(request.time))throw Error("Layer break needs a native receipt and source event time");
    const fingerprint=JSON.stringify([request.instance,request.target,request.execution,request.time]);
    if(session.layeredReceipts.has(request.receipt)){
        if(session.layeredReceipts.get(request.receipt)!==fingerprint)throw Error("Layer receipt changed identity");
        return {triggered:false,duplicate:true};
    }
    const effect=session.layeredEffects.get(request.instance);
    if(!effect||effect.retired||!effect.confirmed||effect.pending||effect.target!==request.target||effect.execution!==request.execution)return {triggered:false};
    if(request.time<Math.max(session.game.time,effect.latest)-.000001||request.time>=effect.end||request.time>session.game.time+30)
        throw Error("Layer break cannot be backdated through source events or moved beyond original expiry");
    if(session.layeredReceipts.size>=16384)throw Error("Layer receipt retention exhausted");
    session.layeredReceipts.set(request.receipt,fingerprint);
    const callback:any=getAllSkills(session.game.job).get((effect.rule.ActionKey+"_POP") as any);
    scoped(session,effect,()=>callback.onConfirm(session.game,null));
    effect.latest=request.time;effect.layer++;effect.revision++;effect.execution=null;
    effect.pending=effect.resources.get(effect.rule.Resource).availableAmount()>0;
    return {triggered:true,replenish:effect.pending};
}
export function retireLayer(session:any,request:any){
    const effect=session.layeredEffects?.get(request.instance);
    if(!effect||effect.target!==request.target)return {retired:false};
    retire(effect);return {retired:true};
}
export function layeredHealingAllowed(session:any,p:any){
    if(!p.nativeLayered)return true;
    const effect=session.layeredEffects?.get(p.nativeLayered.instance);
    return !!effect&&!effect.retired&&effect.confirmed&&p.targetCount>0;
}

