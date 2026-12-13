import mnkTraits from "../../../Sources/Combat/cn-mnk-traits-20261026.json";
import dncTraits from "../../../Sources/Combat/cn-dnc-traits-20261026.json";
import rprTraits from "../../../Sources/Combat/cn-rpr-traits-20261026.json";

const versions=[mnkTraits,dncTraits,rprTraits];
if(versions.some(v=>v.GameVersion!=="2026.10.06.0000.0000"))throw Error("Party resource reactions require the installed CN version profile");
export function observePartyAction(session:any,request:any){
    if(!session.game.nativePartyOwned)throw Error("Actual party events require native party ownership");
    if(typeof request.receipt!=="string"||!request.receipt||typeof request.caster!=="string"||!request.caster||
        !Number.isFinite(request.confirmTime)||!Number.isFinite(request.applicationTime)||typeof request.self!=="boolean")
        throw Error("Invalid native-confirmed party action");
    session.partyActionReceipts??=new Map();
    const identity=request.receipt+":"+request.revision;
    const fingerprint=JSON.stringify(request);
    const prior=session.partyActionReceipts.get(identity);
    if(prior){if(prior.fingerprint!==fingerprint)throw Error("A confirmed party action changed its frozen payload");return {...prior.result,duplicate:true};}
    if(session.partyActionReceipts.size>=16384)throw Error("Confirmed party action capacity reached");
    const result:any={observed:false,referenceProbability:false};
    session.partyActionReceipts.set(identity,{fingerprint,result});
    const grant=session.partyResourceGrants?.get(request.revision);
    if(!grant||grant.sequence!==request.sequence||!request.directDamage||
        request.applicationTime<grant.start||request.applicationTime>=grant.end||request.applicationTime>session.game.getDisplayTime()+.001)return result;
    const game=session.game;
    const gcd=request.kind==="weaponskill"||request.kind==="spell";
    if(game.job==="MNK"&&grant.resource==="MEDITATIVE_BROTHERHOOD"&&gcd&&!request.self){
        game.nativePartyChakra();result.observed=true;
    }else if(game.job==="DNC"&&["ESPRIT_PARTNER","ESPRIT_TECHNICAL"].includes(grant.resource)&&gcd&&!request.self&&
        game.config.level>=dncTraits.Traits.find(t=>t.TraitId===255)!.Level){
        session.espritReceipts??=new Set();
        if(session.espritReceipts.has(request.receipt))return result;
        session.espritReceipts.add(request.receipt);game.nativePartyEsprit();result.observed=true;result.referenceProbability=true;
    }else if(game.job==="RPR"&&grant.resource==="CIRCLE_OF_SACRIFICE"&&(gcd||request.kind==="ability")&&
        game.config.level>=rprTraits.Traits.find(t=>t.TraitId===387)!.Level){
        session.circleParticipants??=new Set();const participant=request.revision+":"+request.caster;
        if(session.circleParticipants.has(participant))return result;
        session.circleParticipants.add(participant);
        const wasEmpty=!game.hasResourceAvailable("IMMORTAL_SACRIFICE");
        game.nativePartySacrifice();
        if(wasEmpty){
            const resource=game.resources.get("IMMORTAL_SACRIFICE");
            if(resource.pendingChange)resource.pendingChange.timeTillEvent=Math.max(0,resource.pendingChange.timeTillEvent-(game.getDisplayTime()-request.applicationTime));
        }
        if(request.self)game.tryConsumeResource("CIRCLE_OF_SACRIFICE",true);
        result.observed=true;
    }
    return result;
}
