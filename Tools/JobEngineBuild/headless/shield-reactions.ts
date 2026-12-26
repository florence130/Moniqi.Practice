import { dsrShakeRule,dsrShakeShieldRegistration } from "./dsr-war-shake";
import { divineVeil90Profile,divineVeilRegistration } from "./healing-payloads";
import { getAllSkills, getAutoReplacedSkillName } from "../../../Sources/Combat/External/xivintheshell/src/Game/Skills";
import traits from "../../../Sources/Combat/cn-sge-traits-20261026.json";
import rules from "../../../Sources/Combat/Rules/cn-2026.10.06/healer-barriers-v2.json";
import percentRules from "../../../Sources/Combat/Rules/cn-2026.10.06/percent-barriers.json";
import { actionData } from "./action-data";
import { shieldBreakHealing } from "./shield-healing";
import { Modifiers } from "../../../Sources/Combat/External/xivintheshell/src/Game/Potency";

import comboRules from "../../../Sources/Combat/Rules/cn-2026.10.06/combo-barriers.json";
const addersting=traits.Traits.find(trait=>trait.TraitId===373);
if(!addersting||traits.GameVersion!=="2026.10.06.0000.0000")throw Error("Missing versioned CN Addersting trait evidence");
if(percentRules.Profile!=="cn-2026.10.06-percent-barriers-v2"||percentRules.GameVersion!==traits.GameVersion)
    throw Error("Missing versioned native percent barrier contract");
function storage(session:any){session.nativeShields??=new Map();session.shieldBreaks??=new Map();}
function validId(value:any){return typeof value==="string"&&value.length>0&&value.length<=128;}
function resource(status:number,session?:any){
    if(status===1362&&session?.divineVeil90Profile===divineVeil90Profile)return "DIVINE_VEIL";
    return status===1457&&dsrShakeRule(session,"SHAKE_IT_OFF")?"SHAKE_IT_OFF": status===2607?"EUKRASIAN_DIAGNOSIS":status===2609?"EUKRASIAN_PROGNOSIS":(rules.Rules.find(rule=>rule.Status===status) as any)?.Resource??percentRules.Rules.find(rule=>rule.Status===status)?.Resource??comboRules.Rules.find(rule=>rule.Status===status)?.Resource??null;}
function owner(session:any,status:number){
    if(status===1362&&session.divineVeil90Profile===divineVeil90Profile)return true;
    if(status===1457&&dsrShakeRule(session,"SHAKE_IT_OFF"))return true;if(comboRules.Rules.some(rule=>rule.JobKey===session.game.job&&rule.Status===status))return true;return rules.Rules.some(rule=>rule.Job===40&&rule.Status===status)?session.game.job==="SGE":
    percentRules.Rules.some(rule=>rule.Status===status&&rule.JobKey===session.game.job);}
function projectRemaining(session:any,key:string){
    const game=session.game;
    const remaining=Math.max(0,...[...session.nativeShields.values()].filter((shield:any)=>!shield.broken&&shield.expires>game.time&&resource(shield.statusId,session)===key).map((shield:any)=>shield.expires-game.time));
    if(remaining<=0){game.tryConsumeResource(key,true);return;}
    // Source resources are scalar; this projects the still-registered native instances after the
    // original POP callback consumes its scalar flag. It does not certify an individual shield.
    const current=game.resources.get(key);current.removeTimer();
    if(current.availableAmountIncludingDisabled()===0)current.gain(1);
    game.enqueueResourceDrop(key,remaining);
}
function eukrasian(status:number){return status===2607||status===2609;}
export function preparePepsis(session:any,node:any,request:any){
    if(request.pepsis==null)return;
    if(session.game.job!=="SGE"||request.action!=="PEPSIS"||!Array.isArray(request.pepsis)||
        request.pepsis.length>8||request.healTargetCount!==Math.max(1,request.pepsis.length))
        throw Error("Invalid Pepsis recipient count or source");
    storage(session);
    // Keep the original indices even if a layer expired between snapshot and confirmation.
    node.nativePepsis=request.pepsis.map((row:any,index:number)=>{
        const shield=session.nativeShields.get(row.instance);
        return shield&&!shield.broken&&eukrasian(row.statusId)&&shield.statusId===row.statusId&&
            row.target===node.nativeReceivedTargets?.[index]&&row.target===shield.target ? row : null;
    });
}
export function capturePepsis(node:any,key:string,p:any){
    const status=key==="EUKRASIAN_DIAGNOSIS"?2607:2609;
    const indices:number[]=[],modifiers=new Map<number,any[]>();
    node.nativePepsis.forEach((row:any,index:number)=>{
        if(row?.statusId!==status)return;
        indices.push(index+1);
        modifiers.set(index+1,[...(row.autophysis?[Modifiers.Autophysis]:[]),...(row.krasis?[Modifiers.Krasis]:[])]);
    });
    if(!indices.length)return;
    p.healTargetCount=node.nativePepsis.length;
    p.nativePepsisTargets=indices;
    p.addTargetSpecificModifiers(modifiers);
    // The source uses this list to defer the direct heal until its application callback.
    node.addHoTPotency(p,"PEPSIS");
    delete p.nativeOverTime;
}
export function confirmPepsis(session:any,request:any){
    const node=session.nodes.get(request.sequence);
    if(!node?.nativePepsis||!session.sequence.get(request.sequence)?.receipt.accepted||node.nativeCancelled)return;
    for(const row of node.nativePepsis){
        if(!row||!request.instances.includes(row.instance))continue;
        const shield=session.nativeShields.get(row.instance);
        if(shield&&shield.target===row.target&&shield.statusId===row.statusId)shield.broken=true;
    }
    projectRemaining(session,"EUKRASIAN_DIAGNOSIS");
    projectRemaining(session,"EUKRASIAN_PROGNOSIS");
}
export function registerConfirmedShield(session:any,request:any){
    storage(session);
    if(!owner(session,request.statusId)||!resource(request.statusId,session))return {registered:false,supported:false};
    if(!validId(request.instance)||!validId(request.origin)||!validId(request.target)||typeof request.self!=="boolean"||
        !Number.isInteger(request.amount)||request.amount<=0||!Number.isFinite(request.duration)||request.duration<=0||request.duration>86400)
        throw Error("Invalid confirmed native shield registration");
    const input=session.sequence.get(request.origin)?.receipt;
    const action=actionData(session.game.job,input?.action)?.id;
    const healer=rules.Rules.some(rule=>rule.Job===40&&rule.Status===request.statusId&&rule.Action===action&&
        ((rule as any).Resource?request.duration<=rule.Duration+.001:rule.Duration===request.duration));
    const percent=percentRules.Rules.some(rule=>rule.Status===request.statusId&&rule.Action===action&&request.duration<=rule.MaximumDuration+.001&&
        session.game.config.level>=rule.MinimumLevel&&(rule.PartyTarget||request.self));
    const combo=comboRules.Rules.some(rule=>rule.JobKey===session.game.job&&rule.Status===request.statusId&&rule.Action===action&&request.self&&
        session.game.config.level>=rule.MinimumLevel&&session.comboHealingInputs?.has(request.origin)&&request.duration===rule.Duration);
    if(!input?.accepted||!(healer||percent||combo||dsrShakeShieldRegistration(session,request,action)||divineVeilRegistration(session,request,action)))
        throw Error("Native shield registration requires a matching accepted source barrier input");
    const fingerprint=JSON.stringify([request.origin,request.target,request.statusId,request.self,request.amount,request.duration]);
    const previous=session.nativeShields.get(request.instance);
    if(previous){if(previous.fingerprint!==fingerprint)throw Error("A native shield instance changed its frozen registration");return {registered:true,duplicate:true};}
    if(session.nativeShields.size>=8192)throw Error("Native shield instance capacity reached");
    if(request.replaceEukrasian===true&&eukrasian(request.statusId)){
        let replacedOther=false;
        for(const shield of session.nativeShields.values()){
            if(shield.broken||shield.target!==request.target||!eukrasian(shield.statusId))continue;
            if(shield.statusId!==request.statusId)replacedOther=true;
            shield.broken=true;
        }
        if(replacedOther)projectRemaining(session,request.statusId===2607?"EUKRASIAN_PROGNOSIS":"EUKRASIAN_DIAGNOSIS");
    }
    session.nativeShields.set(request.instance,{fingerprint,target:request.target,statusId:request.statusId,self:request.self,
        amount:request.amount,expires:session.game.time+request.duration,broken:false});
    projectRemaining(session,resource(request.statusId,session)!);
    return {registered:true};
}
export function confirmedShieldBreak(session:any,request:any){
    storage(session);
    if(!validId(request.receipt)||!validId(request.execution)||!validId(request.instance)||!validId(request.target)||
        !Number.isInteger(request.absorbed)||request.absorbed<=0)throw Error("A confirmed positive native shield consumption is required");
    const fingerprint=JSON.stringify([request.execution,request.instance,request.target,request.statusId,request.absorbed,request.healTargetCount??null]);
    const prior=session.shieldBreaks.get(request.receipt);
    if(prior){if(prior.fingerprint!==fingerprint)throw Error("A shield break receipt changed its frozen payload");return {...prior.result,duplicate:true};}
    if(session.shieldBreaks.size>=16384)throw Error("Shield break receipt capacity reached");
    const shield=session.nativeShields.get(request.instance);
    const result:any={triggered:false,supported:owner(session,request.statusId)&&resource(request.statusId,session)!==null};
    session.shieldBreaks.set(request.receipt,{fingerprint,result});
    if(!result.supported||!shield||shield.broken||shield.expires<=session.game.time||shield.target!==request.target||shield.statusId!==request.statusId||request.absorbed>shield.amount)return result;
    shield.broken=true;
    const key=resource(shield.statusId,session)!;
    const percentRule:any=percentRules.Rules.find(rule=>rule.Status===shield.statusId);
    if(percentRule?.SelfBreakOnly&&!shield.self){projectRemaining(session,key);return result;}
    if(session.game.job==="SGE"&&(shield.statusId===2609&&!shield.self||session.game.config.level<addersting!.Level)){
        projectRemaining(session,key);return result;
    }
    const helperKey=percentRule?.BreakCallback??(shield.statusId===2607?"EUKRASIAN_DIAGNOSIS_POP":shield.statusId===2609?"EUKRASIAN_PROGNOSIS_POP":
        shield.statusId===1178?"THE_BLACKEST_NIGHT_POP":shield.statusId===3686?"TEMPERA_COAT_POP":shield.statusId===2597?"ARCANE_CREST_POP":null);
    if(!helperKey){projectRemaining(session,key);return result;}
    const helper=getAutoReplacedSkillName(session.game.job,helperKey as any,session.game.config.level);
    const callback:any=getAllSkills(session.game.job).get(helper);
    if(!callback)throw Error("The pinned source shield callback is missing");
    result.uncertain=true;
    try{
        const applied=shieldBreakHealing(session,shield.statusId,"shield-break:"+request.receipt,request.healTargetCount,()=>callback.onConfirm(session.game,null));
        projectRemaining(session,key);
        result.triggered=applied;if(applied)result.callback=helper;delete result.uncertain;
    }catch(error){session.faulted=true;throw error;}
    return result;
}
export function retireConfirmedShield(session:any,request:any){
    storage(session);
    if(!validId(request.instance)||!validId(request.target)||!validId(request.conversionOrigin))throw Error("A confirmed shield conversion identity is required");
    const shield=session.nativeShields.get(request.instance),input=session.sequence.get(request.conversionOrigin)?.receipt;
    const conversion:any=percentRules.Rules.find(rule=>rule.Action===actionData(session.game.job,input?.action)?.id&&(rule as any).Conversion?.ConsumedStatus===request.statusId&&owner(session,rule.Status));
    if(!shield||!input?.accepted||!conversion||shield.target!==request.target||shield.statusId!==request.statusId||!shield.self)
        throw Error("No matching source shield instance and accepted conversion input exist");
    if(shield.retiredBy){if(shield.retiredBy!==request.conversionOrigin)throw Error("A shield conversion changed identity");return {retired:true,duplicate:true};}
    if(shield.broken)return {retired:false};
    if(shield.expires<=session.game.time||!session.game.hasResourceAvailable(conversion.Resource)||
        session.nativeGrants?.get(conversion.Resource+":self")?.sequence!==request.conversionOrigin)
        throw Error("The source conversion grant is no longer current");
    shield.broken=true;shield.retiredBy=request.conversionOrigin;projectRemaining(session,resource(shield.statusId,session)!);
    return {retired:true};
}
