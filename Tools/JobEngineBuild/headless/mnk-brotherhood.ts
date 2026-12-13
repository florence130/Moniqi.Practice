import rule from "../../../Sources/Combat/Rules/cn-2026.10.06/mnk-brotherhood-lifecycle.json";
import { Event,Resource } from "../../../Sources/Combat/External/xivintheshell/src/Game/Resources";
function enabled(session:any){return session.ownedMnkEarth&&session.game.job==="MNK"&&session.game.config.level>=rule.MinimumLevel&&(session.game.config.level<=rule.MaximumNativeLevel||session.ownedMnk100);}
function restore(game:any){game.resources.set(new Resource("CHAKRA",rule.NormalCapacity,Math.min(game.resources.get("CHAKRA").availableAmount(),rule.NormalCapacity)));}
export function brotherhoodApplication(session:any,game:any){
    if(!enabled(session))return false;
    const epoch=(game.nativeBrotherhoodEpoch??0)+1;game.nativeBrotherhoodEpoch=epoch;
    game.gainStatus(rule.Resource);
    game.resources.set(new Resource("CHAKRA",rule.ActiveCapacity,game.resources.get("CHAKRA").availableAmount()));
    game.addEvent(new Event("owned Brotherhood capacity expiry",rule.Duration,()=>{if(game.nativeBrotherhoodEpoch===epoch)restore(game);}));
    return true;
}
export function retireBrotherhood(session:any,request:any){
    if(!enabled(session)||request.profile!==rule.Profile||!Number.isInteger(request.revision)||typeof request.sequence!=="string")throw Error("Unreviewed Brotherhood retirement");
    const game=session.game,grant=session.nativeGrants?.get(rule.Resource+":self");
    if(!grant||grant.revision!==request.revision||grant.sequence!==request.sequence)return {retired:false};
    if(grant.nativeRetired)return {retired:false,duplicate:true};grant.nativeRetired=true;
    game.nativeBrotherhoodEpoch=(game.nativeBrotherhoodEpoch??0)+1;
    game.tryConsumeResource(rule.Resource,true);restore(game);
    return {retired:true};
}
