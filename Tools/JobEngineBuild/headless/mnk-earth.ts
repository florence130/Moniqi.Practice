import rule from "../../../Sources/Combat/Rules/cn-2026.10.06/mnk-earth.json";
import mnk100 from "../../../Sources/Combat/Rules/cn-2026.10.06/mnk100.json";
import { Event,OverTimeBuff } from "../../../Sources/Combat/External/xivintheshell/src/Game/Resources";
import { getAllSkills } from "../../../Sources/Combat/External/xivintheshell/src/Game/Skills";
import { captureGrants } from "./native-grants";
import { captureReceivedHealing } from "./received-healing";
import { skillNode } from "../../../Sources/Combat/External/xivintheshell/src/Controller/Record";
export function earthGroups(session:any,game:any){return session.ownedMnkEarth&&game.job==="MNK"&&(game.config.level<=rule.MaximumNativeLevel||session.ownedMnk100||session.selectedMonkEarth100)?
    [{isHealing:true,groupedEffects:[{effectName:"EARTHS_RESOLVE",appliedBy:["RIDDLE_OF_EARTH"]}]}]:[];}
export function initializeEarth(session:any){
    const game=session.game;game.nativeMnkEarth=session.ownedMnkEarth&&game.job==="MNK"&&(game.config.level<=rule.MaximumNativeLevel||session.ownedMnk100||session.selectedMonkEarth100);
    game.nativeMnk100=session.ownedMnk100;
    game.nativeMnkEarthRule=session.ownedMnk100||session.selectedMonkEarth100?{...rule,Profile:mnk100.EarthProfile,MaximumNativeLevel:100}:rule;
    if(game.nativeMnkEarth)game.resources.set(new OverTimeBuff("EARTHS_RESOLVE",1,0));
}
export function earthIncoming(session:any,request:any){
    const game=session.game;if(!game.nativeMnkEarth||request.profile!==game.nativeMnkEarthRule.Profile||typeof request.receipt!=="string"||!request.receipt||
        !Number.isFinite(request.time)||request.time<game.getDisplayTime()||request.time>game.getDisplayTime()+30||
        !Number.isInteger(request.healthDamage)||request.healthDamage<=0||request.protected)throw Error("MNK Earth requires current confirmed health damage");
    const grant=session.nativeGrants?.get("RIDDLE_OF_EARTH:self"),node=session.nodes.get(request.origin);
    if(!grant||grant.sequence!==request.origin||!node||node.nativeCancelled)return {triggered:false};
    session.earthReceipts??=new Map();const fingerprint=JSON.stringify(request),old=session.earthReceipts.get(request.receipt);
    if(old){if(old!==fingerprint)throw Error("MNK Earth receipt changed");return {triggered:false,duplicate:true};}
    if(session.earthReceipts.size>=16384)throw Error("MNK Earth receipt retention reached");session.earthReceipts.set(request.receipt,fingerprint);
    const apply=()=>{
        if(!game.hasResourceAvailable("RIDDLE_OF_EARTH"))return false;
        const skill:any=getAllSkills("MNK").get("RIDDLE_OF_EARTH");
        const reaction:any=skillNode("RIDDLE_OF_EARTH");reaction.nativeSequence=request.origin;reaction.setHealTargetCount(1);
        node.nativeReceivedTargets=[node.nativeReceivedOwner];
        game.addHoTPotencies({node:reaction,skillName:"RIDDLE_OF_EARTH",effectName:"EARTHS_RESOLVE",speedStat:"sks",tickPotency:rule.ResolvePotency,modifiers:skill.jobHealingPotencyModifiers(game)},rule.ResolveDuration);
        for(const p of reaction.getHotPotencies("EARTHS_RESOLVE")){p.nativeOrigin=request.origin;captureReceivedHealing(session,p);}
        captureGrants(session,game,node,()=>game.applyHoT("EARTHS_RESOLVE",reaction,rule.ResolveDuration));
        return true;
    };
    if(request.time>game.getDisplayTime()){game.addEvent(new Event("confirmed MNK Earth injury",request.time-game.getDisplayTime(),apply));return {triggered:false,queued:true};}
    return {triggered:apply()};
}
