import rules from "../../../Sources/Combat/Rules/cn-2026.10.06/conditional-healing.json";
import { Potency } from "../../../Sources/Combat/External/xivintheshell/src/Game/Potency";
import { Aspect } from "../../../Sources/Combat/External/xivintheshell/src/Game/Common";
import { Event } from "../../../Sources/Combat/External/xivintheshell/src/Game/Resources";
import { getAllSkills } from "../../../Sources/Combat/External/xivintheshell/src/Game/Skills";

const ruleFor=(session:any,key:string)=>rules.Rules.find(r=>r.Job===session.game.job&&r.ActionKey===key&&session.game.config.level>=((r as any).MinLevel??1));
export function deferConditionalHealing(session:any,p:any){
    if(!session.ownedConditional||p.nativeConditional||!ruleFor(session,p.sourceSkill))return false;
    const node=session.nodes.get(p.nativeOrigin);
    if(!node||node.info.skillName!==p.sourceSkill)throw Error("Conditional healing lost its original accepted input");
    node.nativeDeferredHealing=p;return true;
}
export function captureConditionalApplication(session:any,node:any,afterApplicationEvents=false){
    const rule=ruleFor(session,node.info.skillName);
    if(!session.ownedConditional||!rule||session.cancelledConditionalInputs?.has(node.nativeSequence))return;
    session.conditionalHeals??=new Map();
    const instance="conditional:"+node.nativeSequence;
    if(session.conditionalHeals.has(instance))return;
    if(session.conditionalHeals.size>=4096)throw Error("Conditional healing retention capacity reached");
    const game=session.game,resource=game.resources.get(rule.Resource);
    const remaining=resource.pendingChange?.timeTillEvent??0;
    if((resource.availableAmount()<=0||remaining<=0)&&!afterApplicationEvents){
        game.addEvent(new Event("capture conditional application resources",0,()=>captureConditionalApplication(session,node,true)));return;
    }
    if(resource.availableAmount()<=0||remaining<=0)throw Error("Conditional application requires its original timed resource");
    let potency=node.nativeDeferredHealing;
    if(!potency){
        if(rule.AddedHealingPotency===null)throw Error("Original conditional healing potency is missing");
        const skill:any=getAllSkills(game.job).get(rule.ActionKey),now=game.getDisplayTime();
        potency=new Potency({config:game.config,sourceTime:now,sourceSkill:rule.ActionKey,aspect:Aspect.Other,
            basePotency:rule.AddedHealingPotency,snapshotTime:now,description:"versioned delayed healing",healTargetCount:1,falloff:0});
        potency.addModifiers(...skill.jobHealingPotencyModifiers(game));
    }
    const companions=((rule as any).Companions??[]).map((entry:any)=>{
        const resource=game.resources.get(entry.Resource),duration=resource.pendingChange?.timeTillEvent??0;
        if(resource.availableAmount()<=0||duration<=0)throw Error("Conditional companion requires its original timed resource");
        const effective=Math.min(duration,entry.MaximumNativeDuration??duration);
        if(effective<duration)resource.overrideTimer(game,effective);
        return {resource:entry.Resource,statusId:entry.StatusId,end:game.getDisplayTime()+effective};
    });
    const effect:any={instance,origin:node.nativeSequence,resource:rule.Resource,actionId:rule.ActionId,companions,
        start:game.getDisplayTime(),end:game.getDisplayTime()+remaining,confirmed:false,finished:false,retired:false,potency,rule};
    session.conditionalHeals.set(instance,effect);
    game.addEvent(new Event("confirmed conditional healing expiry",remaining,()=>release(session,effect)));
}
function release(session:any,effect:any){
    if(!effect.confirmed||effect.finished||effect.retired)return false;
    effect.finished=true;
    session.game.tryConsumeResource(effect.resource,true);
    effect.potency.nativeConditional={instance:effect.instance,origin:effect.origin,resource:effect.resource};
    effect.potency.nativeOrigin=effect.origin;
    session.resolveConditionalHealing(effect.potency);
    return true;
}
function threshold(effect:any,health:number,maximum:number){
    const rule=effect.rule;if(rule.HealthNumerator===0)return false;
    return rule.HealthInclusive?health*rule.HealthDenominator<=maximum*rule.HealthNumerator:
        health*rule.HealthDenominator<maximum*rule.HealthNumerator;
}
function healthValid(health:any,maximum:any){
    if(!Number.isInteger(health)||!Number.isInteger(maximum)||health<0||maximum<=0||maximum>4294967295||health>maximum)
        throw Error("Conditional healing needs bounded confirmed target HP");
}
export function confirmConditionalHealing(session:any,request:any){
    const effect=session.conditionalHeals?.get(request.instance);
    if(!effect||effect.origin!==request.origin||effect.retired||effect.end<=session.game.getDisplayTime())
        throw Error("Conditional confirmation does not own a current source application");
    healthValid(request.health,request.maximum);
    if(effect.confirmed)return {confirmed:true,duplicate:true};
    effect.confirmed=true;
    return {confirmed:true,triggered:request.health>0&&threshold(effect,request.health,request.maximum)?release(session,effect):false};
}
export function observeConditionalDamage(session:any,request:any){
    const effect=session.conditionalHeals?.get(request.instance);
    if(!effect||effect.origin!==request.origin||!effect.confirmed||effect.finished||effect.retired)return {observed:false};
    healthValid(request.health,request.maximum);
    if(typeof request.receipt!=="string"||!request.receipt||!Number.isFinite(request.time)||
        request.time<session.game.getDisplayTime()||request.time>session.game.getDisplayTime()+30)throw Error("Conditional damage requires its current source event time");
    session.conditionalReceipts??=new Map();const key=request.instance+":"+request.receipt,fingerprint=JSON.stringify(request);
    const prior=session.conditionalReceipts.get(key);
    if(prior){if(prior!==fingerprint)throw Error("Conditional receipt changed its frozen payload");return {observed:false,duplicate:true};}
    if(session.conditionalReceipts.size>=16384)throw Error("Conditional damage retention capacity reached");
    session.conditionalReceipts.set(key,fingerprint);
    const apply=()=>{if(request.health>0&&threshold(effect,request.health,request.maximum))release(session,effect);};
    if(request.time>session.game.getDisplayTime())session.game.addEvent(new Event("confirmed conditional damage",request.time-session.game.getDisplayTime(),apply));
    else apply();
    return {observed:true};
}
export function retireConditionalHealing(session:any,request:any){
    const effect=session.conditionalHeals?.get(request.instance);
    if(!effect||effect.origin!==request.origin)return {retired:false};
    effect.retired=true;return {retired:true};
}
export function cancelConditionalInput(session:any,sequence:string){
    session.cancelledConditionalInputs??=new Set();session.cancelledConditionalInputs.add(sequence);
    for(const effect of session.conditionalHeals?.values()??[])if(effect.origin===sequence)effect.retired=true;
}
export function conditionalHealingState(session:any){
    return [...(session.conditionalHeals?.values()??[])].map(({potency,rule,...effect}:any)=>effect);
}
