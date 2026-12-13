const profile="cn-2026.10.06-owned-melee-control-v1";
export function meleeControlApplication(session:any,node:any){
    if(!session.game.nativeMeleeUtilities||node.info.skillName!=="LEG_SWEEP"||node.nativeCancelled)return null;
    return {profile,skill:"LEG_SWEEP",actionId:7863,originSequence:node.nativeSequence,applicationTime:session.game.getDisplayTime()};
}
