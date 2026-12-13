export const encounterProfile90="cn-2026.10.06-dsr-target-effects90-v1";
export function validateEncounterProfile(profile:unknown,level:number,numeric:unknown):string|undefined {
    if(profile===undefined||profile===null)return undefined;
    if(profile!==encounterProfile90||level!==90||numeric!=="cn-2026.10.06-numeric90-v1")
        throw Error("Encounter target effects require their independent level90 numerical contract");
    return profile as string;
}
export function setEncounterEffects(session:any,windows:any[]) {
    if(session.encounterTargetProfile!==encounterProfile90||!Array.isArray(windows)||windows.length>16384)
        throw Error("Encounter target effect contract or capacity differs");
    const retained=windows.map(w=>{
        if(w.statusId!==2733||!Number.isInteger(w.target)||w.target<1||w.target>16||
            !Number.isFinite(w.start)||!Number.isFinite(w.end)||w.end<=w.start)
            throw Error("Invalid encounter target effect identity or clock");
        return {statusId:w.statusId,target:w.target,start:w.start,end:w.end};
    });
    session.encounterTargetWindows=retained;
    session.encounterTargetRevision=(session.encounterTargetRevision??0)+1;
    return session.encounterTargetRevision;
}
export function captureEncounterEffects(session:any,p:any) {
    if(!session.encounterTargetProfile||p.snapshotTime===undefined)return;
    p.nativeEncounterTargetWindows=(session.encounterTargetWindows??[]).map((w:any)=>({...w}));
    p.nativeEncounterTargetRevision=session.encounterTargetRevision??0;
}
export function encounterFactors(session:any,p:any,target:number) {
    if(!session.encounterTargetProfile)return [];
    if(!p.nativeEncounterTargetWindows)throw Error("Encounter target effects lost their original numerical snapshot");
    const active=p.nativeEncounterTargetWindows.some((w:any)=>w.target===target&&w.start<=p.snapshotTime&&p.snapshotTime<w.end);
    // UNVERIFIED universal server factor; the selected contract uses the retained controlled1.30 model.
    return active?[{source:"dsr-discomposed2733",factor:1.30}]:[];
}
