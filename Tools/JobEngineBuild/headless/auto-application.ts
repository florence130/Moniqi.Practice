export function validateAutoApplication(profile:unknown,level:number):string|undefined {
    if(profile===undefined||profile===null)return undefined;
    if(![80,90,100].includes(level)||profile!==`cn-2026.10.06-auto-application${level}-v1`)
        throw Error("Auto application requires an independent matching level contract");
    return profile as string;
}

export function validateAutoNumeric(profile:unknown,level:number,numeric:string|undefined,application:string|undefined,delay:unknown):string|undefined {
    if(profile===undefined||profile===null)return undefined;
    if(!numeric||!application||profile!==`cn-2026.10.06-auto${level}-v1`||![80,90,100].includes(level)||
        typeof delay!=="number"||!Number.isFinite(delay)||delay<1||delay>10||Math.abs(delay*1000-Math.round(delay*1000))>1e-7)
        throw Error("Auto settlement requires matching numerical/application contracts and intrinsic weapon delay");
    return profile as string;
}

export function captureAutoApplication(s:any,p:any) {
    if(!s.autoApplicationProfile)return;
    const target=s.autoTarget;
    if(!target||typeof target.key!=="string"||!target.key||target.key.length>128||
        !Number.isInteger(target.number)||target.number<1||target.number>16)
        throw Error("Owned auto snapshot requires its exact native target");
    s.autoApplications??=new Map();
    if(s.autoApplications.size>=8192)throw Error("Auto application retention capacity reached");
    s.autoApplicationSequence=(s.autoApplicationSequence??0)+1;
    if(p.targetList.length!==1)throw Error("An auto snapshot must retain one source target");
    p.targetList[0]=target.number;
    const tag={profile:s.autoApplicationProfile,instance:`auto-${s.autoApplicationSequence}`,
        target:target.key,targetNumber:target.number,snapshotTime:p.snapshotTime,sourceTime:p.sourceTime};
    p.nativeAutoApplication=tag;
    if(s.autoNumericProfile)p.nativeAutoNumeric={basePotency:s.game.jobSpecificAutoBasePotency(),
        weaponDelayMilliseconds:Math.round(s.game.nativeWeaponDelay*1000)};
    p.nativeAutoPartyEffects=(s.partyEffects??[]).map((w:any)=>({...w,targets:w.targets?[...w.targets]:null}));
    p.nativeAutoMarkers=s.markers.map((m:any)=>({...m}));
    s.autoApplications.set(tag.instance,{tag,p});
}

export function confirmedAutoApplication(s:any,r:any) {
    const event=s.autoApplications?.get(r.instance);
    if(!event||event.p.nativeAutoCancelled||r.profile!==s.autoApplicationProfile||r.target!==event.tag.target||
        r.targetNumber!==event.tag.targetNumber||r.snapshotTime!==event.tag.snapshotTime||
        r.applicationTime!==event.p.applicationTime||!Number.isFinite(r.applicationTime)||
        typeof r.receipt!=="string"||!r.receipt||r.receipt.length>128||
        !Number.isInteger(r.nominalDamage)||r.nominalDamage<=0||r.nominalDamage>0xFFFFFF||
        !Number.isInteger(r.appliedDamage)||r.appliedDamage<0||r.appliedDamage>r.nominalDamage)
        throw Error("Auto application lost its exact confirmed native receipt");
    const fingerprint=JSON.stringify([r.receipt,r.nominalDamage,r.appliedDamage]);
    if(event.confirmed){
        if(event.confirmed!==fingerprint)throw Error("An auto application receipt changed after confirmation");
        return {duplicate:true};
    }
    s.game.jobSpecificOnAutoAttack();
    event.confirmed=fingerprint;
    return {duplicate:false};
}

export function retireAutoApplications(s:any) {
    const through=s.autoApplicationSequence??0;
    if(s.autoRetiredThrough!==through)
        for(const event of s.autoApplications?.values()??[])if(!event.confirmed)event.p.nativeAutoCancelled=true;
    s.autoRetiredThrough=through;
    return {retiredThrough:through};
}
