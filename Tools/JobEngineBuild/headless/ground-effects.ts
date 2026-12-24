import legacy from "../../../Sources/Combat/Rules/cn-2026.10.06/ground-effects.json";
import { Debug } from "../../../Sources/Combat/External/xivintheshell/src/Game/Common";

import fields from "../../../Sources/Combat/Rules/cn-2026.10.06/ground-fields.json";
const rules:any={Rules:[...legacy.Rules,...fields.Rules]};
const valid=(value:any)=>typeof value==="string"&&value.length>0&&value.length<=128;
export function groundInputAlias(job:string,key:string){return rules.Rules.find(rule=>rule.Job===job&&rule.PopKey===key)?.PopInputAction??null;}
export function groundEffectAlias(job:string,key:string){return rules.Rules.find(rule=>rule.Job===job&&(rule.PopKey===key||rule.TriggerKey===key))?.HealingAction??null;}
export function prepareGroundInput(session:any,node:any,action:string,instance:any){
    if(!session.ownedGround)return;
    const placement=rules.Rules.find(rule=>rule.Job===session.game.job&&rule.PlacementKey===action);
    if(placement){if(!valid(instance))throw Error("A source-owned ground placement requires its actual native instance identity");node.nativeGroundInstance=instance;}
    const pop=rules.Rules.find(rule=>rule.Job===session.game.job&&rule.PopKey===action);
    if(pop){const current=session.groundEffects?.get(pop.Resource);if(!current?.confirmed)throw Error("The ground dismissal has no confirmed original placement");node.nativeGroundInstance=current.instance;}
}
export function confirmGroundEffect(session:any,request:any){
    const node=session.nodes.get(request.origin),rule=rules.Rules.find(rule=>rule.Job===session.game.job&&rule.PlacementKey===node?.info.skillName);
    if(!session.ownedGround||!rule||!valid(request.instance)||node.nativeGroundInstance!==request.instance||!session.sequence.get(request.origin)?.receipt.accepted)
        throw Error("Native ground confirmation does not identify an accepted source placement");
    session.groundEffects??=new Map();const prior=session.groundEffects.get(rule.Resource);
    if(prior?.instance===request.instance)return {confirmed:true,duplicate:true};
    const remaining=session.game.resources.timeTillReady(rule.Resource);
    if(remaining<=0||!session.game.hasResourceAvailable(rule.Resource))throw Error("The source ground resource expired before native confirmation");
    session.groundEffects.set(rule.Resource,{instance:request.instance,confirmed:true,expires:session.game.getDisplayTime()+remaining,count:0});
    return {confirmed:true};
}
export function groundRecipients(session:any,request:any){
    const current=session.groundEffects?.get(request.resource);
    if(!current||current.instance!==request.instance||!Number.isInteger(request.count)||request.count<0||request.count>8)
        throw Error("Ground recipient projection requires its exact confirmed placement and bounded party count");
    current.count=request.count;return {projected:true};
}
export function retireGroundEffect(session:any,request:any){
    const current=session.groundEffects?.get(request.resource);
    if(!current||current.instance!==request.instance)return {retired:false};
    current.confirmed=false;current.count=0;return {retired:true};
}
export function groundTargetCount(session:any,resource:string,node:any){
    if(!session.ownedGround)return node?.healTargetCount??session.bellTargets??1;
    const current=session.groundEffects?.get(resource);
    return current?.confirmed&&current.instance===node?.nativeGroundInstance?current.count:0;
}
export function tagGroundHealing(session:any,p:any,resource:string,node:any,origin?:string){
    if(!session.ownedGround)return true;
    const current=session.groundEffects?.get(resource);
    // The source decrements the timer and advances the display clock separately.
    // Treat their shared expiry tick as one instant, just as GameState.tick does.
    if(!current?.confirmed||current.instance!==node?.nativeGroundInstance||current.expires+Debug.epsilon<session.game.getDisplayTime()||(node.nativeGroundCount??current.count)===0)
    {p.nativeGroundSuppressed=true;return false;}
    p.nativeGround={resource,instance:current.instance};p.nativeOrigin=origin??("ground:"+current.instance);return true;
}
export function tagGroundInputHealing(session:any,skill:any,node:any){
    const rule=rules.Rules.find(rule=>rule.Job===session.game.job&&rule.PopKey===skill.name),potency=node.getInitialHealingPotency();
    if(rule&&potency)tagGroundHealing(session,potency,rule.Resource,node,node.nativeSequence);
}
