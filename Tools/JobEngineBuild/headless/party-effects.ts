import { Buff, buffInfos, getBuffInfoByStatusId, BOSS_DEBUFF_STATUS_IDS } from "../../../Sources/Combat/External/xivintheshell/src/Game/Buffs";
import { BuffType } from "../../../Sources/Combat/External/xivintheshell/src/Game/Common";
import { Modifiers } from "../../../Sources/Combat/External/xivintheshell/src/Game/Potency";

// Identity mapping only. Amounts, role-sensitive cards and critical/DH math remain in the source.
const identities:any = {
    ArcaneCircle:["ArcaneCircle"],ArmysPaeon:["ArmysPaeon"],BattleLitany:["BattleLitany"],BattleVoice:["BattleVoice"],
    Brotherhood:["Brotherhood"],ChainStratagem:["ChainStrat"],Devilment:["Devilment"],Divination:["Divination"],
    Dokumori:["Dokumori"],Embolden:["EmboldenMagic"],MagesBallad:["MagesBallad"],
    RadiantFinale1:["RadiantFinaleOneCoda","RadiantFinaleTwoCoda","RadiantFinaleThreeCoda"],
    RadiantFinale2:["RadiantFinaleOneCoda","RadiantFinaleTwoCoda","RadiantFinaleThreeCoda"],
    RadiantFinale3:["RadiantFinaleOneCoda","RadiantFinaleTwoCoda","RadiantFinaleThreeCoda"],
    SearingLight:["SearingLight"],StandardFinish:["SingleStandardFinish","DoubleStandardFinish"],
    StarryMuse:["Starry"],TechnicalFinish:["SingleTechnicalFinish","DoubleTechnicalFinish","TripleTechnicalFinish","QuadrupleTechnicalFinish"],
    WanderersMinuet:["WanderersMinuet"]
};
const sources=new Map<string,Set<number>>(Object.entries(identities).map(([key,names]:any)=>[
    (BuffType as any)[key],new Set(names.map((name:string)=>(Modifiers as any)[name].source))]));
export function partyCatalog(){return {buffs:buffInfos,bossStatusIds:[...BOSS_DEBUFF_STATUS_IDS]};}
export function resolvePartyBuff(statusId:number,stacks?:number){
    if(statusId===2964&&![1,2,3].includes(stacks??0))throw Error("Radiant Finale requires its observed tier");
    const original=getBuffInfoByStatusId(statusId,stacks);
    if(!original)return undefined;
    const info=new Buff(original.name).info;
    if(original.name!==BuffType.StandardFinish)return info;
    if(stacks!==1&&stacks!==2)throw Error("Standard Finish requires its source-confirmed one/two-step tier");
    return {...info,damageFactor:(stacks===1?Modifiers.SingleStandardFinish:Modifiers.DoubleStandardFinish).potencyFactor};
}
export function setPartyEffects(session:any,windows:any[]){
    if(!Array.isArray(windows)||windows.length>16384)throw Error("Invalid party effect capacity");
    session.partyEffects=windows.map(window=>{
        if(!Number.isFinite(window.start)||!Number.isFinite(window.end)||window.end<=window.start||
            !Number.isInteger(window.statusId)||!Number.isInteger(window.stacks)||window.stacks<0)throw Error("Invalid party effect window");
        const info=resolvePartyBuff(window.statusId,window.stacks);
        if(!info)throw Error("Unknown source party effect status");
        const targets=window.targets??null;
        if(BOSS_DEBUFF_STATUS_IDS.has(window.statusId)!==(targets!==null)||targets!==null&&
            (!Array.isArray(targets)||targets.length<1||targets.length>16||new Set(targets).size!==targets.length||targets.some((t:any)=>!Number.isInteger(t)||t<1||t>16)))throw Error("Invalid party effect target scope");
        return {...window,targets,name:info.name};
    });
}
export function partyBuffs(session:any,time:number,modifiers:any[],target:number|undefined,markers:any[],healing=false){
    const old=markers.slice();
    const wanted=(session.partyEffects??[]).filter((window:any)=>(healing||!(window.ownSource===true&&sources.has(window.name)))&&window.start<=time&&time<window.end&&
        (window.targets===null||target!==undefined&&window.targets.includes(target)));
    markers.push(...wanted.map((window:any)=>({time:window.start,duration:window.end-window.start,description:window.name})));
    let buffs:Map<any,any>;
    try{buffs=session.game.getPartyBuffs(time);}finally{markers.splice(0,markers.length,...old);}
    if(healing)for(const [name] of buffs)if(BOSS_DEBUFF_STATUS_IDS.has(new Buff(name).info.statusId))buffs.delete(name);
    for(const [name] of buffs)if(modifiers.some(m=>m.buffType===name||
        name!==BuffType.Embolden&&name!==BuffType.StandardFinish&&sources.get(name)?.has(m.source)))buffs.delete(name);
    // The same native status cannot stack through multiple providers or historical overlapping tiers.
    const statuses=new Set<number>();
    for(const [name] of [...buffs].reverse()){
        const status=new Buff(name).info.statusId;
        if(statuses.has(status))buffs.delete(name);else statuses.add(status);
    }
    const standard=wanted.findLast((window:any)=>window.name===BuffType.StandardFinish);
    if(standard&&buffs.has(BuffType.StandardFinish))
        buffs.set(BuffType.StandardFinish,{...buffs.get(BuffType.StandardFinish),potencyFactor:resolvePartyBuff(standard.statusId,standard.stacks)!.damageFactor});
    return buffs;
}
