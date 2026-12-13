import rules from "../../../Sources/Combat/Rules/cn-2026.10.06/hit-recovery.json";
import { Modifiers } from "../../../Sources/Combat/External/xivintheshell/src/Game/Potency";
import evidence from "../../../Sources/Combat/cn-hit-recovery-statuses-20261026.json";

if(evidence.GameVersion!==rules.GameVersion||rules.Rules.some(r=>evidence.Statuses.find(s=>s.Id===r.StatusId)?.NumericFields.ParamModifier!==r.Percent))
    throw Error("Confirmed hit recovery ratio differs from the installed primary status evidence");

export function hitRecoveryCatalog(){return rules;}
export function hitRecoveryAction(session:any,actionId:number){return session.ownedHitRecovery&&rules.Rules.some(r=>r.Jobs.includes(session.game.job)&&r.ActionId===actionId);}
export function captureHitRecovery(session:any,p:any,kind:string){
    const rule=session.ownedHitRecovery&&kind==="damage"&&p.base>0&&p.nativeOrigin?
        rules.Rules.find(r=>r.Jobs.includes(session.game.job)&&session.game.hasResourceAvailable(r.Resource)):null;
    if(!rule)return null;
    const grant=session.nativeGrants?.get(rule.Resource+":self");
    if(!grant||grant.actionId!==rule.ActionId)return null;
    if(p.getDisplayedModifiers().some((m:any)=>m.source===Modifiers.NinPet.source||m.source===Modifiers.BunshinST.source))
        return {profile:rules.Profile,unsupported:"Pet or combined player/pet damage has no established recovery allocation."};
    session.hitRecoveryEvents??=new Map();session.hitRecoverySequence??=0;
    if(session.hitRecoveryEvents.size>=8192)throw Error("Confirmed hit recovery event retention reached");
    const instance="hit-"+(++session.hitRecoverySequence);
    const captured={profile:rules.Profile,instance,statusId:rule.StatusId,origin:p.nativeOrigin,grant:grant.sequence,revision:grant.revision,
        time:p.applicationTime,targets:p.getNativeTargetAmounts(true).map((r:any)=>r.target)};
    session.hitRecoveryEvents.set(instance,{...captured,rule,consumed:new Map()});
    return captured;
}
export function confirmedHitRecovery(session:any,request:any){
    const event=session.hitRecoveryEvents?.get(request.instance);
    if(!event||request.profile!==rules.Profile||request.origin!==event.origin||request.grant!==event.grant||
        request.time!==event.time||!event.targets.includes(request.target)||!Number.isInteger(request.target)||
        typeof request.receipt!=="string"||!request.receipt||request.receipt.length>128||
        !Number.isInteger(request.healthDamage)||request.healthDamage<0||request.healthDamage>0xFFFFFF||
        !Number.isInteger(request.nominalDamage)||request.nominalDamage<0||request.nominalDamage>0xFFFFFF||
        !Number.isInteger(request.attackType))throw Error("Confirmed hit recovery lost its captured application identity");
    const fingerprint=JSON.stringify([request.receipt,request.healthDamage,request.nominalDamage,request.attackType]);
    const previous=event.consumed.get(request.target);
    if(previous){if(previous.fingerprint!==fingerprint)throw Error("A confirmed hit recovery target changed its native receipt");return {...previous.result,duplicate:true};}
    let result:any={supported:false,amount:0,reason:"Only a positive confirmed direct physical hit without overkill is established."};
    if(event.rule.PhysicalAttackTypes.includes(request.attackType)&&request.healthDamage>0&&request.healthDamage===request.nominalDamage)
        result={supported:true,amount:Math.floor(request.healthDamage*event.rule.Percent/100),reason:event.rule.Rounding};
    event.consumed.set(request.target,{fingerprint,result});return result;
}
