import profile from "../../../Sources/Combat/Rules/cn-2026.10.06/dispel.json";
import { actionData } from "./action-data";
export function dispelRule(session:any,key:string){return session.ownedDispel?profile.Rules.find(r=>r.Jobs.includes(session.game.job)&&r.ActionKey===key&&session.game.config.level>=r.MinimumLevel):undefined;}
export function confirmDispel(session:any,skill:any,node:any){if(dispelRule(session,skill.name))node.nativeDispelConfirmTime=session.game.getDisplayTime();}
export function applyDispel(session:any,node:any){
    const rule=dispelRule(session,node.info.skillName);if(!rule||node.nativeCancelled||node.nativeDispelRetired)return null;
    if(node.nativeDispelApplied||actionData(session.game.job,rule.ActionKey)?.id!==rule.ActionId||!node.nativeSequence||!Number.isFinite(node.nativeDispelConfirmTime))throw Error("Dispel lost original action confirmation or applied twice");
    node.nativeDispelApplied=true;return {skill:rule.ActionKey,originSequence:node.nativeSequence,actionId:rule.ActionId,dispel:{profile:profile.Profile,maximumRemovals:rule.MaximumRemovals},snapshotTime:node.nativeDispelConfirmTime,applicationTime:session.game.getDisplayTime()};
}
