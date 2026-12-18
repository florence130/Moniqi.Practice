import { actionData } from "./action-data";
import { ownedNumericSession } from "./numeric-inputs";

// Only actions handled by the shared utility consumer belong here. Shield
// Bash damage is a separate potency. This event carries only the utility hit.
const targets = new Map<string,string>([
    ["LOW_BLOW","enemy"], ["SHIELD_BASH","enemy"], ["RESCUE","party"],
]);

export function prepareUtility(session:any,node:any) {
    const skill=node.info.skillName, targetKind=targets.get(skill);
    if(!targetKind || !ownedNumericSession(session))return;
    const actionId=actionData(session.game.job,skill)?.id;
    if(!Number.isInteger(actionId) || actionId<=0)throw Error("Missing utility action identity");
    node.nativeUtility={life:session.sourceLife,skill,actionId,targetKind};
}

export function utilityApplication(session:any,node:any) {
    const input=node.nativeUtility;
    if(!input || input.applied || node.nativeCancelled || input.life!==session.sourceLife || session.sourceLife?.dead)return;
    input.applied=true;
    // The host owns the actor tokens bound to this sequence.
    return {numericProfile:session.numericProfile,skill:input.skill,actionId:input.actionId,
        targetKind:input.targetKind,originSequence:node.nativeSequence,applicationTime:session.game.getDisplayTime()};
}
