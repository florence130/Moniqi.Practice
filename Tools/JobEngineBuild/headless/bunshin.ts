import rules from "../../../Sources/Combat/Rules/cn-2026.10.06/bunshin-timing.json";
import { Potency, Modifiers, PotencyModifierType } from "../../../Sources/Combat/External/xivintheshell/src/Game/Potency";
import { Event } from "../../../Sources/Combat/External/xivintheshell/src/Game/Resources";

export function validateBunshin(profile:unknown,level:number,numeric:string|undefined,job:string):string|undefined {
    if(profile===undefined)return undefined;
    if(numeric!==`cn-2026.10.06-numeric${level}-v1`||job!=="NIN"||![80,90,100].includes(level)||profile!==(rules.Profiles as any)[level])
        throw Error("Bunshin requires its independent matching numerical level contract and NIN owner");
    return profile as string;
}

export function confirmBunshin(s:any,skill:any,node:any,confirm:()=>void) {
    if(!s.bunshinProfile||skill.kind!=="weaponskill"||skill.name==="PHANTOM_KAMAITACHI"||!s.game.hasResourceAvailable("BUNSHIN"))return confirm();
    const game=s.game,rule=rules.Actions.find(r=>r.Key===skill.name),parent=node.getInitialPotency();
    if(!parent?.getDisplayedModifiers().some((m:any)=>m.source===PotencyModifierType.BUNSHIN))return confirm();
    const targets:number[]=[...node.targetList];
    const area=rule?.ParentAction===2254||rule?.ParentAction===16488;
    if(!rule||!parent||!node.nativeSequence||targets.length<1||targets.length>(area?16:1)||parent.base<=0)
        throw Error("Bunshin requires a reviewed weapon input and its original targets");
    s.bunshinApplications??=new Map();
    if(s.bunshinApplications.size>=8192||s.bunshinApplications.has(node.nativeSequence))throw Error("Bunshin input identity/capacity changed");
    const modifiers=parent.getDisplayedModifiers(),indices=modifiers.map((m:any,i:number)=>m.source===PotencyModifierType.BUNSHIN?i:-1).filter((i:number)=>i>=0);
    if(indices.length!==1)throw Error("Bunshin parent lost its pinned combined modifier");
    const gain=game.gainNinki,consume=game.tryConsumeResource;
    let armed=false,suppressed=0,consumed=0;
    game.tryConsumeResource=function(key:string,...args:any[]) {
        const result=consume.call(game,key,...args);
        if(key==="BUNSHIN"&&result){armed=true;consumed++;}
        return result;
    };
    game.gainNinki=function(amount:number) {
        if(armed){armed=false;if(amount!==rules.NinkiOnConfirmedHit)throw Error("Pinned Bunshin resource grant changed");suppressed++;return;}
        return gain.call(game,amount);
    };
    try{confirm();}finally{game.gainNinki=gain;game.tryConsumeResource=consume;}
    if(consumed!==1||suppressed!==1||armed)throw Error("Bunshin did not consume one stack and defer one grant");
    modifiers.splice(indices[0],1);
    const tag={profile:s.bunshinProfile,instance:`bunshin:${node.nativeSequence}`,origin:node.nativeSequence,
        target:targets[0],parentAction:rule.ParentAction,actionId:rule.PetAction,sourceTime:game.getDisplayTime()};
    const entry:any={tag,active:new Set(targets),retired:false,emitted:false,confirmed:null};
    s.bunshinApplications.set(node.nativeSequence,entry);
    game.addEvent(new Event("Bunshin calculation",rules.CalculationDelaySeconds,()=>{
        if(entry.retired||node.nativeCancelled)return;
        const p:any=new Potency({config:game.config,sourceTime:tag.sourceTime,sourceSkill:skill.name,aspect:parent.aspect,
            basePotency:rule.Potency,snapshotTime:game.getDisplayTime(),targetList:targets,falloff:area?0:undefined,description:"Bunshin independent reference"});
        p.addTargetSpecificModifiers(skill.jobTargetPotencyModifiers(game,node));
        if(game.hasResourceAvailable("TINCTURE"))p.addModifiers(Modifiers.Tincture);
        p.nativeOrigin=node.nativeSequence;p.nativeBunshin={...tag,snapshotTime:p.snapshotTime};
        p.nativeBunshinPartyEffects=(s.partyEffects??[]).map((w:any)=>({...w,targets:w.targets?[...w.targets]:null}));
        p.nativeBunshinMarkers=s.markers.map((m:any)=>({...m}));
        // Preserve the original target order for confirmation. The native bridge checks
        // each actor lifetime and removes retired victims before applying damage.
        entry.p=p;
        game.addEvent(new Event("Bunshin application",rule.ApplicationDelaySeconds,()=>{
            if(entry.retired||node.nativeCancelled)return;
            entry.emitted=true;s.resolveBunshin(p);
        }));
    }));
}

export function confirmedBunshin(s:any,r:any) {
    const e=s.bunshinApplications?.get(r.origin);
    if(!e||e.retired||!e.emitted||r.profile!==s.bunshinProfile||r.instance!==e.tag.instance||r.target!==e.tag.target||
        r.snapshotTime!==e.p.snapshotTime||r.applicationTime!==e.p.applicationTime||!Number.isFinite(r.applicationTime)||
        typeof r.receipt!=="string"||!r.receipt||r.receipt.length>128||typeof r.landed!=="boolean")
        throw Error("Bunshin confirmation lost its original application identity");
    const fingerprint=JSON.stringify([r.receipt,r.landed]);
    if(e.confirmed){if(e.confirmed!==fingerprint)throw Error("Bunshin confirmation changed after settlement");return {duplicate:true,ninki:0};}
    e.confirmed=fingerprint;
    const before=s.game.resources.get("NINKI").availableAmount();
    if(r.landed)s.game.gainNinki(rules.NinkiOnConfirmedHit);
    return {duplicate:false,ninki:s.game.resources.get("NINKI").availableAmount()-before};
}

export function retireBunshin(s:any,origin:unknown) {
    if(typeof origin!=="string"||!s.bunshinProfile)throw Error("Bunshin retirement requires its selected origin");
    const e=s.bunshinApplications?.get(origin);
    if(!e)throw Error("Unknown Bunshin origin");
    if(!e.confirmed)e.retired=true;
    return {retired:e.retired};
}

export function cancelBunshinInput(s:any,origin:string) {
    const e=s.bunshinApplications?.get(origin);
    if(e&&!e.confirmed)e.retired=true;
}

export function retireBunshinTarget(s:any,target:number) {
    for(const e of s.bunshinApplications?.values()??[])
        if(!e.confirmed&&e.active.delete(target)&&e.active.size===0)e.retired=true;
}
