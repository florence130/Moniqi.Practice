import { Modifiers } from "../../../Sources/Combat/External/xivintheshell/src/Game/Potency";
import profile from "../../../Sources/Combat/Rules/cn-2026.10.06/pet-command-effects.json";
const identities=new Map<number,string>(profile.Rules.flatMap((r:any)=>r.Statuses.filter((s:any)=>s.HealingMagicModifier).map((s:any)=>[s.StatusId,s.HealingMagicModifier])));
const reviewed=new Set(profile.Rules.flatMap((r:any)=>r.Statuses.map((s:any)=>s.HealingMagicModifier)).filter(Boolean));
export function prepareSourceHealingMagic(node:any,request:any){
    if(request.sourceHealingMagic===undefined)return;
    const modifiers=request.sourceHealingMagic;
    if(!Array.isArray(modifiers)||modifiers.some((key:any)=>typeof key!=="string"||!reviewed.has(key)||(Modifiers as any)[key]?.kind!=="multiplier"))throw Error("Unreviewed source healing-magic modifier identity");
    node.nativeSourceHealingMagic=[...new Set(modifiers)];
    node.nativeSourceHealingMagicWindowed=request.sourceHealingMagicWindowed===true;
}
export function captureSourceHealingMagic(session:any,p:any){
    const node=session.nodes.get(p.nativeOrigin);if(!node||p.sourceSkill!==node.info.skillName)return;
    if(node.nativeSourceHealingMagic===undefined)return;
    const managed=new Set([...reviewed].map((key:any)=>(Modifiers as any)[key].source));
    const wanted=new Set(node.nativeSourceHealingMagic.map((key:any)=>(Modifiers as any)[key].source));
    const mods=p.getDisplayedModifiers();for(let i=mods.length-1;i>=0;i--)if(managed.has(mods[i].source)&&!wanted.has(mods[i].source))mods.splice(i,1);
    for(const key of node.nativeSourceHealingMagic??[]){const modifier=(Modifiers as any)[key];if(!p.getDisplayedModifiers().some((m:any)=>m.source===modifier.source))p.addModifiers(modifier);}
}
// The source spell path adds job modifiers after ActionNode.addHealingPotency.
// Normalize once more at the original confirmation snapshot, before application.
export function snapshotSourceHealingMagic(session:any,node:any){
    if(node.nativeSourceHealingMagicWindowed&&!node.nativeSourceHealingMagicFrozen){
        const time=session.game.getDisplayTime();
        node.nativeSourceHealingMagic=[...new Set((session.sourceHealingMagicWindows??[]).filter((w:any)=>w.start<=time&&time<w.end).map((w:any)=>identities.get(w.statusId)))];
        node.nativeSourceHealingMagicFrozen=true;
    }
    const initial=node.getInitialHealingPotency();if(initial)captureSourceHealingMagic(session,initial);
    for(const potencies of node.getAllHotPotencies().values())for(const potency of potencies)captureSourceHealingMagic(session,potency);
}

export function setSourceHealingMagic(session:any,windows:any[]){
    if(!Array.isArray(windows)||windows.length>16384||windows.some((w:any)=>!identities.has(w.statusId)||!Number.isFinite(w.start)||!Number.isFinite(w.end)||w.end<=w.start))throw Error("Invalid source healing-magic windows");
    session.sourceHealingMagicWindows=windows.map(w=>({...w}));
}
