import profile from "../../../Sources/Combat/Rules/cn-2026.10.06/resurrection.json";
import { actionData } from "./action-data";
export function resurrectionRule(s:any,key:string){return s.ownedResurrection?profile.Rules.find(r=>r.Jobs.includes(s.game.job)&&r.ActionKey===key&&s.game.config.level>=r.MinimumLevel):undefined;}
export function confirmResurrection(s:any,skill:any,node:any){if(resurrectionRule(s,skill.name))node.nativeResurrectionConfirm=s.game.getDisplayTime();}
export function applyResurrection(s:any,node:any){
 const rule=resurrectionRule(s,node.info.skillName);if(!rule||node.nativeCancelled||node.nativeResurrectionRetired)return null;
 if(node.nativeResurrectionApplied||!node.nativeSequence||!Number.isFinite(node.nativeResurrectionConfirm)||actionData(s.game.job,rule.ActionKey)?.id!==rule.ActionId)throw Error("Resurrection lost its original source confirmation");
 node.nativeResurrectionApplied=true;return {skill:rule.ActionKey,actionId:rule.ActionId,originSequence:node.nativeSequence,snapshotTime:node.nativeResurrectionConfirm,applicationTime:s.game.getDisplayTime(),resurrection:{profile:profile.Profile,acceptance:profile.Acceptance}};
}
export function confirmedResurrection(s:any,r:any){
 if(!s.ownedResurrection||!r.receipt||!r.target||!Number.isInteger(r.mana)||r.mana<0||r.mana>s.game.resources.get("MANA").maxValue||!Number.isInteger(r.revision)||r.revision<1)throw Error("Resurrection resource feedback needs its exact confirmed native receipt");
 s.resurrectionReceipts??=new Map();const raw=JSON.stringify(r),old=s.resurrectionReceipts.get(r.receipt);if(old){if(old!==raw)throw Error("Resurrection receipt payload changed");return {duplicate:true};}
 if(s.resurrectionReceipts.size>=4096)throw Error("Resurrection receipt retention exhausted");s.resurrectionReceipts.set(r.receipt,raw);s.game.resources.get("MANA").overrideCurrentValue(r.mana);return {confirmed:true};
}
