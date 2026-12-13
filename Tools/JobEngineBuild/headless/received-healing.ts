import profile from "../../../Sources/Combat/Rules/cn-2026.10.06/ground-fields.json";
import life from "../../../Sources/Combat/Rules/cn-2026.10.06/max-health.json";
import mantra from "../../../Sources/Combat/Rules/cn-2026.10.06/mantra.json";
import rescue from "../../../Sources/Combat/Rules/cn-2026.10.06/dsr-rescue.json";
import { Modifiers,PotencyModifierType } from "../../../Sources/Combat/External/xivintheshell/src/Game/Potency";
const identities=new Map<number,string>([...profile.Rules.filter(r=>r.ReceivedHealingModifier).map(r=>[r.RecipientStatus,r.ReceivedHealingModifier!] as [number,string]),...life.Rules.filter(r=>r.ReceivedHealingModifier).map(r=>[r.StatusId,r.ReceivedHealingModifier!] as [number,string]),[mantra.Rule.StatusId,"Mantra"]]);
for(const rule of rescue.ReceivedHealing)identities.set(rule.StatusId,rule.Modifier);
function modifier(key:string){const down=rescue.ReceivedHealing.find(r=>r.Modifier===key);if(down)return {kind:"multiplier",source:down.Modifier as PotencyModifierType,potencyFactor:down.Percent/100};if(key==="ThrillOfBattle"){const rule=life.Rules.find(r=>r.ReceivedHealingModifier===key)!;return {kind:"multiplier",source:PotencyModifierType.THRILL_OF_BATTLE,potencyFactor:1+rule.ReceivedHealingPercent/100};}if(key==="Mantra")return {kind:"multiplier",source:PotencyModifierType.MANTRA,potencyFactor:1+mantra.Rule.ReceivedHealingPercent/100};return (Modifiers as any)[key];}
const modifiers=[...new Set(identities.values())].map(modifier);
export function setReceivedHealing(session:any,windows:any[]){
    if(!Array.isArray(windows)||windows.length>16384||windows.some(w=>!identities.has(w.statusId)||typeof w.target!=="string"||!Number.isFinite(w.start)||!Number.isFinite(w.end)||w.end<=w.start))throw Error("Invalid reviewed received-healing windows");session.receivedHealingWindows=windows.map(w=>({...w}));
}
export function prepareReceivedHealing(node:any,request:any){
    if(request.ownedActorToken!=null){if(typeof request.ownedActorToken!=="string"||!request.ownedActorToken||request.ownedActorToken.length>128)throw Error("Received healing owner identity invalid");node.nativeReceivedOwner=request.ownedActorToken;}
    if(request.receivedTargets==null)return;if(!Array.isArray(request.receivedTargets)||request.receivedTargets.length<1||request.receivedTargets.length>8||new Set(request.receivedTargets).size!==request.receivedTargets.length||request.receivedTargets.some((t:any)=>typeof t!=="string"||!t||t.length>128))throw Error("Received healing requires its actual frozen target identity");
    node.nativeReceivedTargets=request.receivedTargets;
}
export function captureReceivedHealing(session:any,p:any){
    const node=session.nodes.get(p.nativeOrigin);if(!node?.nativeReceivedTargets&&!(p.nativeReceivedOwnerOnly&&node?.nativeReceivedOwner))return;
    const mods=p.getDisplayedModifiers();for(let i=mods.length-1;i>=0;i--)if(modifiers.some(m=>m.source===mods[i].source))mods.splice(i,1);
    if(p.nativeReceivedFrozen)return;
    const time=p.snapshotTime??session.game.getDisplayTime();const targetModifiers=new Map<number,any[]>();
    (p.nativeReceivedOwnerOnly?[node.nativeReceivedOwner]:node.nativeReceivedTargets).forEach((target:string,index:number)=>{
        const keys=new Set((session.receivedHealingWindows??[]).filter((w:any)=>w.target===target&&w.start<=time&&time<w.end).map((w:any)=>identities.get(w.statusId)));
        if(keys.size>0)targetModifiers.set(index+1,[...keys].map((key:any)=>modifier(key)));
    });
    p.addTargetSpecificModifiers(targetModifiers);p.nativeReceivedFrozen=true;
}
export function snapshotReceivedHealing(session:any,node:any){const initial=node.getInitialHealingPotency();if(initial)captureReceivedHealing(session,initial);for(const ps of node.getAllHotPotencies().values())for(const p of ps)captureReceivedHealing(session,p);}
