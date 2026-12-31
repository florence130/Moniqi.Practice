import legacy from "../../../Sources/Combat/Rules/cn-2026.10.06/pet-commands.json";
import effects from "../../../Sources/Combat/Rules/cn-2026.10.06/pet-command-effects.json";
import barriers from "../../../Sources/Combat/Rules/cn-2026.10.06/pet-healer-barriers.json";
const rules:any[]=[...legacy.Rules,...effects.Rules];
export function petCommandRule(session:any,key:string){
    if(!session.ownedPetCommands)return;
    const choices=rules.filter(r=>r.Job===session.game.job&&r.InputKey===key&&session.game.config.level>=r.MinimumLevel);
    return choices.find(r=>session.game.hasResourceAvailable(r.PetResource))??choices[0];
}
export function petCommandReady(session:any,game:any,skill:any){
    if(!session?.ownedPetCommands)return true;
    const choices=effects.Rules.filter(r=>r.Job===game.job&&r.InputKey===skill.name&&game.config.level>=r.MinimumLevel);
    return choices.length===0||choices.some(r=>game.hasResourceAvailable(r.PetResource));
}
export function preparePetCommand(session:any,node:any,request:any){
    const rule=petCommandRule(session,node.info.skillName);if(!rule)return;
    const binding=request.petCommand,grant=session.nativeGrants?.get(rule.PetResource+":self");
    if(!binding||binding.profile!==(rule.ContractProfile??legacy.Profile)||!binding.instance||!grant||binding.petSequence!==grant.sequence||binding.petRevision!==grant.revision||!session.game.hasResourceAvailable(rule.PetResource))throw Error("Pet command lacks its exact current confirmed summon binding");
    node.nativePetCommand={...binding,rule};
}
export function confirmPetCommand(node:any){
    if(node.nativePetCommand?.rule.InitialPolicy==="ack-only"){
        for(const p of [node.getInitialHealingPotency(),node.getInitialPotency()])if(p)p.nativePetPlaceholder=true;
    }
}
function identity(binding:any){const r=binding.rule;return {profile:r.ContractProfile??legacy.Profile,instance:binding.instance,inputActionId:r.InputActionId,effectActionId:r.EffectActionId,petSequence:binding.petSequence,petRevision:binding.petRevision};}
function tag(session:any,node:any,p:any){p.nativeOrigin=node.nativeSequence;p.nativePetCommand=identity(node.nativePetCommand);session.potencies.add(p);}
export function petSnapshot(session:any,game:any,node:any,key:string,snapshot:()=>any,reportApplication:(payload:any)=>void){
    const binding=node.nativePetCommand;if(!binding||binding.rule.EffectKey!==key)return snapshot();
    const make=game.makePetPotency;
    game.makePetPotency=function(...args:any[]){
        const p=make.apply(game,args);tag(session,node,p);
        const rule=barriers.Rules.find(r=>r.Job===binding.rule.JobId&&r.Action===binding.rule.EffectActionId);
        if(rule)p.nativeBarrier={profile:barriers.Profile,actionId:rule.Action,emergencyTactics:false,
            critical:Array.from({length:node.healTargetCount},()=>game.triggersEffect(game.config.critRate)),resource:rule.Resource,contract:"source-confirmed-healing-barrier-v1"};
        return p;
    };
    let apply:any;
    try{apply=snapshot();}finally{game.makePetPotency=make;}
    if(!binding.rule.EffectKind)return apply;
    for(const status of binding.rule.Statuses??[])for(const p of node.getHotPotencies(status.Resource))tag(session,node,p);
    return (g:any)=>{
        apply(g);
        const r=binding.rule;if(r.EffectKind==="heal")return;
        if(r.EffectKind==="channel"&&!g.hasResourceAvailable(r.ChannelResource))return;
        const effect={node,binding,origin:node.nativeSequence,retired:false,applied:true,applicationTime:g.getDisplayTime()};
        session.petCommandEffects??=new Map();if(session.petCommandEffects.size>=4096)throw Error("Pet effect capacity reached");
        session.petCommandEffects.set(binding.instance,effect);
        if(r.EffectKind==="channel"){
            if(session.activePetChannel)session.activePetChannel.retired=true;
            session.activePetChannel=effect;
        }
        reportApplication({skill:r.InputKey,actionId:r.EffectActionId,originSequence:node.nativeSequence,petCommand:identity(binding),applicationTime:effect.applicationTime,sourceTime:node.info.time??g.getDisplayTime(),base:0,targets:[]});
    };
}
export function petBarrierRemaining(game:any,p:any){
    if(p.nativePetCommand&&p.nativeBarrier?.resource)p.nativeBarrier.remaining=game.resources.get(p.nativeBarrier.resource).pendingChange?.timeTillEvent??0;
}
export function petCommandEffectState(session:any){
    return [...(session.petCommandEffects?.values()??[])].map((effect:any)=>({instance:effect.binding.instance,origin:effect.origin,retired:effect.retired,applied:effect.applied,
        statuses:effect.binding.rule.Statuses.map((s:any)=>{const r=session.game.resources.get(s.Resource);return {resource:s.Resource,statusId:s.StatusId,value:effect.retired?0:r.availableAmount(),remaining:effect.retired?0:r.pendingChange?.timeTillEvent??0};})}));
}

export function tagPetChannelPotency(session:any,p:any){
    const effect=session.activePetChannel;if(!session.ownedPetCommands||!effect||effect.retired)return;
    tag(session,effect.node,p);
}
export function retirePetChannel(session:any,instance:string){
    const effect=session.petCommandEffects?.get(instance);if(!effect||effect.binding.rule.EffectKind!=="channel"||effect.retired)return {retired:false};
    effect.retired=true;
    if(session.activePetChannel===effect){
        session.activePetChannel=undefined;
        session.game.tryConsumeResource(effect.binding.rule.ChannelResource,true);
    }
    return {retired:true};
}
