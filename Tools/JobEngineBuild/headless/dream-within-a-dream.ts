import { Event } from "../../../Sources/Combat/External/xivintheshell/src/Game/Resources";

// CN7.5 log medians, independently versioned; not rendered animation certification.
export const dreamFirstDelay = .713;
export const dreamOffsets = [0, .134, .267];

export function validateDream(profile:unknown,level:number,numeric:string|undefined,job:string):string|undefined {
    if(profile===undefined)return undefined;
    if(!numeric||job!=="NIN"||![80,90,100].includes(level)||profile!==`cn-2026.10.06-dream${level}-v1`)
        throw Error("Dream Within a Dream requires its independent matching NIN numerical contract");
    return profile as string;
}

export function initializeDream(session:any) {
    if(!session.dreamProfile)return;
    const list=session.game.skillsList,get=list.get.bind(list);
    const original=get("DREAM_WITHIN_A_DREAM");
    if(original.applicationDelay!==.98||original.potencyFn(session.game)!==540)
        throw Error("Pinned Dream Within a Dream timing or aggregate potency changed");
    const selected={...original,applicationDelay:dreamFirstDelay};
    // This list belongs to one game. Never rewrite the shared upstream skill map.
    list.get=(key:any)=>key==="DREAM_WITHIN_A_DREAM"?selected:get(key);
}

export function reportDream(session:any,kind:string,payload:any,report:(kind:string,args:any[])=>void):boolean {
    if(!session.dreamProfile||kind!=="damage"||payload.skill!=="DREAM_WITHIN_A_DREAM")return false;
    if(payload.actionId!==3566||payload.base!==540||!payload.originSequence||payload.targetCount!==1||
        payload.perTarget.length!==1||payload.overTime||payload.numericTargets.length!==1||
        Math.abs(payload.applicationTime-payload.snapshotTime-dreamFirstDelay)>1e-7)
        throw Error("Dream Within a Dream lost its original single-target snapshot");
    const frozen=JSON.parse(JSON.stringify(payload)),first=payload.applicationTime;
    frozen.base=180;
    frozen.perTarget.forEach((target:any)=>target.potency/=3);
    frozen.expectedPotency/=3;frozen.sourceExpectedPotency/=3;
    for(const n of frozen.numericTargets){
        if(n.basePotency!==540||n.additivePotency!==0||n.effectivePotency!==540||n.component!=="direct"||n.petModifier||n.independentHitsRequired)
            throw Error("Dream Within a Dream cannot split an unsupported component or additive modifier");
        n.basePotency=180;n.effectivePotency=180;n.independentHitsRequired=true;
    }
    const emit=(index:number)=>{
        const event=JSON.parse(JSON.stringify(frozen));
        event.applicationTime=first+dreamOffsets[index];
        event.numericTargets.forEach((n:any)=>n.timing.applicationTime=event.applicationTime);
        event.dream={profile:session.dreamProfile,instance:"dream:"+payload.originSequence,index,count:3,firstApplicationTime:first};
        report(kind,[event]);
    };
    emit(0);
    for(let index=1;index<3;index++)session.game.addEvent(new Event("Dream Within a Dream follow-up hit",dreamOffsets[index],()=>emit(index)));
    return true;
}
