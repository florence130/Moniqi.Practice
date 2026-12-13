import rules from "../../../Sources/Combat/Rules/cn-2026.10.06/absolute-healing.json";
import { actionData } from "./action-data";

export function absoluteHealingRule(session:any,key:string){
    if(!session.ownedAbsolute)return undefined;
    return rules.Rules.find(r=>r.Job===session.game.job&&r.ActionKey===key&&session.game.config.level>=r.MinimumLevel);
}
export function captureAbsoluteConfirmation(session:any,skill:any,node:any){
    if(absoluteHealingRule(session,skill.name))node.nativeAbsoluteConfirmTime=session.game.getDisplayTime();
}
export function absoluteHealingApplication(session:any,node:any){
    const rule=absoluteHealingRule(session,node.info.skillName);
    if(!rule||node.nativeCancelled||node.nativeAbsoluteRetired)return null;
    if(node.nativeAbsoluteApplied)throw Error("An absolute healing input applied twice");
    if(actionData(session.game.job,rule.ActionKey)?.id!==rule.ActionId||!node.nativeSequence||!Number.isFinite(node.nativeAbsoluteConfirmTime))
        throw Error("Absolute healing requires its versioned original action and confirmation");
    node.nativeAbsoluteApplied=true;
    return {skill:rule.ActionKey,originSequence:node.nativeSequence,actionId:rule.ActionId,
        absoluteHealing:{profile:rules.Profile,mode:rule.Mode},snapshotTime:node.nativeAbsoluteConfirmTime,
        applicationTime:session.game.getDisplayTime()};
}
