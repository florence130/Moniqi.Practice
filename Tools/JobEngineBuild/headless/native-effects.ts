import { actionData } from "./action-data";
import { PotencyModifierType } from "../../../Sources/Combat/External/xivintheshell/src/Game/Potency";
import rules from "../../../Sources/Combat/Rules/cn-2026.10.06/healer-barriers-v2.json";

export function nativeConfirm(game:any,skill:any,node:any,confirm:()=>void,criticalRateBonus=0) {
    const rule=rules.Rules.find(rule=>rule.Action===actionData(game.job,skill.name)?.id&&rule.Job===({SCH:28,SGE:40} as any)[game.job]);
    const potency=node.getInitialHealingPotency();
    if(!rule||!potency){confirm();return;}
    const emergencyTactics=rule.EmergencyTactics&&game.hasResourceAvailable("EMERGENCY_TACTICS");
    const forced=potency.getDisplayedModifiers().some((modifier:any)=>modifier.source===PotencyModifierType.AUTO_CRIT);
    let observed:boolean|undefined;
    const original=game.triggersEffect;
    game.triggersEffect=function(chance:number,alwaysRoll:boolean=false){
        const result=original.call(game,chance===game.config.critRate?Math.min(1,chance+criticalRateBonus):chance,alwaysRoll);
        if(chance===game.config.critRate)observed=result;
        return result;
    };
    try{confirm();}finally{game.triggersEffect=original;}
    const critical=Array.from({length:node.healTargetCount},(_,index)=>forced?true:index===0&&observed!==undefined?observed:game.triggersEffect(Math.min(1,game.config.critRate+criticalRateBonus)));
    potency.nativeBarrier={profile:rules.Profile,actionId:rule.Action,emergencyTactics,critical,resource:(rule as any).Resource??null,
        contract:"source-confirmed-healing-barrier-v1"};
}
