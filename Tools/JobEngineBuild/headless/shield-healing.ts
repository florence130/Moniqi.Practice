import rules from "../../../Sources/Combat/Rules/cn-2026.10.06/percent-barriers.json";
import { skillNode } from "../../../Sources/Combat/External/xivintheshell/src/Controller/Record";
import { getAllSkills } from "../../../Sources/Combat/External/xivintheshell/src/Game/Skills";
import { captureGrants } from "./native-grants";

export function shieldHealingGroups(job:number){
    return rules.Rules.filter(rule=>rule.Job===job&&(rule as any).BreakHealing).map((rule:any)=>({
        // The confirmed depletion reaction applies this effect; the shield cast does not.
        isHealing:true,groupedEffects:[{effectName:rule.BreakHealing.Resource,appliedBy:[]}]}));
}
export function shieldBreakHealing(session:any,status:number,origin:string,count:number,callback:()=>void){
    const rule:any=rules.Rules.find(rule=>rule.Status===status),effect=rule?.BreakHealing,game=session.game;
    if(!effect){callback();return true;}
    if(!Number.isInteger(count)||count<0||count>8)throw Error("Confirmed shield healing requires its frozen party recipient count");
    if(!game.hasTraitUnlocked(effect.Trait)||game.config.level<effect.MinimumLevel||count===0)return false;
    const node=skillNode(effect.Skill);(node as any).nativeSequence=origin;node.setHealTargetCount(count);
    captureGrants(session,game,node,()=>{
        callback();
        const remaining=game.resources.timeTillReady(effect.Resource);
        if(remaining<=0||remaining>effect.Duration+.001)throw Error("Source shield callback did not establish its versioned healing duration");
        game.tryConsumeResource(effect.Resource,true);
        game.addHoTPotencies({node,skillName:effect.Skill,effectName:effect.Resource,speedStat:effect.SpeedStat,
            tickPotency:effect.Potency,modifiers:getAllSkills(game.job).get(effect.Skill)!.jobHealingPotencyModifiers(game)},remaining);
        game.applyHoT(effect.Resource,node,remaining);
    });
    return true;
}
