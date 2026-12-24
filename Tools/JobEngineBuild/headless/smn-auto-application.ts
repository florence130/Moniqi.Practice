import { Event } from "../../../Sources/Combat/External/xivintheshell/src/Game/Resources";

export const smnAutoApplication80 = "cn-2026.10.06-smn-auto-application80-v1";
export const smnAutoApplication90 = "cn-2026.10.06-smn-auto-application90-v1";
export const smnAutoApplication100 = "cn-2026.10.06-smn-auto-application100-v1";
export function validateSmnAutoApplication(profile:unknown,level:number,numeric:string|undefined,job:string):string|undefined {
    if(profile===undefined)return undefined;
    const expected = level === 80 ? smnAutoApplication80 : level === 90 ? smnAutoApplication90 : level === 100 ? smnAutoApplication100 : undefined;
    if (profile !== expected || job !== "SMN" || numeric !== `cn-2026.10.06-numeric${level}-v1`)
        throw Error("SMN auto application requires its matching numerical and level contract");
    return profile as string;
}

export function reportSmnAuto(session:any,kind:string,payload:any,report:(kind:string,args:any[])=>void):boolean {
    const solar = payload.actionId === 36993 && session.smnAutoApplicationProfile === smnAutoApplication100;
    if (!session.smnAutoApplicationProfile || kind !== "damage" || (!solar && ![7428,16519].includes(payload.actionId))) return false;
    if(payload.overTime!=="DEMI_AUTO"||!payload.originSequence||payload.base!==(solar ? 160 : 150)||
        !Number.isFinite(payload.snapshotTime)||Math.abs(payload.snapshotTime-payload.applicationTime)>1e-7||
        payload.numericTargets.length<1||payload.numericTargets.some((n:any)=>n.timing.snapshotTime!==payload.snapshotTime))
        throw Error("SMN auto requires the original demi calculation and retained targets");
    const frozen=JSON.parse(JSON.stringify(payload)),delay=solar ? 0.803 : 1.025;
    frozen.applicationTime=payload.snapshotTime+delay;
    frozen.numericTargets.forEach((n:any)=>n.timing.applicationTime=frozen.applicationTime);
    frozen.smnAutoApplication={profile:session.smnAutoApplicationProfile,calculationTime:payload.snapshotTime,delay};
    session.game.addEvent(new Event("SMN auto damage application",delay,()=>report(kind,[frozen])));
    return true;
}
