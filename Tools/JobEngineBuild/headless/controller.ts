import { Event } from "../../../Sources/Combat/External/xivintheshell/src/Game/Resources";
import { applyDsrLeyLines } from "./dsr-blm-ley-lines";
import { confirmDsrWhm,applyDsrWhm } from "./dsr-whm-support";
import { confirmResurrection,applyResurrection } from "./resurrection";
import { applyDeathProtection } from "./death-protection";
import { confirmPetCommand,petSnapshot,petBarrierRemaining,petCommandReady,tagPetChannelPotency } from "./pet-commands";
import profile from "./rule-profile.json";
import { actionData } from "./action-data";
import { nativeConfirm } from "./native-effects";
import { partyBuffs } from "./party-effects";
import { captureGrants } from "./native-grants";
import { shieldHealingGroups } from "./shield-healing";
import { capturePepsis } from "./shield-reactions";
import { groundEffectAlias,groundTargetCount,tagGroundHealing,tagGroundInputHealing } from "./ground-effects";
import { deferConditionalHealing,captureConditionalApplication } from "./conditional-healing";
import { applyVital,vitalReady,vitalApplicationAllowed } from "./vital-states";
import { confirmDispel,applyDispel } from "./dispel";
import { captureAbsoluteConfirmation,absoluteHealingApplication } from "./absolute-healing";
import { confirmLayeredInput,applyLayeredInput,layeredHealingAllowed } from "./layered-barriers";
import { confirmComboHealing } from "./combo-healing";
import { captureHitRecovery } from "./hit-recovery";
import { captureFriendlyLinkHealing,resolveFriendlyLinkHealing,friendlyLinkApplication,friendlyLinkApplicationAllowed } from "./friendly-links";
import { healingPayloadGroups,healingPayloadReady,confirmHealingPayload,applyHealingPayload,healingPayloadTick,healingPayloadActive } from "./healing-payloads";
import { applyFieldInput,refreshGroundField,tagFieldPotency,confirmFieldInput } from "./ground-fields";
import { captureReceivedHealing,snapshotReceivedHealing } from "./received-healing";
import { captureSourceHealingMagic,snapshotSourceHealingMagic } from "./source-healing-magic";
import { confirmMultiCenter,applyMultiCenter } from "./multicenter-healing";
import { snapshotLinkedHealing,linkedHealingApplication } from "./linked-healing";
import { auraGroups,auraRefresh,auraTick,applyAura,auraPotencyAllowed,confirmAura,auraSuppressesAutos } from "./dynamic-auras";
import { captureWeaponRecovery } from "./weapon-hit-recovery";
import { earthGroups } from "./mnk-earth";
import { samuraiRecoveryGroups } from "./reactions";
import { brotherhoodApplication } from "./mnk-brotherhood";
import { meleeControlApplication } from "./melee-control";
import { captureEncounterEffects } from "./encounter-target-effects";
import { numericTargets,healingCriticalBonus,ownedNumericSession } from "./numeric-inputs";
import { utilityApplication } from "./utility-application";
import { snapshotAttributeConfig } from "./attribute-timeline";
import { captureAutoApplication } from "./auto-application";
import { reportBarrage } from "./barrage";
import { reportDream } from "./dream-within-a-dream";
import { confirmBunshin } from "./bunshin";
import { reportSmnAuto } from "./smn-auto-application";
export const events: any[] = [];
export const markers: any[] = [];
export function report(kind: string, args: any[]) {
    if (events.length >= 4096) throw new Error("Job event buffer limit exceeded");
    events.push({ eventId: ++controller.session.eventSequence, kind, time: controller.game?.getDisplayTime() ?? 0, args });
}
function resolve(p: any, kind: string) {
    if(p?.nativeAutoCancelled)return;
    if(!p?.nativeAutoApplication&&!p?.nativeBunshin)return resolveCurrent(p,kind);
    const s=controller.session,old=s.partyEffects,oldMarkers=markers.slice();
    s.partyEffects=p.nativeBunshin?p.nativeBunshinPartyEffects:p.nativeAutoPartyEffects;
    markers.splice(0,markers.length,...(p.nativeBunshin?p.nativeBunshinMarkers:p.nativeAutoMarkers));
    try{return resolveCurrent(p,kind);}finally{s.partyEffects=old;markers.splice(0,markers.length,...oldMarkers);}
}
function resolveCurrent(p: any, kind: string) {
    if (!p) throw new Error("Missing emitted potency");
    if(p.nativeOrigin&&!p.nativeOverTime&&controller.session.nodes.get(p.nativeOrigin)?.nativeCancelled)return;
    p.resolve(controller.game.getDisplayTime());
    if ((kind === "damage" || kind === "dot") && p.nativeOrigin &&
        controller.session.nodes.get(p.nativeOrigin)?.nativeNoHostileContact) return;
    if(!auraPotencyAllowed(p))return;
    if(p.nativePetPlaceholder||p.nativeGroundSuppressed||p.nativeHealingPlaceholder||!healingPayloadActive(p)||!layeredHealingAllowed(controller.session,p)||!resolveFriendlyLinkHealing(controller.session,p))return;
    petBarrierRemaining(controller.game,p);
    if(kind==="healing"||kind==="hot")captureReceivedHealing(controller.session,p);
    if((kind==="healing"||kind==="hot")&&!tagFieldPotency(controller.session,p))return;
    snapshotAttributeConfig(controller.session,p);
    const amounts=p.getNativeTargetAmounts(kind==="damage"||kind==="dot").filter((t:any)=>
        (!p.nativePepsisTargets||p.nativePepsisTargets.includes(t.target))&&
        (!p.nativeFieldRecipients||p.nativeFieldRecipients.includes(t.target))&&(!p.nativeAura||t.target===p.nativeAura.index));
    const node = kind === "damage" && p.nativeOrigin ? controller.session.nodes.get(p.nativeOrigin) : undefined;
    const color = node?.nativeDsrColor && node.getInitialPotency() === p;
    if (color) node.nativeColorReported = true;
    const payload={ ...(color ? {dsrColor:true} : {}), skill: p.sourceSkill, originSequence:p.nativeOrigin??null, overTime:p.nativeOverTime??null,
        barrier:p.nativeBarrier??null,nativePerTarget:p.nativeBarrier?p.getNativeBarrierTargetAmounts(p.nativeBarrier.critical):null,
        actionId: p.nativeBunshin?.actionId??p.nativePetCommand?.effectActionId??groundEffectAlias(controller.game.job,p.sourceSkill)??actionData(controller.game.job,p.sourceSkill)?.id ?? null,
        ...(p.nativeBunshin?{bunshin:p.nativeBunshin}:{}),
        petCommand:p.nativePetCommand??null,comboHealing:p.nativeComboHealing??null,hitRecovery:captureHitRecovery(controller.session,p,kind),weaponHitRecovery:captureWeaponRecovery(controller.session,p,kind),groundEffect:p.nativeGround??null,conditionalEffect:p.nativeConditional??null,layeredEffect:p.nativeLayered??null,friendlyLink:p.nativeFriendlyLink??null,healingPayload:p.nativeHealingPayload??null,dsrShake:p.nativeDsrShake??null,multiCenter:p.nativeMultiCenter??null,aura:p.nativeAura??null,linkedRecovery:linkedHealingApplication(controller.session,p,kind),
        ...(p.nativeAutoApplication?{autoApplication:p.nativeAutoApplication}:{}),
        perTarget: amounts, base: p.base, aspect: p.aspect, snapshotTime: p.snapshotTime,
        ...(controller.session.numericProfile?{numericTargets:p.getNativeNumericTargets(kind==="damage"||kind==="dot").filter((t:any)=>amounts.some((a:any)=>a.target===t.target))} : {}),
        applicationTime: p.applicationTime, sourceTime: p.sourceTime, targets: p.targetList,
        targetCount: p.targetCount, falloff: p.falloff, modifiers: p.getDisplayedModifiers(),
        targetModifiers: p.targetList.map((target: number) => ({target,modifiers:p.getDisplayedModifiers([target])})),
        expectedPotency:amounts.reduce((sum:number,target:any)=>sum+target.potency,0),
        sourceExpectedPotency: p.getAmount({tincturePotencyMultiplier:1,includePartyBuffs:true,includeSplash:true}),
        description: p.description };
    if(!reportSmnAuto(controller.session,kind,payload,report)&&!reportBarrage(controller.session,kind,payload,report)&&!reportDream(controller.session,kind,payload,report))report(kind,[payload]);
}
function captureSelectedTankConfirmation(session:any,game:any,node:any,confirm:()=>void){
    // Owned numeric sessions already observe PLD's delayed grants in captureGrants.
    if(ownedNumericSession(session)||!session.tankStatusProfile||game.job!=="PLD"||node.info.skillName!=="HOLY_SHELTRON"){confirm();return;}
    const add=game.addEvent;
    game.addEvent=function(event:any){
        const original=event.effectFn;
        event.effectFn=()=>captureGrants(session,game,node,original);
        add.call(game,event);
    };
    try{confirm();}finally{game.addEvent=add;}
}
export const controller: any = {
    capturePepsis,
    nativeAttributeSnapshot:(p:any)=>{snapshotAttributeConfig(controller.session,p);captureEncounterEffects(controller.session,p);},
    nativeNumericTargets:(p:any,own:any[],targets:Map<number,any[]>|undefined,party:boolean)=>numericTargets(controller.session,p,own,targets,party,markers),
    nativeBrotherhoodApplication:(game:any)=>brotherhoodApplication(controller.session,game),
    additionalRules: profile,
    nativeShieldHealingGroups:shieldHealingGroups,
    game: null, gameConfig: null, record: { config: null },
    nativePotency: (p:any) => {controller.session.potencies.add(p);captureSourceHealingMagic(controller.session,p);},
    nativeAutoAvailable: () => controller.session.autoAvailable!==false&&!auraSuppressesAutos(controller.session),
    nativeAutoSnapshot:(p:any)=>captureAutoApplication(controller.session,p),
    nativeAutoApplicationOwned:()=>!!controller.session.autoApplicationProfile,
    nativeHealingPayloadGroups:(game:any)=>[...healingPayloadGroups(controller.session,game),...auraGroups(controller.session,game),
        ...earthGroups(controller.session,game),...samuraiRecoveryGroups(controller.session,game)],
    nativeAuraRefresh:(game:any,node:any,key:string,callback:()=>void)=>auraRefresh(controller.session,game,node,key,callback),
    nativeHealingPayloadReady:(game:any,skill:any)=>vitalReady(controller.session,skill.name)&&healingPayloadReady(controller.session,game,skill)&&petCommandReady(controller.session,game,skill),
    reportPetCommandApplication:(payload:any)=>report("petApplication",[payload]),
    nativeHealingPayloadTick:(game:any,resource:string,tick:()=>void)=>auraTick(controller.session,game,resource,tick)||healingPayloadTick(controller.session,game,resource,tick),
    nativePetChannelPotency:(_game:any,p:any)=>tagPetChannelPotency(controller.session,p),
    nativePetSnapshot:(game:any,node:any,key:string,snapshot:()=>any)=>petSnapshot(controller.session,game,node,key,snapshot,payload=>report("petApplication",[payload])),
    nativeConfirm:(game:any,skill:any,node:any,confirm:()=>void)=>{if(confirmDsrWhm(controller.session,skill,node,confirm,markers))return;if(controller.session.tankStatusProfile&&game.job==="PLD"&&node.info.skillName==="HOLY_SHELTRON"){const originalConfirm=confirm;confirm=()=>captureSelectedTankConfirmation(controller.session,game,node,originalConfirm);}snapshotSourceHealingMagic(controller.session,node);confirmFieldInput(node);confirmAura(controller.session,node);confirmPetCommand(node);if(confirmLayeredInput(controller.session,skill,node))return;captureAbsoluteConfirmation(controller.session,skill,node);confirmDispel(controller.session,skill,node);confirmResurrection(controller.session,skill,node);tagGroundInputHealing(controller.session,skill,node);confirmHealingPayload(controller.session,skill,node,()=>captureGrants(controller.session,game,node,()=>confirmComboHealing(controller.session,skill,node,()=>confirmBunshin(controller.session,skill,node,()=>nativeConfirm(game,skill,node,confirm,healingCriticalBonus(controller.session,node.getInitialHealingPotency(),markers))))));snapshotSourceHealingMagic(controller.session,node);snapshotReceivedHealing(controller.session,node);snapshotLinkedHealing(controller.session,node);captureFriendlyLinkHealing(controller.session,node);confirmMultiCenter(controller.session,skill,node);},
    nativeFieldRefresh:(_game:any,resource:string,callback:()=>void)=>refreshGroundField(controller.session,resource,callback),
    nativeGroundTargetCount:(_game:any,resource:string,node:any)=>groundTargetCount(controller.session,resource,node),
    nativeGroundHealing:(p:any,resource:string,node:any)=>tagGroundHealing(controller.session,p,resource,node),
    nativeApplication:function nativeApplication(game:any,node:any,apply:()=>void,afterGrants=false){
        // PLD schedules all three grants at zero delay, after its synchronous application hook.
        // Settle the HoT on the same clock edge, once the original grant has established its duration.
        if (!afterGrants && node.nativeHealingPayload?.rule.ActionKey === "HOLY_SHELTRON") {
            game.addEvent(new Event("Holy Sheltron recovery", 0, () => nativeApplication(game,node,apply,true)));
            return;
        }
        if(node.nativeCancelled)return;
        if(applyDsrWhm(controller.session,node,apply))return;
        if(applyDsrLeyLines(controller.session,game,node,apply))return;
        if(applyFieldInput(controller.session,node,apply,payload=>report("groundFieldApplication",[payload])))return;
        if(!friendlyLinkApplicationAllowed(node)||!vitalApplicationAllowed(node))return;
        if(applyLayeredInput(controller.session,node))return;
        applyMultiCenter(controller.session,node,(p:any)=>controller.resolveHealingPotency(p));
        const applyWithSelectedDefense = () => {
            apply();
            // The PLD source spends Oath on confirm and defines the eight-second resource.
            // Start it on the original application event, after its 0.8 second delay.
            if (controller.session.tankStatusProfile && game.job === "PLD" && node.info.skillName === "INTERVENTION")
                game.gainStatus("INTERVENTION");
        };
        const payload=applyHealingPayload(controller.session,node,()=>captureGrants(controller.session,game,node,applyWithSelectedDefense),(p:any)=>controller.resolveHealingPotency(p));
        if(payload)report("healingPayload",[payload]);
        captureConditionalApplication(controller.session,node);applyDeathProtection(controller.session,node,p=>report("deathProtectionApplication",[p]));
        const vital=applyVital(controller.session,node);if(vital)report("vitalApplication",[vital]);
        const resurrection=applyResurrection(controller.session,node);if(resurrection)report("resurrection",[resurrection]);
        applyAura(controller.session,node,p=>report("auraApplication",[p]));
        const dispel=applyDispel(controller.session,node);if(dispel)report("dispel",[dispel]);
        const absolute=absoluteHealingApplication(controller.session,node);
        if(absolute)report("absoluteHealing",[absolute]);
        const link=friendlyLinkApplication(controller.session,node);
        if(link)report("friendlyLink",[link]);
        const melee=meleeControlApplication(controller.session,node);if(melee)report("meleeControl",[melee]);
        const utility=utilityApplication(controller.session,node);if(utility)report("utilityApplication",[utility]);
    },
    nativePartyBuffs: (time:number,modifiers:any[],target?:number)=>partyBuffs(controller.session,time,modifiers,target,markers),
    timeline: {
        duringUntargetable: (time: number) => false,
        nextTargetableAfter: (time: number) => time,
        getBuffMarkers: () => markers,
    },
    resolvePotency: (p: any) => resolve(p, "damage"),
    resolveHealingPotency: (p: any) => {if(!deferConditionalHealing(controller.session,p))resolve(p,"healing");},
    resolveOverTimePotency: (p: any, kind: string) => resolve(p, kind === "damage" ? "dot" : "hot"),
};
for (const name of ["reportAutoTick", "reportDotTick", "reportHotTick", "reportHoTTick", "reportInterruption",
    "reportLucidTick", "reportManaTick", "reportOverTimeDrop", "reportOverTimeStart", "reportWarning",
    "reportMeditateTick", "reportComboBreak"]) {
    controller[name] = (...args: any[]) => report(name, args);
}
