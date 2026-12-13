import rules from "../../../Sources/Combat/Rules/cn-2026.10.06/friendly-links-v3.json";
import { actionData } from "./action-data";

function configured(session:any){return rules.Rules.filter(r=>r.Job===session.game.job&&session.game.config.level>=r.MinimumLevel);}
export function friendlyLinkCatalog(){return rules;}
export function initializeFriendlyLinks(session:any,owned:boolean){
    session.ownedFriendlyLinks=owned;
    if(!owned)return;
    session.friendlyLinks=new Map();
    for(const rule of configured(session))for(const key of [rule.Resource,rule.RecipientEffect])session.game.tryConsumeResource(key as any,true);
}
export function prepareFriendlyLinkInput(session:any,node:any,request:any){
    if(!session.ownedFriendlyLinks)return;
    const rule=configured(session).find(r=>r.ActionKey===node.info.skillName);
    if(!rule)return;
    const instance=request.friendlyLink?.instance;
    if(typeof instance!=="string"||!instance||instance.length>128)throw Error("A friendly link needs its frozen owned selection identity");
    if(actionData(session.game.job,rule.ActionKey)?.id!==rule.ActionId)throw Error("Friendly link source/native action identity differs");
    node.nativeFriendlySelection={rule,instance};
}
export function cancelFriendlyLinkInput(session:any,node:any){
    if(session.ownedFriendlyLinks&&node.nativeFriendlySelection)node.nativeFriendlyRetired=true;
}
export function friendlyLinkApplicationAllowed(node:any){return !node.nativeFriendlyRetired;}
export function friendlyLinkApplication(session:any,node:any){
    const selection=node.nativeFriendlySelection;
    if(!selection||node.nativeCancelled||node.nativeFriendlyRetired)return null;
    if(node.nativeFriendlyApplied)throw Error("A friendly-link selection applied twice");
    node.nativeFriendlyApplied=true;
    const current={instance:selection.instance,originSequence:node.nativeSequence,resource:selection.rule.Resource};
    session.friendlyLinks.set(selection.rule.Resource,current);
    return {skill:node.info.skillName,actionId:selection.rule.ActionId,originSequence:node.nativeSequence,
        applicationTime:session.game.getDisplayTime(),friendlyLink:{profile:rules.Profile,...current}};
}
export function captureFriendlyLinkHealing(session:any,node:any){
    if(!session.ownedFriendlyLinks)return;
    for(const rule of configured(session))for(const potency of node.getHotPotencies(rule.RecipientEffect))
        potency.nativeFriendlyResource=rule.Resource;
}
export function resolveFriendlyLinkHealing(session:any,potency:any){
    if(!session.ownedFriendlyLinks||!potency.nativeFriendlyResource)return true;
    const current=session.friendlyLinks.get(potency.nativeFriendlyResource);
    if(!current)return false;
    potency.nativeFriendlyLink={profile:rules.Profile,...current};
    return true;
}
export function retireFriendlyLink(session:any,request:any){
    if(!session.ownedFriendlyLinks)throw Error("The source session does not own friendly links");
    const rule=configured(session).find(r=>r.Resource===request.resource);
    if(!rule||typeof request.instance!=="string")throw Error("Unknown owned friendly-link retirement");
    const current=session.friendlyLinks.get(rule.Resource);
    if(!current||current.instance!==request.instance)return {retired:false};
    session.friendlyLinks.delete(rule.Resource);
    if(!(request.retainSource===true&&(rule as any).RetainSourceOnRecipientLoss===true))for(const key of [rule.Resource,rule.RecipientEffect])session.game.tryConsumeResource(key as any,true);
    return {retired:true};
}
export function friendlyLinkState(session:any){return [...(session.friendlyLinks?.values()??[])];}
