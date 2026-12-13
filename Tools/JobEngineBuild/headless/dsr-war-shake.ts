export const dsrShakeProfile="cn-2026.10.06-dsr-war-shake90-v1";
export function validateDsrShake(profile:any,job:string,level:number,numeric:any,owned:boolean){
    if(profile==null)return null;
    if(profile!==dsrShakeProfile||job!=="WAR"||level!==90||numeric!=="cn-2026.10.06-numeric90-v1"||!owned)
        throw Error("Shake requires its independently selected owned numerical WAR90 contract");
    return profile;
}
export const dsrShakeHealingRule={Job:"WAR",ActionKey:"SHAKE_IT_OFF",ActionId:7388,MinimumLevel:90,Target:"party-area",DirectPotency:300,
    PartyOnly:true,ExplicitOnly:true,RequiredResources:[],Companions:[],Hot:{Resource:"SHAKE_IT_OFF_OVER_TIME",StatusId:2108,Potency:100,SpeedStat:"sks",MinimumLevel:90,MaximumDuration:15}};
export function dsrShakeRule(session:any,key:string){return session?.dsrShakeProfile===dsrShakeProfile&&key==="SHAKE_IT_OFF"?dsrShakeHealingRule:null;}
export function applyDsrShake(session:any,node:any,callback:()=>void){
    if(!dsrShakeRule(session,node.info.skillName)){callback();return;}
    const effect=node.nativeHealingPayload,game=session.game;
    if(!effect?.direct||!effect.area||effect.rule!==dsrShakeHealingRule)throw Error("Shake requires its frozen original party healing input");
    if(game.hasResourceAvailable("DAMNATION")||game.hasResourceAvailable("RAW_INTUITION"))throw Error("Unexpected non-WAR90 Shake consumption branch");
    const consumed=["THRILL_OF_BATTLE","VENGEANCE","BLOODWHETTING"].filter(key=>game.hasResourceAvailable(key));
    callback();
    if(consumed.some(key=>game.hasResourceAvailable(key)))throw Error("Original Shake application did not consume its captured resources");
    const remaining=game.resources.timeTillReady("SHAKE_IT_OFF");
    if(!game.hasResourceAvailable("SHAKE_IT_OFF")||remaining<=0||remaining>30.001)throw Error("Original Shake shield lifetime is unavailable");
    const contract={profile:dsrShakeProfile,consumed,percent:15+2*consumed.length,remaining};
    effect.direct.nativeDsrShake=contract;effect.dsrShake=contract;
}
export function dsrShakeShieldRegistration(session:any,request:any,action:number){
    if(!dsrShakeRule(session,"SHAKE_IT_OFF")||request.statusId!==1457||action!==7388)return false;
    const effect=[...(session.healingPayloads?.values()??[])].find((r:any)=>r.origin===request.origin) as any;
    return !!effect?.applied&&!effect.retired&&!!effect.dsrShake&&request.duration<=effect.dsrShake.remaining+.001&&
        effect.recipients.some((r:any)=>r.target===request.target);
}
