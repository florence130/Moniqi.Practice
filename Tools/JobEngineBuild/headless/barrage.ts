import { PotencyModifierType } from "../../../Sources/Combat/External/xivintheshell/src/Game/Potency";
import { Event } from "../../../Sources/Combat/External/xivintheshell/src/Game/Resources";

export const barrageOffsets = [0, .134, .267];

export function validateBarrage(profile:unknown,level:number,numeric:string|undefined,job:string):string|undefined {
    if(profile===undefined)return undefined;
    if(!numeric||job!=="BRD"||![80,90,100].includes(level)||profile!==`cn-2026.10.06-barrage${level}-v1`)
        throw Error("Barrage requires its independent level contract and numerical BRD owner");
    return profile as string;
}

export function reportBarrage(session:any,kind:string,payload:any,report:(kind:string,args:any[])=>void):boolean {
    if(!session.barrageProfile||kind!=="damage")return false;
    const modifiers=payload.modifiers.filter((m:any)=>m.source===PotencyModifierType.BARRAGE&&m.kind==="multiplier");
    if(!modifiers.length)return false;
    if(modifiers.length!==1||modifiers[0].potencyFactor!==3||payload.skill!=="REFULGENT_ARROW"||payload.actionId!==7409||
        !payload.originSequence||payload.targetCount!==1||payload.perTarget.length!==1||payload.overTime||payload.numericTargets.length!==1)
        throw Error("Barrage requires the original single-target Refulgent Arrow input");
    const frozen=JSON.parse(JSON.stringify(payload)),first=payload.applicationTime;
    frozen.perTarget=frozen.perTarget.map((target:any)=>({...target,potency:target.potency/3}));
    frozen.expectedPotency/=3;frozen.sourceExpectedPotency/=3;
    const emit=(index:number)=>{
        const event=JSON.parse(JSON.stringify(frozen));
        event.applicationTime=first+barrageOffsets[index];
        event.numericTargets.forEach((input:any)=>input.timing.applicationTime=event.applicationTime);
        event.barrage={profile:session.barrageProfile,instance:"barrage:"+payload.originSequence,index,count:3,firstApplicationTime:first};
        report(kind,[event]);
    };
    emit(0);
    for(let index=1;index<3;index++)session.game.addEvent(new Event("Barrage follow-up hit",barrageOffsets[index],()=>emit(index)));
    return true;
}
