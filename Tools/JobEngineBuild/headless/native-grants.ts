import { getAllResources } from "../../../Sources/Combat/External/xivintheshell/src/Game/Resources";
import { RESOURCES } from "../../../Sources/Combat/External/xivintheshell/src/Game/Data";
import { actionData } from "./action-data";
import { buffInfos } from "../../../Sources/Combat/External/xivintheshell/src/Game/Buffs";
const normalize=(name:string)=>name.replace(/^Card - /,"").replace(/[^a-z0-9]/gi,"").toUpperCase();
const partyResourceIds=new Map(buffInfos.map(info=>[normalize(info.name),info.statusId]));

export const edenDanceProfile = "fru-recorded-dnc-finishes-100-v1";

export function captureGrants(session:any,game:any,node:any,callback:()=>void){
    const observed:any[]=[];
    getAllResources(game.job).forEach((info:any,key:any)=>{
        if(info.isCoolDown)return;
        if((RESOURCES as any)[key]?.specialDebuff||game.debuffs.hasAny(key)){
            for(let target=1;target<=16;target++)observed.push({key,target,resource:game.debuffs.get(key,target)});
        }else observed.push({key,target:null,resource:game.resources.get(key)});
    });
    for(const item of observed){item.value=item.resource.availableAmountIncludingDisabled();item.timer=item.resource.pendingChange;item.remaining=item.timer?.timeTillEvent;}
    const gained=new Set<string>();
    const oldGain=game.gainStatus;
    if(typeof oldGain==="function")game.gainStatus=function(rsc:string,stacks?:number){gained.add(rsc);return oldGain.call(this,rsc,stacks);};
    try{callback();}finally{if(typeof oldGain==="function")game.gainStatus=oldGain;}
    session.nativeGrants??=new Map();session.grantRevision??=0;
    for(const item of observed){const next=item.resource.availableAmountIncludingDisabled();if(next>0&&
        (next>item.value||gained.has(item.key)||item.timer!==item.resource.pendingChange||
        session.edenDanceProfile===edenDanceProfile && ["STANDARD_FINISH", "STANDARD_FINISH_PARTNER", "ESPRIT_PARTNER"].includes(item.key) &&
        item.remaining !== undefined && item.resource.pendingChange?.timeTillEvent > item.remaining)){
        const statusId=item.key==="RADIANT_FINALE"?buffInfos.find(info=>info.name==="Radiant Finale (1)")?.statusId:
            partyResourceIds.get(normalize((RESOURCES as any)[item.key]?.name??item.key));
        const grant={
            sequence:node.nativeSequence,actionId:actionData(game.job,node.info.skillName)?.id??null,revision:++session.grantRevision,
            partyStatusId:statusId??null,partyStacks:item.key==="RADIANT_FINALE"?game.resources.get("RADIANT_CODA").availableAmount():
                item.key==="STANDARD_FINISH"?game.resources.get("STANDARD_BONUS").availableAmount():next};
        session.nativeGrants.set(item.key+":"+(item.target??"self"),grant);
        if(item.target===null&&["MEDITATIVE_BROTHERHOOD","ESPRIT_PARTNER","ESPRIT_TECHNICAL","CIRCLE_OF_SACRIFICE"].includes(item.key)){
            session.partyResourceGrants??=new Map();
            if(session.partyResourceGrants.size>=4096)throw Error("Party resource grant capacity reached");
            const start=game.getDisplayTime();
            session.partyResourceGrants.set(grant.revision,{...grant,resource:item.key,start,end:start+(item.resource.pendingChange?.timeTillEvent??0)});
        }
    }}
}
