import { numericTiming } from "./numeric-timing";
import { PotencyModifierType } from "../../../Sources/Combat/External/xivintheshell/src/Game/Potency";
import { partyBuffs } from "./party-effects";
import { petNumeric } from "./pet-numeric";
import { LIMIT_BREAK_ACTIONS } from "../../../Sources/Combat/External/xivintheshell/src/Game/Data/Shared/LimitBreak";

import { encounterFactors } from "./encounter-target-effects";

export const numericProfiles: Record<string,number> = {
    "cn-2026.10.06-numeric80-v1":80,
    "cn-2026.10.06-numeric90-v1":90,
    "cn-2026.10.06-numeric100-v1":100,
};

export function ownedNumericSession(session: any): boolean {
    const level = session.game.config.level;
    return session.game.nativePartyOwned === true && [80, 90, 100].includes(level) &&
        numericProfiles[session.numericProfile] === level;
}

export function validateNumericProfile(profile: unknown, level: number): string | undefined {
    if(profile===undefined)return undefined;
    if(typeof profile!=="string"||numericProfiles[profile]!==level)
        throw Error("Numeric inputs require an explicit matching versioned level profile");
    return profile;
}

export function validateHealingProfile(profile:unknown,level:number,numericProfile:string|undefined):string|undefined {
    if(profile===undefined)return undefined;
    if(!numericProfile||profile!==`cn-2026.10.06-healing${level}-v1`||![80,90,100].includes(level))
        throw Error("Healing settlement requires an explicit matching numerical and healing profile");
    return profile as string;
}

function healingPartyModifiers(session:any,p:any,own:any[],markers:any[]) {
    return [...partyBuffs(session,p.snapshotTime,own,undefined,markers,true).values()]
        .filter((m:any)=>m.kind==="critDirect").map((m:any)=>({...m,dhBonus:0}));
}

export function healingCriticalBonus(session:any,p:any,markers:any[]):number {
    if(!session.healingProfile||!p||p.snapshotTime===undefined)return 0;
    const own=p.getDisplayedModifiers();
    return [...own,...healingPartyModifiers(session,p,own,markers)]
        .filter((m:any)=>m.kind==="critDirect").reduce((sum:number,m:any)=>sum+m.critBonus,0);
}

export function numericTargets(session:any,p:any,own:any[],targetSpecific:Map<number,any[]>|undefined,
    includeParty:boolean,markers:any[]) {
    if(!session.numericProfile)return null;
    const petInput=petNumeric(session,p);
    const targets=p.targetList.length?p.targetList:Array.from({length:p.targetCount},(_,i)=>i+1);
    return targets.map((target:number,index:number)=>{
        const modifiers=[...own,...(targetSpecific?.get(target)??[])];
        if(includeParty&&p.snapshotTime!==undefined)
            modifiers.push(...partyBuffs(session,p.snapshotTime,modifiers,target,markers).values());
        if(!includeParty&&session.healingProfile&&p.snapshotTime!==undefined)
            modifiers.push(...healingPartyModifiers(session,p,modifiers,markers));
        let additive=0,critBonus=0,directBonus=0,forceCritical=false,forceDirect=false,noCriticalDirect=false;
        let pet=!!petInput,tincture=false,independentHitsRequired=false;
        const factors:any[]=[];
        for(const m of modifiers){
            const source=session.barrageProfile&&m.source===PotencyModifierType.BARRAGE?"barrage":String(m.source??m.buffType??"party");
            if(petInput&&m.source===PotencyModifierType.PET)continue;
            if(petInput&&m.source===PotencyModifierType.DARKSIDE)throw Error("Living Shadow cannot inherit Darkside");
            if(m.source===PotencyModifierType.POT){tincture=true;continue;}
            if(m.source===PotencyModifierType.AUTO_CDH){forceCritical=true;forceDirect=true;continue;}
            if(m.source===PotencyModifierType.AUTO_CRIT||m.source===PotencyModifierType.LIFE_SURGE){forceCritical=true;continue;}
            if(m.source===PotencyModifierType.NO_CDH){noCriticalDirect=true;continue;}
            if(m.source===PotencyModifierType.PET||m.source===PotencyModifierType.BUNSHIN)pet=true;
            if(m.source===PotencyModifierType.BARRAGE&&m.kind==="multiplier")independentHitsRequired=true;
            if(m.kind==="adder")additive+=m.additiveAmount;
            else if(m.kind==="multiplier")factors.push({source,factor:m.potencyFactor});
            else if(m.kind==="critDirect"){critBonus+=m.critBonus;directBonus+=m.dhBonus;}
            else throw Error("Unknown numeric modifier kind");
        }
        // Installed CN descriptions specify 50% remaining potency for SMN pet
        // area attacks. Keep the upstream 60% reduction on unselected paths.
        const smnArea=petInput?.kind==="summoner"&&![7428,16519,36993].includes(petInput.actionId);
        const falloff=p.targetList.length&&index>0?(smnArea ? .5 : 1-(p.falloff??1)):1;
        if(includeParty&&!(p.sourceSkill in LIMIT_BREAK_ACTIONS))factors.push(...encounterFactors(session,p,target));
        const effectivePotency=p.base+additive;
        const timing=numericTiming(session.numericProfile,p.sourceSkill,p.sourceTime,p.snapshotTime,p.applicationTime,session.bardProfile ?? session.edenAutoTiming);
        if(![effectivePotency,critBonus,directBonus,falloff,...factors.map(f=>f.factor),...Object.values(timing)].every(Number.isFinite)||
            effectivePotency<0||effectivePotency>100000||falloff<0||falloff>1||factors.some(f=>f.factor<0||f.factor>100)||
            timing.applicationTime+1e-9<timing.snapshotTime||timing.applicationTime+1e-9<timing.sourceTime)
            throw Error("Invalid numeric inputs or timing order: "+JSON.stringify({skill:p.sourceSkill,effectivePotency,critBonus,directBonus,falloff,factors,timing}));
        if(noCriticalDirect&&(forceCritical||forceDirect))throw Error("Contradictory guaranteed-hit modifiers");
        // SGE.ts stores Kardia on the spell's HoT list but resolves exactly one
        // direct heal on application. Keep its recipient identity and timing.
        const kardia=!includeParty&&session.ownedFriendlyLinks&&session.game.job==="SGE"&&
            p.nativeFriendlyLink?.resource==="KARDIA"&&p.nativeOverTime==="KARDION"&&!p.nativePeriodic;
        return {profile:session.numericProfile,target,component:petInput?"pet":p.sourceSkill in LIMIT_BREAK_ACTIONS?"limit-break":p.sourceSkill==="ATTACK"?"auto":p.nativeOverTime&&!kardia?"periodic":"direct",
            ...(session.encounterTargetProfile?{encounterTargetSnapshot:{profile:session.encounterTargetProfile,revision:p.nativeEncounterTargetRevision}}:{}),
            ...(petInput?{pet:petInput}:{}),
            ...(p.nativePeriodic?{periodic:{...p.nativePeriodic}}:{}),
            ...(p.nativeAutoNumeric?{autoAttack:{...p.nativeAutoNumeric}}:{}),
            ...(session.attributeFrames?{attributeRevision:p.nativeAttributeRevision}:{}),
            basePotency:p.base,additivePotency:additive,effectivePotency,
            factors,falloff,criticalRateBonus:critBonus,directRateBonus:directBonus,
            forceCritical,forceDirect,canCritical:!noCriticalDirect,canDirect:includeParty&&!noCriticalDirect,
            petModifier:pet,independentHitsRequired,tinctureRequiresAttributeProfile:tincture,timing,
            attributes:{criticalHit:p.config.criticalHit,directHit:p.config.directHit,determination:p.config.determination,
                skillSpeed:p.config.skillSpeed,spellSpeed:p.config.spellSpeed}};
    });
}
