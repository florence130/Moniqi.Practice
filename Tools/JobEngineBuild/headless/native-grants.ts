import { getAllResources } from "../../../Sources/Combat/External/xivintheshell/src/Game/Resources";
import { RESOURCES, STATUSES } from "../../../Sources/Combat/External/xivintheshell/src/Game/Data";
import { BuffType } from "../../../Sources/Combat/External/xivintheshell/src/Game/Common";
import { actionData } from "./action-data";
import { groundInputAlias } from "./ground-effects";
import { ownedNumericSession } from "./numeric-inputs";
import { buffInfos } from "../../../Sources/Combat/External/xivintheshell/src/Game/Buffs";
const normalize=(name:string)=>name.replace(/^Card - /,"").replace(/[^a-z0-9]/gi,"").toUpperCase();
const partyResourceIds=new Map(buffInfos.map(info=>[normalize(info.name),info.statusId]));
const minuetId=partyResourceIds.get(normalize(BuffType.WanderersMinuet));
const finaleId=partyResourceIds.get(normalize(BuffType.RadiantFinale1));

export const edenDanceProfile = "fru-recorded-dnc-finishes-100-v1";

// Only these pinned callbacks apply an action's status outside confirm/application.
// Expiry, recurring ticks, resource regeneration and damage keep their own paths.
const delayedGrants: Record<string,readonly string[]> = {
    PLD: ["gain buff", "apply CoS dot"],
    GNB: ["gain buff"],
    DRG: ["gain buff", "apply chaos thrust dot", "apply chaotic spring dot"],
    SAM: ["gain FUGETSU", "gain FUKA"],
    WAR: ["surging tempest refresh"],
    BRD: ["iron jaws dot refresh"],
    WHM: ["trigger divine aura on divine caress expiry"],
    AST: ["expand earthly star"],
};

function observeDeferredGrants(session:any,game:any,node:any,callback:()=>void){
    const names=delayedGrants[game.job];
    if(!names || !node.nativeSequence)return callback();
    const add=game.addEvent, life=session.sourceLife;
    game.addEvent=function(event:any){
        if(names.includes(event.name)){
            const effect=event.effectFn;
            event.effectFn=()=>{
                if(node.nativeCancelled || session.sourceLife!==life || life?.dead)return;
                captureGrants(session,game,node,effect);
            };
        }
        return add.call(this,event);
    };
    try{callback();}finally{game.addEvent=add;}
}

export function captureGrants(session:any,game:any,node:any,callback:()=>void){
    const owned=ownedNumericSession(session);
    const observed:any[]=[];
    getAllResources(game.job).forEach((info:any,key:any)=>{
        if(info.isCoolDown)return;
        if((RESOURCES as any)[key]?.specialDebuff||game.debuffs.hasAny(key)){
            for(let target=1;target<=16;target++)observed.push({key,target,resource:game.debuffs.get(key,target)});
        }else observed.push({key,target:null,resource:game.resources.get(key)});
    });
    for(const item of observed){item.value=item.resource.availableAmountIncludingDisabled();item.timer=item.resource.pendingChange;item.remaining=item.timer?.timeTillEvent;item.node=item.resource.node;}
    const gained=new Set<string>(), refreshed=new Set<any>();
    const oldGain=game.gainStatus, oldDebuff=game.gainDebuff;
    if(typeof oldGain==="function")game.gainStatus=function(rsc:string,stacks?:number){gained.add(rsc);return oldGain.call(this,rsc,stacks);};
    if(owned && typeof oldDebuff==="function")game.gainDebuff=function(key:string,targets:number[]){
        for(const target of targets)refreshed.add(this.debuffs.get(key,target));
        return oldDebuff.call(this,key,targets);
    };
    try{
        if(owned)observeDeferredGrants(session,game,node,callback);
        else callback();
    }finally{
        if(typeof oldGain==="function")game.gainStatus=oldGain;
        if(owned && typeof oldDebuff==="function")game.gainDebuff=oldDebuff;
    }
    session.nativeGrants??=new Map();session.grantRevision??=0;
    const key=node.info.skillName;
    const actionId=actionData(game.job,key)?.id ?? (owned ? groundInputAlias(game.job,key) ??
        actionData(game.job,session.nodes?.get(node.nativeSequence)?.info.skillName)?.id : null) ?? null;
    for(const item of observed){
        const next=item.resource.availableAmountIncludingDisabled(), timer=item.resource.pendingChange;
        if(next<=0)continue;
        const slot=item.key+":"+(item.target??"self");
        const pet=session.persistentPet;
        // The summon callback already published the revision used by command bindings.
        if(owned && item.target===null && pet?.rule.Resource===item.key && pet.grant.sequence===node.nativeSequence &&
            session.nativeGrants.get(slot)===pet.grant)continue;
        const extended=item.remaining!==undefined && timer?.timeTillEvent>item.remaining;
        // overrideTimer mutates the same Event. Attribute a refresh only to the
        // affected slot, even when another target has the same effect and timer.
        // WAR and VPR also extend timed statuses in place. DARKSIDE is a timed
        // gauge. Never reattribute recurring POLYGLOT or ADDERSGALL timers.
        const reapplied=owned && (refreshed.has(item.resource) ||
            item.node!==node && item.resource.node===node ||
            extended && (item.target!==null || item.key in STATUSES || item.key==="DARKSIDE"));
        const gainedStatus=gained.has(item.key) && (!owned || item.target===null);
        const newTimer=item.timer!==timer && (!owned || timer!=null);
        const danceRefresh=extended && session.edenDanceProfile===edenDanceProfile &&
            ["STANDARD_FINISH", "STANDARD_FINISH_PARTNER", "ESPRIT_PARTNER"].includes(item.key);
        if(!(next>item.value || gainedStatus || newTimer || reapplied || danceRefresh))continue;
        const statusId=item.key==="RADIANT_FINALE"?finaleId:
            owned && game.job==="BRD" && item.key==="WANDERERS_MINUET"?minuetId:
            partyResourceIds.get(normalize((RESOURCES as any)[item.key]?.name??item.key));
        const grant={
            ...(game.job==="SAM" && item.key==="TENGENTSU" && timer ?
                {eyeStart:game.getDisplayTime(),eyeEnd:game.getDisplayTime()+timer.timeTillEvent} : {}),
            sequence:node.nativeSequence,actionId,revision:++session.grantRevision,
            partyStatusId:statusId??null,partyStacks:item.key==="RADIANT_FINALE"?game.resources.get("RADIANT_CODA").availableAmount():
                item.key==="STANDARD_FINISH"?game.resources.get("STANDARD_BONUS").availableAmount():
                owned && item.key==="TECHNICAL_FINISH"?game.resources.get("TECHNICAL_BONUS").availableAmount():next};
        session.nativeGrants.set(slot,grant);
        if(item.target===null&&["MEDITATIVE_BROTHERHOOD","ESPRIT_PARTNER","ESPRIT_TECHNICAL","CIRCLE_OF_SACRIFICE"].includes(item.key)){
            session.partyResourceGrants??=new Map();
            if(session.partyResourceGrants.size>=4096)throw Error("Party resource grant capacity reached");
            const start=game.getDisplayTime();
            session.partyResourceGrants.set(grant.revision,{...grant,resource:item.key,start,end:start+(item.resource.pendingChange?.timeTillEvent??0)});
        }
    }
}
