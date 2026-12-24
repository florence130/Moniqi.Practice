import { dsrShakeRule,dsrShakeHealingRule,applyDsrShake } from "./dsr-war-shake";
import rules from "../../../Sources/Combat/Rules/cn-2026.10.06/healing-payloads-v2.json";
import { Potency,Modifiers } from "../../../Sources/Combat/External/xivintheshell/src/Game/Potency";
import { Resource,OverTimeBuff,ResourceState,getResourceInfo } from "../../../Sources/Combat/External/xivintheshell/src/Game/Resources";
import { Aspect } from "../../../Sources/Combat/External/xivintheshell/src/Game/Common";
import { actionData } from "./action-data";

export const edenSheltronProfile = "fru-100-holy-sheltron-v1";
export const divineVeil90Profile = "cn-2026.10.06-divine-veil90-v1";
const divineVeil90Rule = {
    Job: "PLD", ActionKey: "DIVINE_VEIL", ActionId: 3540, MinimumLevel: 90, Target: "party-area",
    DirectPotency: 400, PartyOnly: true, ExplicitOnly: true, RequiredResources: [], Companions: []
};
export function validateDivineVeil90(request:any,level:number,numeric:string|undefined) {
    if(request.divineVeil90Profile==null)return null;
    if(request.divineVeil90Profile!==divineVeil90Profile||request.job!=="PLD"||level!==90||
        numeric!=="cn-2026.10.06-numeric90-v1"||request.ownedHealingPayloads!==true||request.ownedParty!==true)
        throw Error("Divine Veil requires an owned numerical PLD90 party");
    return divineVeil90Profile;
}
export function divineVeilRegistration(session:any,request:any,action:number) {
    if(session.divineVeil90Profile!==divineVeil90Profile||request.statusId!==1362||action!==3540)return false;
    const effect=session.healingPayloads?.get(request.payloadInstance);
    return effect?.origin===request.origin&&effect.rule===divineVeil90Rule&&effect.applied&&!effect.retired&&
        request.duration<=30.001&&effect.recipients.some((r:any)=>r.target===request.target);
}
const edenSheltronRule = {
    Job: "PLD", ActionKey: "HOLY_SHELTRON", ActionId: 25746, MinimumLevel: 100, Target: "self",
    DirectPotency: 0, PartyOnly: true, ExplicitOnly: true, RequiredResources: [], Companions: [],
    Hot: { Resource: "KNIGHTS_BENEDICTION", StatusId: 2676, Potency: 250, SpeedStat: "sks", MinimumLevel: 100, MaximumDuration: 12 }
};
export function healingPayloadCatalog(profile?:string){
    if(profile === edenSheltronProfile) return {...rules, Rules: [...rules.Rules, edenSheltronRule]};
    if(profile === divineVeil90Profile) return {...rules, Rules: [...rules.Rules, divineVeil90Rule]};
    if(profile==null)return rules;
    if(profile!=="cn-2026.10.06-dsr-war-shake90-v1")throw Error("Unknown explicit healing catalog");
    return {...rules,Rules:[...rules.Rules,dsrShakeHealingRule]};
}
export function healingPayloadRule(game:any,key:string,session?:any){
    if (session?.edenSheltronProfile === edenSheltronProfile && key === edenSheltronRule.ActionKey) return edenSheltronRule;
    if (session?.divineVeil90Profile === divineVeil90Profile && key === divineVeil90Rule.ActionKey) return divineVeil90Rule;
    return dsrShakeRule(session,key)??rules.Rules.find(r=>r.Job===game.job&&r.ActionKey===key&&game.config.level>=r.MinimumLevel);
}
function hotRule(game:any,rule:any){const hot=rule?.Hot;return hot&&game.config.level>=hot.MinimumLevel&&(!hot.Trait||game.hasTraitUnlocked(hot.Trait))?hot:null;}
export function healingPayloadGroups(session:any,game:any){
    return session.ownedHealingPayloads?[...rules.Rules,...(session.edenSheltronProfile === edenSheltronProfile ? [edenSheltronRule] : []),...(dsrShakeRule(session,"SHAKE_IT_OFF")?[dsrShakeHealingRule]:[])].filter(r=>r.Job===game.job&&hotRule(game,r))
        .map((r:any)=>({isHealing:true,groupedEffects:[{effectName:r.Hot.Resource,appliedBy:[r.ActionKey]}]})):[];
}
export function healingPayloadReady(session:any,game:any,skill:any){
    const rule=session.ownedHealingPayloads?healingPayloadRule(game,skill.name,session):null;
    return !rule||rule.RequiredResources.every(key=>game.hasResourceAvailable(key));
}
function scope(session:any,effect:any,callback:()=>any):any{
    const game=session.game,base=game.resources,add=game.addEvent,facade:any=Object.create(base);
    let globalResourceEvent=false;
    facade.get=(key:string)=>effect.resources.get(key)??base.get(key);
    facade.addResourceEvent=(props:any)=>{
        if(!effect.resources.has(props.rscType)){
            globalResourceEvent=true;try{return base.addResourceEvent(props);}finally{globalResourceEvent=false;}
        }
        ResourceState.prototype.addResourceEvent.call(facade,props);
    };
    game.resources=facade;
    game.addEvent=function(event:any){
        if(!globalResourceEvent){const original=event.effectFn;event.effectFn=()=>{if(!effect.retired)scope(session,effect,original);};effect.events.add(event);}
        add.call(game,event);
    };
    try{return callback();}finally{game.resources=base;game.addEvent=add;}
}
function retire(effect:any){
    effect.retired=true;
    for(const event of effect.events)if(event)event.canceled=true;
    for(const resource of effect.resources.values()){resource.removeTimer();resource.overrideCurrentValue(0);}
}
export function prepareHealingPayload(session:any,node:any,request:any){
    const rule=session.ownedHealingPayloads?healingPayloadRule(session.game,node.info.skillName,session):null;if(!rule)return;
    const payload=request.healingPayload;
    const area=rule.Target==="party-area";
    const recipients=area?payload?.recipients:[payload];
    if(!payload||typeof payload.instance!=="string"||!payload.instance||payload.instance.length>128||!Array.isArray(recipients)||recipients.length<1||recipients.length>8||
        new Set(recipients.map((r:any)=>r.target)).size!==recipients.length||recipients.some((r:any)=>typeof r?.target!=="string"||!r.target||r.target.length>128||
        typeof r.krasis!=="boolean"||typeof r.autophysis!=="boolean"))throw Error("Healing payload requires its actual selected recipients and captured modifiers");
    if(actionData(session.game.job,rule.ActionKey)?.id!==rule.ActionId)throw Error("Healing payload action identity differs from the installed profile");
    if((rule as any).DependentRecovery&&(typeof payload.partyMember!=="boolean"||typeof payload.selfTarget!=="boolean"))
        throw Error("Dependent healing requires its actual party and self identity");
    session.healingPayloads??=new Map();if(session.healingPayloads.size>=4096||session.healingPayloads.has(payload.instance))throw Error("Healing payload retention is duplicate or full");
    const hot=hotRule(session.game,rule),resources=new Map();
    for(const resource of [...(hot?[hot.Resource]:[]),...rule.Companions.map(c=>c.Resource)]){
        const info:any=getResourceInfo(session.game.job,resource as any);
        resources.set(resource,hot?.Resource===resource?new OverTimeBuff(resource as any,info.maxValue,0):new Resource(resource as any,info.maxValue,0));
    }
    const effect={...payload,rule,hot,area,recipients,origin:node.nativeSequence,node,resources,events:new Set(),retired:false,applied:false};
    node.nativeHealingPayload=effect;session.healingPayloads.set(payload.instance,effect);
}
function modifiers(game:any,skill:any,effect:any){
    const mods=[...skill.jobHealingPotencyModifiers(game)];
    if(effect.krasis&&!mods.includes(Modifiers.Krasis))mods.push(Modifiers.Krasis);
    if(effect.autophysis&&!mods.includes(Modifiers.Autophysis))mods.push(Modifiers.Autophysis);
    return mods;
}
function tag(p:any,effect:any,kind:string){p.nativeHealingPayload={profile:rules.Profile,instance:effect.instance,target:effect.target??null,
    ...(effect.area?{area:true,targets:effect.recipients.map((r:any)=>r.target)}:{}),kind};p.nativePayloadOwner=effect;}
export function confirmHealingPayload(session:any,skill:any,node:any,callback:()=>void){
    const effect=node.nativeHealingPayload;if(!effect){callback();return;}
    const game=session.game;
    scope(session,effect,()=>{
        const mods=effect.area?skill.jobHealingPotencyModifiers(game).filter((m:any)=>m!==Modifiers.Krasis&&m!==Modifiers.Autophysis):modifiers(game,skill,effect);
        if(effect.rule.DirectPotency>0){
            const p:any=new Potency({config:game.config,sourceTime:game.getDisplayTime(),sourceSkill:skill.name,aspect:Aspect.Other,
                basePotency:effect.rule.DirectPotency,snapshotTime:game.getDisplayTime(),healTargetCount:effect.recipients.length});
            p.addModifiers(...mods);if(game.hasResourceAvailable("TINCTURE"))p.addModifiers(Modifiers.Tincture);
            if(effect.area)p.addTargetSpecificModifiers(new Map(effect.recipients.map((r:any,index:number)=>[index+1,
                [...(r.krasis?[Modifiers.Krasis]:[]),...(r.autophysis?[Modifiers.Autophysis]:[])]])));
            node.addHealingPotency(p);tag(p,effect,"direct");effect.direct=p;
        }
        if(effect.hot){
            game.addHoTPotencies({node,skillName:skill.name,effectName:effect.hot.Resource,speedStat:effect.hot.SpeedStat,tickPotency:effect.hot.Potency,modifiers:mods});
            for(const p of node.getHotPotencies(effect.hot.Resource)){
                if(effect.rule===dsrShakeHealingRule)p.addTargetSpecificModifiers(new Map(effect.recipients.map((r:any,index:number)=>[index+1,
                    [...(r.krasis?[Modifiers.Krasis]:[]),...(r.autophysis?[Modifiers.Autophysis]:[])]])));
                tag(p,effect,"hot");
            }
        }
        const placeholder=node.getInitialPotency();if(placeholder?.base===0)placeholder.nativeHealingPlaceholder=true;
        callback();
    });
}
export function applyHealingPayload(session:any,node:any,callback:()=>void,resolve:(p:any)=>void){
    const effect=node.nativeHealingPayload;if(!effect){callback();return null;}
    if(effect.retired||node.nativeCancelled)return null;
    scope(session,effect,()=>{
        applyDsrShake(session,node,callback);effect.applied=true;
        if(effect.direct?.nativeBarrier?.resource)effect.direct.nativeBarrier.remaining=session.game.resources.timeTillReady(effect.direct.nativeBarrier.resource);
        if(effect.direct)resolve(effect.direct);
        if(effect.hot){
            for(const previous of session.healingPayloads.values())if(previous!==effect&&previous.applied&&!previous.retired&&
                previous.target===effect.target&&previous.hot?.Resource===effect.hot.Resource)retire(previous);
            const remaining=effect.resources.get(effect.hot.Resource).pendingChange?.timeTillEvent??0;
            if(remaining<=0)throw Error("Original recovery callback did not establish its versioned HoT duration");
            session.game.tryConsumeResource(effect.hot.Resource,true);
            session.game.applyHoT(effect.hot.Resource,node,remaining);
        }
    });
    return {originSequence:effect.origin,skill:effect.rule.ActionKey,actionId:effect.rule.ActionId,
        healingPayload:{...payloadState(effect),applicationTime:session.game.getDisplayTime()}};
}
export function healingPayloadTick(session:any,game:any,resource:string,tick:()=>void){
    if(!session.ownedHealingPayloads) return false;
    const edenHot = session.edenSheltronProfile === edenSheltronProfile && resource === edenSheltronRule.Hot.Resource;
    if(!edenHot && !rules.Rules.some(r=>r.Job===game.job&&(r as any).Hot?.Resource===resource)&&!(dsrShakeRule(session,"SHAKE_IT_OFF")&&resource===dsrShakeHealingRule.Hot.Resource))return false;
    for(const effect of session.healingPayloads?.values()??[])if(effect.applied&&!effect.retired&&effect.hot?.Resource===resource)scope(session,effect,tick);
    return true;
}
export function cancelHealingPayload(node:any){if(node.nativeHealingPayload)retire(node.nativeHealingPayload);}
export function healingPayloadActive(p:any){return !p.nativeHealingPayload||!p.nativePayloadOwner?.retired;}
export function retireHealingPayload(session:any,instance:string){
    const effect=session.healingPayloads?.get(instance);if(!effect)return {retired:false};retire(effect);return {retired:true};
}
export function confirmedPayloadRecovery(session:any,request:any){
    const effect=session.healingPayloads?.get(request.instance),rule=effect?.rule.DependentRecovery;
    if(!effect||!rule||!effect.applied||effect.retired||request.origin!==effect.origin||request.target!==effect.target||
        request.profile!==rules.Profile||typeof request.receipt!=="string"||!request.receipt||request.receipt.length>128||
        !Number.isInteger(request.nominal)||request.nominal<0||request.nominal>0xFFFFFF||
        !Number.isInteger(request.effective)||request.effective<0||request.effective>request.nominal)
        throw Error("Dependent recovery requires its original confirmed friendly healing receipt");
    const fingerprint=JSON.stringify([request.receipt,request.nominal,request.effective]);
    if(effect.dependentReceipt){if(effect.dependentReceipt.fingerprint!==fingerprint)throw Error("Dependent recovery receipt identity changed");return {...effect.dependentReceipt.result,duplicate:true};}
    let result:any={supported:false,amount:0,reason:"Dependent recovery applies only to another actual party recipient."};
    if(effect.partyMember&&!effect.selfTarget){
        result=request.nominal===request.effective&&request.effective>0?
            {supported:true,amount:Math.floor(request.effective*rule.Percent/100),reason:rule.Rounding}:
            {supported:false,amount:0,reason:"Nominal versus effective overheal dependency is not established by this profile."};
    }
    effect.dependentReceipt={fingerprint,result};return result;
}
export function healingPayloadState(session:any){
    return [...(session.healingPayloads?.values()??[])].map(payloadState);
}
function payloadState(e:any){
    return {profile:rules.Profile,instance:e.instance,origin:e.origin,target:e.target??null,...(e.area?{area:true,targets:e.recipients.map((r:any)=>r.target)}:{}),actionId:e.rule.ActionId,
        applied:e.applied,retired:e.retired,hot:e.hot?{resource:e.hot.Resource,statusId:e.hot.StatusId,remaining:e.resources.get(e.hot.Resource).pendingChange?.timeTillEvent??0,value:e.resources.get(e.hot.Resource).availableAmount()}:null,
        companions:e.rule.Companions.map((c:any)=>({resource:c.Resource,statusId:c.StatusId,remaining:e.resources.get(c.Resource).pendingChange?.timeTillEvent??0,value:e.resources.get(c.Resource).availableAmount()}))};
}
