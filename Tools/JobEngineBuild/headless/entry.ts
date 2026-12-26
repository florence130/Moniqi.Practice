import { bardRotation100, edenAutoTiming } from "./numeric-timing";
import { edenDanceProfile } from "./native-grants";
import { captureGrants } from "./native-grants";
import { validateDsrLeyLines,useSelectedRetrace,prepareDsrLeyLines,confirmDsrLeyLines,geometryDsrLeyLines,retireDsrLeyLines,cancelDsrLeyLines,dsrLeyLinesState } from "./dsr-blm-ley-lines";
import { edenSheltronProfile } from "./healing-payloads";
import { validateDsrShake } from "./dsr-war-shake";
import { validateDsrWhm,prepareDsrWhm,cancelDsrWhm,dsrWhmState,confirmDsrBenison,retireDsrBenison } from "./dsr-whm-support";
import { resurrectionRule,confirmedResurrection } from "./resurrection";
import { initializeSourceLife, transitionSourceLife } from "./source-life";
import { deathRule,prepareDeathProtection,confirmDeathProtection,deathProtectionState,previewDeathDamage,confirmDeathDamage,confirmDeathHealing,deathRecovery,retireDeathProtection } from "./death-protection";
import { synchronizePersistentPet,cancelPersistentSummon } from "./persistent-pets";
import { validatePetNumeric, initializePetNumeric } from "./pet-numeric";
import { initializeQueen } from "./machinist";
import { validateBarrage } from "./barrage";
import { validateDream,initializeDream } from "./dream-within-a-dream";
import { validateBunshin, confirmedBunshin, retireBunshin, cancelBunshinInput, retireBunshinTarget } from "./bunshin";
import { petCommandRule,preparePetCommand,petCommandEffectState,retirePetChannel } from "./pet-commands";
import { GameConfig, makeDefaultConfig } from "../../../Sources/Combat/External/xivintheshell/src/Game/GameConfig";
import { getGameState } from "../../../Sources/Combat/External/xivintheshell/src/Game/Jobs";
import { Debug } from "../../../Sources/Combat/External/xivintheshell/src/Game/Common";
import { ALL_JOBS, JOBS } from "../../../Sources/Combat/External/xivintheshell/src/Game/Data/Jobs";
import { GAUGES, RESOURCES, STATUSES } from "../../../Sources/Combat/External/xivintheshell/src/Game/Data";
import { actionData, actionDataAudit, manualButton } from "./action-data";
import { initializeActionData } from "./action-data-catalog";
import { getAllResources } from "../../../Sources/Combat/External/xivintheshell/src/Game/Resources";
import { skillNode } from "../../../Sources/Combat/External/xivintheshell/src/Controller/Record";
import { getAllSkills, jobHasSkill, getAutoReplacedSkillName, getConditionalReplacement } from "../../../Sources/Combat/External/xivintheshell/src/Game/Skills";
import { controller, events, markers, report } from "./controller";
import { validateSmnAutoApplication } from "./smn-auto-application";
import "../../../Sources/Combat/External/xivintheshell/src/Game/Jobs/RoleActions";
import { applyLevelCorrections } from "./level-corrections";
import { CURRENT_GAME_COMBAT_PATCH } from "../../../Sources/Combat/External/xivintheshell/src/Controller/Common";
import profile from "./rule-profile.json";
import { confirmedDamage, initializeSamuraiRecovery } from "./reactions";
import { initializeEarth,earthIncoming } from "./mnk-earth";
import { initializeMnkWindows } from "./mnk-status-windows";
import { initializeMeleeUtilities } from "./melee-utilities";
import { prepareUtility } from "./utility-application";
import { initializeRoleResistance } from "./role-resistance";
import { retireBrotherhood } from "./mnk-brotherhood";
import { partyCatalog, setPartyEffects, resolvePartyBuff } from "./party-effects";
import { registerConfirmedShield, confirmedShieldBreak, retireConfirmedShield, preparePepsis, confirmPepsis } from "./shield-reactions";
import { observePartyAction } from "./party-reactions";
import { groundInputAlias,groundEffectAlias,prepareGroundInput,confirmGroundEffect,groundRecipients,retireGroundEffect } from "./ground-effects";
import { validateCnPotencies,initializeCnPotencies } from "./cn-potencies";
import { validateCnConditionalPotencies,initializeCnConditionalPotencies } from "./cn-conditional-potencies";
import { confirmConditionalHealing,observeConditionalDamage,retireConditionalHealing,conditionalHealingState,cancelConditionalInput } from "./conditional-healing";
import { vitalRule,prepareVital,vitalStates,retireVital,vitalPlan,cancelVital } from "./vital-states";
import { dispelRule } from "./dispel";
import { absoluteHealingRule } from "./absolute-healing";

import { layeredRule,prepareLayeredInput,layeredState,confirmLayer,breakLayer,retireLayer } from "./layered-barriers";
import { friendlyLinkCatalog,initializeFriendlyLinks,prepareFriendlyLinkInput,cancelFriendlyLinkInput,retireFriendlyLink,friendlyLinkState } from "./friendly-links";
import { healingPayloadCatalog,healingPayloadRule,prepareHealingPayload,cancelHealingPayload,retireHealingPayload,healingPayloadState,confirmedPayloadRecovery,validateDivineVeil90 } from "./healing-payloads";
import { hitRecoveryCatalog,hitRecoveryAction,confirmedHitRecovery } from "./hit-recovery";

import { prepareFieldInput,fieldGeometry,fieldState,retireField } from "./ground-fields";
import { prepareReceivedHealing,setReceivedHealing } from "./received-healing";
import { prepareSourceHealingMagic,setSourceHealingMagic } from "./source-healing-magic";
import { multiCenterCatalog,multiCenterRule,prepareMultiCenter } from "./multicenter-healing";
import { linkedHealingCatalog,confirmedLinkedHealing } from "./linked-healing";
import { weaponRecoveryCatalog,weaponRecoveryRule,confirmedWeaponRecovery } from "./weapon-hit-recovery";
import { auraCatalog,auraRule,prepareAura,auraState,auraGeometry,retireAura,cancelAuraInput } from "./dynamic-auras";
import { validateEncounterProfile,setEncounterEffects } from "./encounter-target-effects";
import { ownedNumericSession,validateNumericProfile,validateHealingProfile } from "./numeric-inputs";
import { initializeAttributeTimeline } from "./attribute-timeline";
import { validateAutoApplication,validateAutoNumeric,confirmedAutoApplication,retireAutoApplications } from "./auto-application";

initializeActionData();applyLevelCorrections();

function initializeReaperEnshroud(game: ReturnType<typeof getGameState>) {
    // Both exitEnshroud and the natural resource drop consume this session's status.
    // The pinned exit spends only one of each stack and the timer bypasses exit entirely.
    const status = game.resources.get("ENSHROUDED");
    const consume = status.consume.bind(status);
    status.consume = (amount: number) => {
        consume(amount);
        if (status.availableAmountIncludingDisabled() > 0) return;
        for (const key of ["LEMURE_SHROUD", "VOID_SHROUD", "OBLATIO", "ENHANCED_CROSS_REAPING", "ENHANCED_VOID_REAPING"] as const) {
            const resource = game.resources.get(key);
            const stacks = resource.availableAmountIncludingDisabled();
            if (stacks > 0) resource.consume(stacks);
            // The fifth Reaping already spent the last stack but left its timer running.
            resource.removeTimer();
        }
    };
}

// Skill identities and input aliases are fixed at initialization. Keep only these
// in the index; potency, replacements, availability and combo state stay live.
// Session-only additions must not leak through full rows, indexed lookups, or direct input.
function admitsSkill(session: any, key: string) {
    return session.game.job !== "SMN" || key !== "PHYSICK" || ownedNumericSession(session);
}
function sessionSkills(job: Parameters<typeof getAllSkills>[0], session?: any) {
    const skills = [...getAllSkills(job)];
    return job === "SMN" && !(session && ownedNumericSession(session))
        ? skills.filter(([key]) => key !== "PHYSICK") : skills;
}
function indexEdenSkills(session: any) {
    const job = session.game.job;
    const all = sessionSkills(job, session);
    const byId = new Map<number, typeof all>();
    const native: typeof all = [];
    const byKey = new Map<string, typeof all>();
    for (const entry of all) {
        const key = entry[0];
        byKey.set(key, [entry]);
        const id = actionData(job, key)?.id ?? groundInputAlias(job, key);
        if (id != null && id > 0) native.push(entry);
        if (id == null) continue;
        const bucket = byId.get(id);
        if (bucket) bucket.push(entry);
        else byId.set(id, [entry]);
    }
    const tiers = new Map<string, typeof all[number][0]>();
    const syncedButtons = new Set<string>();
    if (session.game.config.level === 80 && ownedNumericSession(session)) {
        // Some jobs only declare the forward trait. Invert that edge only when
        // it has a unique unlocked predecessor. Never invert a proc or combo.
        const previous = new Map<string, typeof all[number][0] | null>();
        for (const [key, skill] of all) {
            const next = skill.autoUpgrade?.otherSkill;
            if (next) previous.set(next, previous.has(next) ? null : key);
        }
        for (const [key, skill] of all) {
            let tier = getAutoReplacedSkillName(job, key, 80);
            // The pinned AST trait says 82 for both steps. CN Action 16555
            // and the source spell itself unlock Malefic IV at 72.
            if (job === "AST" && tier === "MALEFIC_III") tier = "MALEFIC_IV";
            const seen = new Set<string>();
            while ((byKey.get(tier)?.[0][1].unlockLevel ?? 0) > 80 && !seen.has(tier)) {
                seen.add(tier);
                const lower = previous.get(tier);
                if (!lower) break;
                tier = lower;
            }
            if ((byKey.get(tier)?.[0][1].unlockLevel ?? Infinity) > 80) continue;
            if (tier !== key) tiers.set(key, tier);
            if (skill.startOnHotbar && skill.unlockLevel <= 80) syncedButtons.add(tier);
        }
    }
    return { all, byId, byKey, native, tiers, syncedButtons };
}

const sessions = new Map<string, any>();
const probes: Record<string,string> = { PLD:"FAST_BLADE",WAR:"HEAVY_SWING",DRK:"HARD_SLASH",GNB:"KEEN_EDGE",
    WHM:"GLARE_III",SCH:"BROIL_IV",AST:"FALL_MALEFIC",SGE:"DOSIS_III",MNK:"BOOTSHINE",DRG:"TRUE_THRUST",
    NIN:"SPINNING_EDGE",SAM:"HAKAZE",RPR:"SLICE",VPR:"STEEL_FANGS",BRD:"BURST_SHOT",MCH:"HEATED_SPLIT_SHOT",
    DNC:"CASCADE",BLM:"BLIZZARD",SMN:"RUIN_III",RDM:"JOLT_III",PCT:"FIRE_IN_RED" };
let active: any;
function select(id: string) {
    const session = sessions.get(id);
    if (!session) throw new Error("Unknown job session");
    active = session;
    controller.session = session;
    controller.game = session.game;
    controller.gameConfig = session.game.config;
    controller.record.config = session.game.config;
    events.length = 0;
    markers.splice(0, markers.length, ...session.markers);
    return session;
}
// Slot membership and metadata are fixed by the versioned job constructor.
// Re-read every live slot, pending timer, grant and cooldown on each snapshot.
function snapshotCatalog(game: any) {
    const resourceSlots: any[] = [], hostileSlots: any[] = [], cooldownSlots: any[] = [];
    getAllResources(game.job).forEach((info, key) => {
        if (info.isCoolDown) { cooldownSlots.push({key}); return; }
        const data = (RESOURCES as any)[key];
        const statusId = data?.id ?? null;
        if (data?.specialDebuff || game.debuffs.hasAny(key)) hostileSlots.push({key, statusId});
        else resourceSlots.push({key, grantKey:key+":self", statusId, name:data?.label?.zh ?? data?.name ?? key, timeout:info.maxTimeout});
    });
    return {resourceSlots, hostileSlots, cooldownSlots};
}

function state(session: any, encodeAdvance = false) {
    synchronizePersistentPet(session);
    const resources: any[] = [];
    const debuffs: any[] = [];
    const cooldowns: any[] = [];
    const slots: ReturnType<typeof snapshotCatalog> = session.edenAutoTiming === edenAutoTiming ||
        session.numericProfile === "cn-2026.10.06-numeric80-v1" || session.numericProfile === "cn-2026.10.06-numeric90-v1"
        ? (session.snapshotCatalog ??= snapshotCatalog(session.game)) : snapshotCatalog(session.game);
    // Only owned, versioned sessions have a persistent catalogue eligible for reuse.
    // Keep one idle JSON row per slot. Never cache a live resource or cooldown object:
    // jobs can replace them, and a press can change a slot without advancing time.
    const encode = encodeAdvance && session.game.nativePartyOwned === true && slots === session.snapshotCatalog;
    for (const slot of slots.cooldownSlots) {
        const key = slot.key;
        const cd = session.game.cooldowns.get(key);
        // In the pinned CoolDown implementation stacksAvailable() delegates to
        // the same base availableAmount(). Keep both reads on the reference path.
        const value = cd.availableAmount(), stacks = encode ? value : cd.stacksAvailable();
        const nextStack = cd.timeTillNextStackAvailable();
        const currentStackCd = cd.currentStackCd(), maxStacks = cd.maxStacks();
        const idle = encode && nextStack === 0;
        const prior = idle && slot.idle;
        if (prior && prior.value === value && prior.stacks === stacks &&
            prior.currentStackCd === currentStackCd && prior.maxStacks === maxStacks) {
            cooldowns.push(prior.json);
            continue;
        }
        const row = { key, value, stacks, nextStack, currentStackCd, maxStacks };
        const output = encode ? JSON.stringify(row) : row;
        if (idle) slot.idle = { value, stacks, currentStackCd, maxStacks, json:output };
        cooldowns.push(output);
    }
    for (const slot of slots.hostileSlots) {
        const key = slot.key;
        for (let target=1;target<=16;target++) {
            const r=session.game.debuffs.get(key,target);
            const value=r.availableAmountIncludingDisabled();
            if(value>0||r.pendingChange?.timeTillEvent>0)
                debuffs.push({key,target,value,remaining:r.pendingChange?.timeTillEvent??0,ticks:r.tickCount,statusId:slot.statusId,grant:session.nativeGrants?.get(key+":"+target)??null});
        }
    }
    for (const slot of slots.resourceSlots) {
        const key = slot.key;
        const r = session.game.resources.get(key);
        const value = r.availableAmountIncludingDisabled(), max = r.maxValue, enabled = r.enabled;
        const pending = r.pendingChange, grant = session.nativeGrants?.get(slot.grantKey) ?? null;
        // The shell stores the enemy's Wildfire timer in the caster's resource list.
        // Mirror the original potency target without introducing a second duration.
        if (key === "WILDFIRE" && session.game.nativePartyOwned && value > 0 && pending && grant?.actionId === 2878) {
            const targets = r.node?.getDotPotencies("WILDFIRE")[0]?.targetList;
            if (targets?.length === 1) debuffs.push({key:"WILDFIRE_TARGET",target:targets[0],value,
                remaining:pending.timeTillEvent,ticks:0,statusId:861,grant});
        }
        const idle = encode && pending == null && grant === null;
        const prior = idle && slot.idle;
        if (prior && prior.value === value && prior.max === max && prior.enabled === enabled) {
            resources.push(prior.json);
            continue;
        }
        const row = { key, name:slot.name, value, max, enabled, statusId:slot.statusId,
            remaining:pending?.timeTillEvent ?? null, timerDuration:pending?.delay ?? null, timeout:slot.timeout, grant };
        const output = encode ? JSON.stringify(row) : row;
        if (idle) slot.idle = { value, max, enabled, json:output };
        resources.push(output);
    }
    const head = { id: session.id, job: session.game.job, level: session.game.config.level, ownedMnk100:session.ownedMnk100===true, time: session.game.time,
        ...(session.game.nativePartyOwned && session.game.job === "SMN" ?
            {primalLockRemaining: session.game.cooldowns.get("cd_SUMMON_LOCKOUT").timeTillNextStackAvailable()} : {}),
        ...(session.summonExpiresAt > session.game.time ? {summonTimeRemaining: session.summonExpiresAt - session.game.time} : {}),
        ...(session.game.nativeQueen?.canOverdrive() ? {queenCanOverdrive:true} : {}),
        ...(session.game.nativeQueen?.departing ? {queenDeparting:true} : {}),
        sourceCanAct: !session.sourceLife?.dead && session.game.timeTillAnySkillAvailable() <= Debug.epsilon,
        // The host may coalesce idle remote frames, never across an engine event.
        nextEventSeconds: session.game.eventsQueue.reduce((at:number, e:any) => Math.min(at,e.timeTillEvent), 30),
        ...(session.numericProfile?{numericProfile:session.numericProfile}:{}),
        ...(session.encounterTargetProfile?{encounterTargetProfile:session.encounterTargetProfile,encounterTargetRevision:session.encounterTargetRevision??0}:{}),
        ...(session.cnPotencyProfile?{cnPotencyProfile:session.cnPotencyProfile}:{}),
        ...(session.cnConditionalProfile?{cnConditionalProfile:session.cnConditionalProfile}:{}),
        ...(session.healingProfile?{healingProfile:session.healingProfile}:{}),
        ...(session.dsrShakeProfile?{dsrShakeProfile:session.dsrShakeProfile}:{}),
        ...(session.dsrHealerSupportProfile?{dsrHealerSupportProfile:session.dsrHealerSupportProfile,dsrBenisons:dsrWhmState(session)}:{}),
        ruleProfile:profile.id,...(session.dsrLeyLinesProfile?{dsrLeyLines:dsrLeyLinesState(session)}:{}),auras:auraState(session),deathProtection:deathProtectionState(session),vitals:vitalStates(session),groundFields:fieldState(session),retiredGroundFields:session.retiredGroundFields??0,petCommandEffects:petCommandEffectState(session) };
    const tail = { layeredShields:layeredState(session),conditionalHeals:conditionalHealingState(session),friendlyLinks:friendlyLinkState(session),healingPayloads:healingPayloadState(session),partyResourceGrants:[...(session.partyResourceGrants?.values()??[])], events: [...events] };
    if (!encode) return { ...head, resources, debuffs, cooldowns, ...tail };
    // Both objects are nonempty (id / events). Preserve property order and use the
    // engine's own JSON encoder for every value, including strings and fractional timers.
    return [JSON.stringify(head).slice(0, -1), ',"resources":[', resources.join(','),
        '],"debuffs":', JSON.stringify(debuffs), ',"cooldowns":[', cooldowns.join(','),
        '],', JSON.stringify(tail).slice(1)].join('');
}
function reusablePrioritySession(session: any) {
    return session.game.nativePartyOwned === true && (session.edenAutoTiming === edenAutoTiming ||
        session.numericProfile === "cn-2026.10.06-numeric80-v1" || session.numericProfile === "cn-2026.10.06-numeric90-v1");
}
type PriorityRow = { key: string, resolvedAction: string };
type PriorityRead = {
    session: any, profile: string, captureRecast: boolean,
    rows: PriorityRow[]
};
function execute(request: any, previous?: PriorityRead) {
    if(request.op==="actionDataAudit")return actionDataAudit();
    if(request.op==="buffCatalog")return {sourceCommit:profile.sourceCommit,...partyCatalog()};
    if(request.op==="friendlyLinkCatalog")return friendlyLinkCatalog();
    if(request.op==="healingPayloadCatalog")return healingPayloadCatalog(request.edenSheltronProfile ?? request.dsrShakeProfile ?? request.divineVeil90Profile);
    if(request.op==="multiCenterHealingCatalog")return multiCenterCatalog();
    if(request.op==="linkedHealingCatalog")return linkedHealingCatalog();
    if(request.op==="weaponRecoveryCatalog")return weaponRecoveryCatalog();
    if(request.op==="auraCatalog")return auraCatalog();
    if(request.op==="hitRecoveryCatalog")return hitRecoveryCatalog();
    if (request.op === "catalog") return { sourceCommit: "a880ff8721bc1f159bbadb1b8276b428f72a6fd7", sourcePatch:CURRENT_GAME_COMBAT_PATCH, ruleProfile:profile, jobs: profile.jobs.map(job => ({ job, role: (JOBS as any)[job].role,
        actions: sessionSkills(job).length, implementationLevel:JOBS[job].implementationLevel, probeAction: probes[job] })) };
    if(request.op === "resourceCatalog")return {jobs:profile.jobs.map(job=>({job,resources:[...getAllResources(job)]
        .filter(([_,info]:any)=>!info.isCoolDown).map(([key,info]:any)=>({key,...info,...(RESOURCES as any)[key]}))}))};
    if (request.op === "create") {
        if (sessions.size >= 32 || typeof request.id !== "string" || !request.id || request.id.length > 64 || sessions.has(request.id) || !profile.jobs.includes(request.job)) throw new Error("Invalid or duplicate job session");
        if(request.ruleProfile!==undefined && request.ruleProfile!==profile.id)throw new Error("Unsupported rule profile");
        const level = request.level ?? 90;
        if (![70,80,90,100].includes(level)) throw new Error("Unsupported level");
        const numericProfile=validateNumericProfile(request.numericProfile,level);
        if (request.edenDanceProfile != null && (request.edenDanceProfile !== edenDanceProfile || request.job !== "DNC" || level !== 100 || request.ownedPartner !== true))
            throw Error("Unsupported recorded Eden dance profile");
        if (request.edenSheltronProfile != null && (request.edenSheltronProfile !== edenSheltronProfile || request.job !== "PLD" ||
            level !== 100 || request.ownedHealingPayloads !== true || request.ownedParty !== true || numericProfile !== "cn-2026.10.06-numeric100-v1"))
            throw Error("Eden Holy Sheltron requires the selected owned level 100 paladin.");
        const painterLandscapeProfile = request.painterLandscapeProfile;
        if (painterLandscapeProfile != null && (painterLandscapeProfile !== "cn-2026.10.06-pct-landscape90-v1" ||
            request.job !== "PCT" || level !== 90 || request.ownedParty !== true || request.ownedGround !== true ||
            numericProfile !== "cn-2026.10.06-numeric90-v1"))
            throw Error("Painter landscape requires the owned level 90 Pictomancer");
        const painterProfile = request.painterProfile;
        if (painterProfile != null && (painterProfile !== "cn-2026.10.06-pct-rotation100-v1" || request.job !== "PCT" ||
            level !== 100 || request.ownedParty !== true || numericProfile !== "cn-2026.10.06-numeric100-v1"))
            throw Error("Painter landscape requires the selected level 100 Pictomancer");
        const ordinaryRecastProfile = request.ordinaryRecastProfile;
        if (ordinaryRecastProfile != null && (ordinaryRecastProfile !== "cn-ordinary-recast100-v1" || level !== 100 ||
            request.ownedParty !== true || !["WHM", "SCH", "RDM", "PLD", "DRK", "SAM"].includes(request.job)))
            throw Error("Ordinary GCD timing requires the selected owned level 100 job.");
        const actionTimingProfile = request.actionTimingProfile;
        if (actionTimingProfile != null && (actionTimingProfile !== "cn-action-timing100-v1" || level !== 100 ||
            request.ownedParty !== true || numericProfile !== "cn-2026.10.06-numeric100-v1"))
            throw Error("Selected action timing requires the owned numerical level 100 job.");
        const dsrShakeProfile=validateDsrShake(request.dsrShakeProfile,request.job,level,numericProfile,request.ownedHealingPayloads===true&&request.ownedParty===true);
        const divineVeil90Profile=validateDivineVeil90(request,level,numericProfile);
        const dsrHealerSupportProfile=validateDsrWhm(request.dsrHealerSupportProfile,request.job,level,numericProfile);
        const dsrLeyLinesProfile=validateDsrLeyLines(request.dsrLeyLinesProfile,request.job,level,numericProfile);
        const tankStatusProfile=request.tankStatusProfile??null;
        if(tankStatusProfile!==null&&(tankStatusProfile!=="cn-2026.10.06-dsr-tank-status90-v1"||level!==90||!["PLD","WAR"].includes(request.job)))
            throw Error("DSR tank status capture requires its independent PLD/WAR90 contract");
        const encounterTargetProfile=validateEncounterProfile(request.encounterTargetProfile,level,numericProfile);
        const cnPotencyProfile=validateCnPotencies(request.cnPotencyProfile,level,numericProfile);
        const cnConditionalProfile=validateCnConditionalPotencies(request.cnConditionalProfile,level,numericProfile,cnPotencyProfile);
        const healingProfile=validateHealingProfile(request.healingProfile,level,numericProfile);
        const autoApplicationProfile=validateAutoApplication(request.autoApplicationProfile,level);
        const autoNumericProfile=validateAutoNumeric(request.autoNumericProfile,level,numericProfile,autoApplicationProfile,request.autoAttackSeconds);
        if (request.edenAutoTiming != null && (request.edenAutoTiming !== edenAutoTiming || level !== 100 ||
            request.ownedParty !== true || !autoNumericProfile)) throw Error("Eden auto timing requires owned level 100 weapon settlement.");
        const petNumericProfile=validatePetNumeric(request.petNumericProfile,level,numericProfile,request.job);
        const barrageProfile=validateBarrage(request.barrageProfile,level,numericProfile,request.job);
        if (request.bardProfile != null && (request.bardProfile !== bardRotation100 || level !== 100 || request.job !== "BRD" ||
            request.ownedParty !== true || !barrageProfile || !numericProfile)) throw Error("The bard rotation requires an owned level 100 BRD with barrage settlement.");
        const dreamProfile=validateDream(request.dreamProfile,level,numericProfile,request.job);
        const bunshinProfile=validateBunshin(request.bunshinProfile,level,numericProfile,request.job);
        const smnAutoApplicationProfile=validateSmnAutoApplication(request.smnAutoApplicationProfile,level,numericProfile,request.job);
        const config = new GameConfig({ ...makeDefaultConfig(request.job, level), countdown: 0,
            procMode: "RNG", randomSeed: request.seed ?? "moniqi", ...request.stats, job: request.job, level });
        const session: any = { id: request.id, actionTimingProfile, ordinaryRecastProfile, painterProfile, painterLandscapeProfile, bardProfile: request.bardProfile, edenAutoTiming: request.edenAutoTiming, edenDanceProfile: request.edenDanceProfile, edenSheltronProfile: request.edenSheltronProfile, numericProfile, dsrLeyLinesProfile, dsrHealerSupportProfile, dsrShakeProfile, divineVeil90Profile, tankStatusProfile, encounterTargetProfile, cnPotencyProfile, cnConditionalProfile, healingProfile, autoApplicationProfile, autoNumericProfile, petNumericProfile, barrageProfile, dreamProfile, bunshinProfile, smnAutoApplicationProfile, markers: [], sequence: new Map(), reactions:new Map(), actions: 0, eventSequence:0,
            nodes:new Map(),potencies:new Set(),ownedMnk100:request.ownedMnk100===true&&request.job==="MNK"&&level===100,ownedMnkEarth:request.ownedMnkEarth===true,ownedAuras:request.ownedAuras===true,ownedWeaponRecovery:request.ownedWeaponRecovery===true,ownedHealingPayloads:request.ownedHealingPayloads===true };
        controller.gameConfig = config;
        session.ownedSamurai90 = request.ownedSamurai90 === true && request.job === "SAM" && level === 90 && !!numericProfile;
        controller.session = session;
        session.game = getGameState(config);
        if (request.job === "RPR" && level >= 90) initializeReaperEnshroud(session.game);
        // Every simulated melee attack satisfies its facing requirement, including job-specific potency modifiers.
        session.game.hitPositional = () => true;
        // Pre-pull support inputs advance the owned clock. A first hostile action must
        // never backfill swings for those elapsed seconds (e.g. Reassemble into Drill).
        session.game.nativeMonotonicAutoStart = level !== 100 || session.ownedMnk100 || session.edenAutoTiming === edenAutoTiming;
        initializeCnPotencies(session);
        initializeCnConditionalPotencies(session);
        initializeDream(session);
        session.resolveBunshin=(p:any)=>controller.resolvePotency(p);
        initializePetNumeric(session);
        initializeAttributeTimeline(session,request.attributeTimeline);
        session.selectedMonkEarth100 = request.monkEarthProfile === "cn-2026.10.06-mnk-earth-native100-v1" &&
            request.job === "MNK" && level === 100 && session.ownedMnkEarth;
        initializeEarth(session);
        initializeSamuraiRecovery(session);
        initializeMnkWindows(session);
        initializeMeleeUtilities(session,request.ownedMeleeUtilities===true);
        initializeRoleResistance(session,request.roleResistanceProfile);
        session.ownedPetCommands=request.ownedPetCommands===true;
        session.ownedPersistentSummons=request.ownedPersistentSummons===true;
        session.ownedGround=request.ownedGround===true;
        session.ownedConditional=request.ownedConditional===true;
        session.ownedAbsolute=request.ownedAbsolute===true;session.ownedVitals=request.ownedVitals===true;session.ownedDeathProtection=request.ownedDeathProtection===true;session.ownedDispel=request.ownedDispel===true;session.ownedResurrection=request.ownedResurrection===true;session.ownedMultiCenter=request.ownedMultiCenter===true;
        session.ownedLayered=request.ownedLayered===true;
        session.ownedCombo=request.ownedCombo===true;
        session.ownedHitRecovery=request.ownedHitRecovery===true;
        session.resolveConditionalHealing=(p:any)=>controller.resolveHealingPotency(p);
        session.game.nativePartyOwned=request.ownedParty===true;
        initializeQueen(session.game);
        session.game.nativeAddersgallClock = request.job === "SGE" && ownedNumericSession(session);
        session.game.ownedTankStance = request.ownedTankStance === true && [80, 90, 100].includes(session.game.config.level);
        if(request.autoAttackSeconds!=null){
            if(!Number.isFinite(request.autoAttackSeconds)||request.autoAttackSeconds<1||request.autoAttackSeconds>10)throw new Error("Invalid native weapon delay");
            session.game.nativeWeaponDelay=request.autoAttackSeconds;
        }
        sessions.set(request.id, session);
        select(request.id);
        initializeFriendlyLinks(session,request.ownedFriendlyLinks===true);
        if(request.ownedPartner===true&&request.job==="DNC")
            for(const key of ["CLOSED_POSITION","DANCE_PARTNER"])session.game.tryConsumeResource(key,true);
        const initial = state(session);
        if (typeof initial !== "string") initializeSourceLife(session, initial.resources);
        return initial;
    }
    if (request.op === "dispose") { sessions.delete(request.id); return { disposed: true }; }
    const session = select(request.id);
    if (request.op === "dsrThordanOpening") {
        if (session.game.config.level !== 90 || !session.encounterTargetProfile || session.thordanOpeningUsed)
            throw new Error("The DSR P2 opening requires a selected level 90 session and can occur only once.");
        // Restore charges with the original cooldown implementation. Never tick the job, resources, or pending events.
        getAllResources(session.game.job).forEach((info: any, key: any) => {
            if (!info.isCoolDown) return;
            const cooldown = session.game.cooldowns.get(key);
            cooldown.restore(cooldown.timeTillNextStackAvailable() + cooldown.maxStacks() * cooldown.currentStackCd() + 1);
        });
        session.thordanOpeningUsed = true;
        return state(session);
    }
    if (request.op === "settleDsrColor") {
        const node = session.nodes.get(request.sequence);
        if (!node?.nativeDsrColor || !node.nativeColorReported || node.nativeCancelled ||
            typeof request.hit !== "boolean" || !node.nativeColorEffect)
            throw Error("Color settlement requires the original unconsumed damage event");
        const effect = node.nativeColorEffect;
        delete node.nativeColorEffect;
        if (request.hit) captureGrants(session, session.game, node, effect);
        return state(session);
    }
    if (request.op === "settlePainterCast") {
        const node = session.nodes.get(request.sequence);
        if (!session.painterProfile || !node?.nativePainterCast || node.nativeCancelled)
            throw Error("Pictomancer cast settlement requires an uncancelled cast input");
        node.nativePainterSettled = true;
        const effect = node.nativeColorEffect;
        delete node.nativeColorEffect;
        if (effect) captureGrants(session, session.game, node, effect);
        return state(session);
    }
    if(request.op==="confirmedBunshin")return {...confirmedBunshin(session,request),state:state(session)};
    if(request.op==="retireBunshin")return {...retireBunshin(session,request.origin),state:state(session)};
    if(request.op==="retirePetChannel")return {...retirePetChannel(session,request.instance),state:state(session)};
    if(request.op==="confirmedPayloadRecovery")return confirmedPayloadRecovery(session,request);
    if(request.op==="confirmedLinkedHealing")return confirmedLinkedHealing(session,request);
    if(request.op==="auraGeometry")return auraGeometry(session,request);
    if(request.op==="retireAura")return retireAura(session,request.instance);
    if(request.op==="confirmedWeaponRecovery")return confirmedWeaponRecovery(session,request);
    if(request.op==="confirmedHitRecovery")return confirmedHitRecovery(session,request);
    if(request.op==="retireFriendlyLink")return {...retireFriendlyLink(session,request),state:state(session)};
    if (request.op === "painterLandscape") {
        const buff = session.nativeGrants?.get("INSPIRATION:self");
        if ((!session.painterProfile && !session.painterLandscapeProfile) || typeof request.inside !== "boolean" || !buff || buff.sequence !== request.origin || buff.actionId !== 34675)
            throw Error("Landscape geometry requires the original Starry Muse grant");
        const inspiration = session.game.resources.get("INSPIRATION");
        if (inspiration.availableAmountIncludingDisabled() > 0 && inspiration.enabled !== request.inside)
            session.game.requestToggleBuff("INSPIRATION");
        return state(session);
    }
    if(request.op==="confirmDsrLeyLines")return {...confirmDsrLeyLines(session,request),state:state(session)};
    if(request.op==="geometryDsrLeyLines")return {...geometryDsrLeyLines(session,request),state:state(session)};
    if(request.op==="retireDsrLeyLines")return {...retireDsrLeyLines(session,request),state:state(session)};
    if(request.op==="confirmDsrBenison")return {...confirmDsrBenison(session,request),state:state(session)};
    if(request.op==="retireDsrBenison")return {...retireDsrBenison(session,request),state:state(session)};
    if(request.op==="retireHealingPayload")return {...retireHealingPayload(session,request.instance),state:state(session)};
    if(request.op==="confirmLayer")return {...confirmLayer(session,request),state:state(session)};
    if(request.op==="breakLayer")return {...breakLayer(session,request),state:state(session)};
    if(request.op==="retireLayer")return {...retireLayer(session,request),state:state(session)};
    if(request.op==="registerConfirmedShield")return {...registerConfirmedShield(session,request),state:state(session)};
    if(request.op==="confirmPepsis"){confirmPepsis(session,request);return {state:state(session)};}
    if(request.op==="confirmedShieldBreak")return {...confirmedShieldBreak(session,request),state:state(session)};
    if(request.op==="retireConfirmedShield")return {...retireConfirmedShield(session,request),state:state(session)};
    if(request.op==="confirmGroundEffect")return {...confirmGroundEffect(session,request),state:state(session)};
    if(request.op==="groundRecipients")return {...groundRecipients(session,request),state:state(session)};
    if(request.op==="retireGroundEffect")return {...retireGroundEffect(session,request),state:state(session)};
    if(request.op==="partyAction")return {...observePartyAction(session,request),state:state(session)};
    if(request.op==="confirmConditionalHeal")return {...confirmConditionalHealing(session,request),state:state(session)};
    if(request.op==="conditionalDamage")return {...observeConditionalDamage(session,request),state:state(session)};
    if(request.op==="retireConditionalHeal")return {...retireConditionalHealing(session,request),state:state(session)};
    if(request.op==="retireConditionalInput"){cancelConditionalInput(session,request.sequence);return state(session);}
    if(request.op==="partnerLost"){
        if(session.game.job!=="DNC")throw Error("Only DNC owns a dance-partner binding");
        for(const key of ["CLOSED_POSITION","DANCE_PARTNER","STANDARD_FINISH_PARTNER","ESPRIT_PARTNER"])
            session.game.tryConsumeResource(key,true);
        return state(session);
    }
    if(request.op==="receivedHealing"){setReceivedHealing(session,request.windows);return {accepted:true};}
    if(request.op==="fieldGeometry")return fieldGeometry(session,request);
    if(request.op==="retireField"){retireField(session,request.instance);return {retired:true};}
    if(request.op==="sourceHealingMagic"){setSourceHealingMagic(session,request.windows);return {accepted:true};}
    if(request.op==="encounterTargetEffects"){return {accepted:true,revision:setEncounterEffects(session,request.windows)};}
    if(request.op==="partyEffects"){setPartyEffects(session,request.windows,ownedNumericSession(session));return {accepted:true};}
    if(request.op==="resolveBuff"){
        return {info:resolvePartyBuff(request.statusId,request.stacks,ownedNumericSession(session))??null};
    }
    if(session.faulted && request.op!=="snapshot")throw new Error("A partially failed source mutation requires disposing this job session");
    if(request.op==="confirmedAutoApplication")return {...confirmedAutoApplication(session,request),state:state(session)};
    if(request.op==="retireAutoApplications")return retireAutoApplications(session);
    if (request.op === "advance") {
        if (!Number.isFinite(request.seconds) || request.seconds < 0 || request.seconds > 30) throw new Error("Invalid advance interval");
        if(request.autoAvailable!=null)session.autoAvailable=request.autoAvailable===true;
        if(session.autoApplicationProfile)session.autoTarget=request.autoTarget??null;
        // An owned party pull permits combat-only abilities even for a healer
        // who has not attacked. Do not toggle autos or manufacture a hit.
        if (request.partyEngaged === true && ownedNumericSession(session) && !session.game.isInCombat())
            session.game.resources.get("IN_COMBAT").gain(1);
        if(request.autoEnabled!=null){
            const enabled=session.game.resources.get("AUTOS_ENGAGED").availableAmount()>0;
            if(request.autoEnabled!==enabled)session.game.toggleAutosEngaged();
            if(request.autoEnabled&&request.autoAvailable&&!session.game.isInCombat())session.game.resources.get("IN_COMBAT").gain(1);
        }
        // A held swing stays due. Running its callback while unavailable would spend a full weapon recast.
        if (request.holdSwing === true && request.autoEnabled === true && session.autoApplicationProfile &&
            session.game.job === "DRG" && session.game.config.level === 100) {
            for (const event of session.game.eventsQueue) {
                if (!event.canceled && (event.name === "aa tick" || event.name === "stored auto") &&
                    event.timeTillEvent <= request.seconds + 1e-6)
                    event.timeTillEvent = request.seconds + 1e-5; // Keep clear of the engine's 1e-6 tick tolerance.
            }
        }
        const ninja = session.game;
        // The upstream tracker normally clears on the third sign. A timed-out partial
        // sequence must also end in managed training and duty sessions.
        const advancingTenChiJin = ninja.job === "NIN" && (session.encounterTargetProfile ||
            (ninja.nativePartyOwned && session.numericProfile && [80, 90, 100].includes(ninja.config.level))) &&
            ninja.hasResourceAvailable("TEN_CHI_JIN");
        const cancelChannel = request.cancelFlamethrower === true && session.game.job === "MCH" ||
            request.cancelMeditate === true && session.ownedSamurai90;
        if (cancelChannel) session.game.cancelChanneledSkills();
        // Temporal displacement holds recasts and personal durations. The event
        // queue must still run damage, healing, mana and Lucid Dreaming ticks.
        const hold = request.holdJobTimers === true && ownedNumericSession(session) && ninja.config.level === 80;
        if (hold) {
            const seen = new Set();
            for (const {key} of session.snapshotCatalog.resourceSlots) {
                if (key === "MANA" || !(key in STATUSES || key in GAUGES)) continue;
                const timer = ninja.resources.get(key).pendingChange;
                if (timer && !timer.canceled && timer.timeTillEvent > 0 && !seen.has(timer)) {
                    timer.timeTillEvent += request.seconds;
                    seen.add(timer);
                }
            }
            ninja.nativeHoldJobTimers = true;
        }
        try{session.game.tick(request.seconds);}catch(error){session.faulted=true;throw error;}
        finally { if (hold) ninja.nativeHoldJobTimers = false; }
        if (cancelChannel) session.game.cancelChanneledSkills();
        if (advancingTenChiJin && !ninja.hasResourceAvailable("TEN_CHI_JIN") && !ninja.hasResourceAvailable("MUDRA")) {
            ninja.resources.get("MUDRA_TRACKER").overrideCurrentValue(0);
            ninja.resources.get("BUNNY").overrideCurrentValue(0);
        }
        return state(session, true);
    }
    if (request.op === "sourceDeath" || request.op === "sourceRevived") {
        transitionSourceLife(session, request);
        return {state: state(session)};
    }
    if(request.op==="initializeResurrectionMana"){
        if(!session.ownedResurrection||session.nodes.size!==0||!request.target||!Number.isInteger(request.revision)||request.revision<1||!Number.isInteger(request.mana)||request.mana<0||request.mana>session.game.resources.get("MANA").maxValue)throw Error("Initial resurrected source mana lacks exact native admission");
        session.game.resources.get("MANA").overrideCurrentValue(request.mana);return {state:state(session)};
    }
    if(request.op==="retireUnreleasedInputs"){
        if(!Array.isArray(request.sequences)||request.sequences.length>4096)throw Error("Invalid source life retirement");
        for(const origin of request.sequences){const node=session.nodes.get(origin);if(!node||!session.sequence.get(origin)?.receipt.accepted)throw Error("Source life retirement lost original input");delete node.nativeColorEffect;node.nativeCancelled=true;node.nativeResurrectionRetired=true;}
        for(const key of ["MOVEMENT","NOT_CASTER_TAXED"]){const r=session.game.resources.get(key);r.removeTimer();r.overrideCurrentValue(r.maxValue);}return {retired:true};
    }
    if(request.op==="confirmedResurrection")return {...confirmedResurrection(session,request),state:state(session)};
    if(request.op==="confirmDeathProtection")return {...confirmDeathProtection(session,request),state:state(session)};
    if(request.op==="previewDeathDamage")return previewDeathDamage(session,request);
    if(request.op==="confirmDeathDamage")return {...confirmDeathDamage(session,request,p=>report("deathProtectionExpired",[p])),state:state(session)};
    if(request.op==="confirmDeathHealing")return {...confirmDeathHealing(session,request),state:state(session)};
    if(request.op==="deathRecovery")return deathRecovery(session,request);
    if(request.op==="retireDeathProtection")return {...retireDeathProtection(session,request),state:state(session)};
    if(request.op==="vitalPlan")return vitalPlan(session,request);
    if(request.op==="retireVital"){retireVital(session,request.instance);return {retired:true};}
    if (request.op === "markers") { session.markers = request.markers; return state(session); }
    if(request.op === "cancelInput"){
        const node=session.nodes.get(request.sequence);
        if(!node)throw new Error("Unknown accepted input");
        cancelBunshinInput(session,request.sequence);
        cancelConditionalInput(session,request.sequence);
        cancelFriendlyLinkInput(session,node);
        cancelAuraInput(session,node);
        cancelHealingPayload(node);cancelDsrWhm(node);cancelDsrLeyLines(session,node);
        if(request.retireVital===true)cancelVital(session,node);
        if(request.retireDeath===true){node.nativeDeathCancelled=true;if(node.nativeDeathInstance)retireDeathProtection(session,{instance:node.nativeDeathInstance});}
        if(request.retireDispel===true&&dispelRule(session,node.info.skillName))node.nativeDispelRetired=true;
        if(request.retireMultiCenter===true&&node.nativeMultiCenter)node.nativeMultiCenter.retired=true;
        if(request.retirePersistentSummon===true)cancelPersistentSummon(session,node);
        if(request.retireResurrection===true&&resurrectionRule(session,node.info.skillName))node.nativeResurrectionRetired=true;
        // Only the current unconfirmed cast owns its GCD. A late or duplicate cancel
        // must not clear the next spell, an ability or a shared recast group.
        if(node.nativeCancelled) return {cancelled:true,confirmed:false,state:state(session)};
        if(session.castingGcd === node && !node.nativeConfirmed){
            const gcd=session.game.cooldowns.get("cd_GCD");
            gcd.restore(gcd.timeTillNextStackAvailable());
            delete session.castingGcd;
        }
        if(node.nativePainterCast&&!node.nativePainterSettled){
            delete node.nativeColorEffect;
            node.nativeCancelled=true;
            for(const key of ["MOVEMENT","NOT_CASTER_TAXED"]){const r=session.game.resources.get(key);r.removeTimer();r.overrideCurrentValue(r.maxValue);}
            return {cancelled:true,confirmed:false,state:state(session)};
        }
        if(node.nativeConfirmed){
            if(request.retireAbsolute===true&&absoluteHealingRule(session,node.info.skillName))node.nativeAbsoluteRetired=true;
            return {cancelled:false,confirmed:true,state:state(session)};
        }
        delete node.nativeColorEffect;
        node.nativeCancelled=true;
        for(const key of ["MOVEMENT","NOT_CASTER_TAXED"]){const r=session.game.resources.get(key);r.removeTimer();r.overrideCurrentValue(r.maxValue);}
        return {cancelled:true,confirmed:false,state:state(session)};
    }
    if(request.op === "releaseTarget"){
        const target=request.target;
        if(!Number.isInteger(target)||target<1||target>16)throw new Error("Invalid retired target");
        retireBunshinTarget(session,target);
        for(const p of session.potencies)p.tryRemoveTarget(target);
        // ActionNode returns a copy. Retire Dismantle's pending target through
        // the setter, leaving other skills' original cast rosters intact.
        if(session.game.nativePartyOwned && session.game.job === "MCH"){
            for(const node of session.nodes.values())
                if(node.info.skillName === "DISMANTLE" && node.targetList[0] === target) node.targetList = [];
        }
        getAllResources(session.game.job).forEach((info:any,key:any)=>{if(session.game.debuffs.hasAny(key)){
            const r=session.game.debuffs.get(key,target);r.removeTimer();r.consume(r.availableAmountIncludingDisabled());
        }});
        return state(session);
    }
    if(request.op === "confirmedDamage"){
        return {...confirmedDamage(session,request),state:state(session)};
    }
    if(request.op === "mnkEarthDamage")return {...earthIncoming(session,request),state:state(session)};
    if(request.op === "retireMnkBrotherhood")return {...retireBrotherhood(session,request),state:state(session)};
    if(request.op === "partySize"){
        if(!Number.isInteger(request.count)||request.count<1||request.count>8)throw new Error("Invalid owned party count");
        session.game.resources.get("PARTY_SIZE").overrideCurrentValue(request.count);return state(session);
    }
    if (request.op === "conditionalPotencies") {
        if(!session.cnConditionalProfile)throw Error("Conditional potency inspection requires its selected contract");
        return {profile:session.cnConditionalProfile,actions:sessionSkills(session.game.job, session).map(([key,skill]:any)=>
            ({key,...skill.nativeNumericalBranches(session.game)}))};
    }
    if (request.op === "seatCandidates") {
        // Owner-side readiness needs no damage, healing, targeting or tooltip payloads.
        const index: ReturnType<typeof indexEdenSkills> = session.edenSkills ??= indexEdenSkills(session);
        const keys: string[] = [];
        for (const [key, skill] of index.native) {
            if (skill.startOnHotbar && getConditionalReplacement(key, session.game) !== key ||
                session.game.getSkillAvailabilityStatus(key).status.unavailableReasons.length === 0) keys.push(key);
        }
        return { keys };
    }
    if (request.op === "actions") {
        if(request.actionId!==undefined&&(!Number.isInteger(request.actionId)||request.actionId<=0||request.actionId>0xffffffff))
            throw new Error("Invalid action query id");
        if(request.actionKey!==undefined&&typeof request.actionKey!=="string")
            throw new Error("Invalid action query key");
        const priorityQuery=request.queryProfile!==undefined||request.priorityKeys!==undefined;
        const supportedPriority = request.queryProfile === "cn-2026.10.06-dsr-policy-action-rows90-v1" && session.game.config.level === 90 ||
            request.queryProfile === "cn-2026.10.06-brd-action-rows100-v1" && session.bardProfile === bardRotation100 ||
            request.queryProfile === "fru-ranged-policy-action-rows100-v1" && session.edenAutoTiming === edenAutoTiming &&
            (session.game.job === "BRD" || session.game.job === "MCH") ||
            request.queryProfile === "fru-enrage-priority-action-rows100-v1" && session.edenAutoTiming === edenAutoTiming;
        if(priorityQuery&&(!supportedPriority||
            request.actionId!==undefined||request.actionKey!==undefined||!Array.isArray(request.priorityKeys)||
            request.priorityKeys.length<1||request.priorityKeys.length>64||request.priorityKeys.some((key:any)=>
                typeof key!=="string"||key.length<1||key.length>128||key.trim().length===0||/[\u0000-\u001f\u007f-\u009f]/.test(key))||
            new Set(request.priorityKeys).size!==request.priorityKeys.length))
            throw new Error("Invalid selected priority action query");
        const index: ReturnType<typeof indexEdenSkills> | undefined = session.edenAutoTiming === edenAutoTiming || session.game.config.level === 90 ||
            session.numericProfile === "cn-2026.10.06-numeric80-v1"
            ? (session.edenSkills ??= indexEdenSkills(session)) : undefined;
        const skills = index?.all ?? sessionSkills(session.game.job, session);
        const owned = ownedNumericSession(session);
        const button = owned && request.actionId !== undefined ? manualButton(session.game.job,request.actionId) : undefined;
        let selected=skills;
        let priorRows: Map<string, PriorityRow> | undefined;
        let replacements: Map<string, string> | undefined;
        if(priorityQuery){
            // A rejected shortlist can immediately expand to a full host query. Rebuild
            // membership from scratch, reusing only exact source rows evaluated here.
            if (previous && previous.session === session && previous.profile === request.queryProfile &&
                previous.captureRecast === !!request.captureRecast)
                priorRows = new Map(previous.rows.map(row => [row.key, row]));
            if (reusablePrioritySession(session)) replacements = new Map();
            const candidates=new Set<string>(request.priorityKeys);
            const nativeSkills=index?.native ?? skills.filter(([key])=>{
                const nativeId=actionData(session.game.job,key)?.id;
                return (typeof nativeId==="number"?nativeId:groundInputAlias(session.game.job,key))>0;
            });
            // Match the policy's single original-order alias pass, including unavailable aliases.
            for(const [key,skill] of nativeSkills) {
                if (!skill.startOnHotbar || !candidates.has(key)) continue;
                const resolved = priorRows?.get(key)?.resolvedAction ?? getConditionalReplacement(key,session.game);
                replacements?.set(key, resolved);
                candidates.add(resolved);
            }
            selected=nativeSkills.filter(([key])=>candidates.has(key));
        }else if(button){
            selected = request.actionKey!==undefined && request.actionKey!==button.key ? [] :
                index?.byKey.get(button.key) ?? skills.filter(([key])=>key===button.key);
        }else if(index && request.actionId!==undefined){
            selected = index.byId.get(request.actionId) ?? [];
            if (request.actionKey!==undefined) selected = selected.filter(([key]) => key===request.actionKey);
        }else if(index && request.actionKey!==undefined){
            selected=index.byKey.get(request.actionKey) ?? [];
        }else if(request.actionId!==undefined||request.actionKey!==undefined){
            selected=skills.filter(([key])=>(request.actionKey===undefined||key===request.actionKey)&&
                (request.actionId===undefined||(actionData(session.game.job,key)?.id??groundInputAlias(session.game.job,key))===request.actionId));
        }
        // The class, synced level and selected rules remain fixed for one session.
        // Only static labels and classifications survive a model operation.
        const catalog = index ? (session.actionMetadata ??= new Map()) : undefined;
        return { actions: selected.map(([key,skill]) => {
            const prior = priorRows?.get(key);
            if (prior) return prior;
            let meta = catalog?.get(key);
            if (!meta) {
                const data = actionData(session.game.job,key);
                const pet = owned ? undefined : petCommandRule(session,key), aura = auraRule(session,key);
                const multi = multiCenterRule(session,key), layered = layeredRule(session,key);
                const payload = session.ownedHealingPayloads ? healingPayloadRule(session.game,key,session) : undefined;
                const recovery = !!weaponRecoveryRule(session,key);
                meta = {
                    id: data?.id ?? null, name: data?.name ?? key,
                    input: groundInputAlias(session.game.job,key), effect: groundEffectAlias(session.game.job,key),
                    levelAction: index?.tiers.get(key) ?? getAutoReplacedSkillName(session.game.job,key,session.game.config.level),
                    pet, aura: !!aura, layered: !!layered,
                    aoe: session.game.nativePartyOwned && [80,90,100].includes(session.game.config.level) &&
                        (session.game.job === "WHM" && key === "ASSIZE" || session.game.job === "AST" && key === "COLLECTIVE_UNCONSCIOUS") ||
                        session.game.nativeMnkEarth && key === "EARTHS_REPLY" || !!aura || !!multi ||
                        skill.aoeHeal === true || layered?.PartyArea === true || session.ownedHealingPayloads && payload?.Target === "party-area",
                    fixedHeal: multi?.Potency ?? payload?.DirectPotency,
                    death: !!deathRule(session,key), vital: !!vitalRule(session,key), absolute: !!absoluteHealingRule(session,key),
                    dispel: !!dispelRule(session,key), resurrect: !!resurrectionRule(session,key),
                    overTime: session.game.overTimeEffectGroups.flatMap((group:any)=>group.groupedEffects
                        .filter((effect:any)=>effect.appliedBy.includes(key)).map((effect:any)=>({effect:effect.effectName,healing:group.isHealing??false}))),
                    recovery: hitRecoveryAction(session,data?.id??0) || recovery, explicitRecovery: recovery,
                };
                catalog?.set(key,meta);
            }
            // Eos and Seraph share buttons. A previous query cannot bind a future command.
            const pet = owned ? petCommandRule(session,key) : meta.pet;
            return { key, id: button?.id ?? meta.id, nativeInputActionId:meta.input, nativeEffectActionId:meta.effect,
                ...(button && button.id!==request.actionId ? {manualInputActionId:request.actionId} : {}),
                levelResolvedAction:meta.levelAction, resolvedAction:replacements?.get(key) ?? getConditionalReplacement(index?.tiers.get(key) ?? key,session.game),
                hasCombo:!!(skill as any).nativeCombo,hotbarEntry:skill.startOnHotbar || index?.syncedButtons.has(key) === true,
                grantedResource:(skill as any).nativeResource??((RESOURCES as any)[key]?key:null),
                cdName:skill.cdName,secondaryCdName:skill.secondaryCd?.cdName??null,
                name:meta.name, unlockLevel:skill.unlockLevel, kind:skill.kind, petCommandEffectActionId:pet?.EffectActionId??0,
                dynamicAuraHealing:meta.aura,aoeHeal:meta.aoe||!!pet?.PartyArea,layeredBarrier:meta.layered,
                damagePotency:skill.potencyFn(session.game),healingPotency:meta.fixedHeal??skill.healingPotencyFn(session.game),
                deathProtection:meta.death,vitalState:meta.vital,absoluteHealing:meta.absolute,dispel:meta.dispel,resurrection:meta.resurrect,
                comboReady:!(skill as any).nativeCombo||session.game.resources.get((skill as any).nativeCombo.resource).availableAmount()===(skill as any).nativeCombo.resourceValue,
                overTime:meta.overTime,hitRecovery:meta.recovery,explicitHitRecovery:meta.explicitRecovery,
                availability: {...session.game.getSkillAvailabilityStatus(key),
                    ...(key === "WILDFIRE" && session.hyperchargeLock &&
                        session.hyperchargeLock === session.game.resources.get("NOT_ANIMATION_LOCKED").pendingChange
                        ? {wildfireAfterHypercharge:true} : {}),
                    ...(request.captureRecast&&(session.dsrLeyLinesProfile||session.ordinaryRecastProfile||session.actionTimingProfile)&&(skill.kind==="spell"||skill.kind==="weaponskill")?{capturedRecastTime:(skill as any).recastTimeFn(session.game)}:{})}
            };
        }) };
    }
    if(request.op === "resolveAction"){
        if(!admitsSkill(session,request.action) || !jobHasSkill(session.game.job,request.action))throw new Error("Unknown action for this job");
        const levelAction = session.game.config.level === 80 && ownedNumericSession(session)
            ? (session.edenSkills ??= indexEdenSkills(session)).tiers.get(request.action) ?? request.action
            : getAutoReplacedSkillName(session.game.job,request.action,session.game.config.level);
        return {action:getConditionalReplacement(levelAction,session.game)};
    }
    if (request.op === "press") {
        if (typeof request.sequence !== "string" || !request.sequence || request.sequence.length > 128) throw new Error("Invalid sequence");
        const healTargetCount=request.healTargetCount??1;
        if(!Number.isInteger(healTargetCount)||healTargetCount<1||healTargetCount>8)throw new Error("Invalid healing target count");
        const fingerprint=JSON.stringify([request.action,request.targets??[1],request.noHostileContact===true,healTargetCount,request.groundInstance??null,request.layeredRecipients??null,request.friendlyLink??null,request.healingPayload??null,request.petCommand??null,request.multiCenter??null,request.aura??null,request.sourceHealingMagic??[],request.sourceHealingMagicWindowed===true,request.fieldTargets??null,request.receivedTargets??null,request.pepsis??null,request.vitalTarget??null,request.ownedActorToken??null,request.dsrColor===true,...(session.painterProfile?[request.painterCast===true]:[]),...(session.dsrLeyLinesProfile?[request.dsrLeyLines??null]:[])]);
        if (session.sequence.has(request.sequence)) {
            const retained=session.sequence.get(request.sequence);
            if(retained.fingerprint!==fingerprint)throw new Error("Sequence has another frozen action or target list");
            return {...retained.receipt,duplicate:true,state:state(session)};
        }
        if (session.sourceLife?.dead) throw Error("A dead source cannot accept an input");
        if(session.sequence.size>=4096)throw new Error("Retained sequence capacity reached");
        if (!actionData(session.game.job,request.action) || !admitsSkill(session,request.action) || !jobHasSkill(session.game.job, request.action)) throw new Error("Unknown action for this job");
        const action = request.action;
        if(request.targets && (!Array.isArray(request.targets)||request.targets.length<1||request.targets.length>16||new Set(request.targets).size!==request.targets.length||request.targets.some((n:any)=>!Number.isInteger(n)||n<1||n>16)))throw new Error("Invalid target list");
        const availability = session.game.getSkillAvailabilityStatus(action);
        const replacement=getConditionalReplacement(action,session.game);
        if(replacement!==action){
            const receipt={accepted:false,action,replacedBy:replacement,availability};
            session.sequence.set(request.sequence,{fingerprint,receipt});return {...receipt,state:state(session)};
        }
        if (!availability.status.ready()) {
            const receipt={accepted:false,action,availability};
            session.sequence.set(request.sequence,{fingerprint,receipt});
            return {...receipt,state:state(session)};
        }
        const node = skillNode(action, request.targets ?? [1]);
        (node as any).nativeSequence=request.sequence;
        (node as any).nativeNoHostileContact=request.noHostileContact===true;
        prepareUtility(session,node);
        if (request.dsrColor === true) {
            const actionId = actionData(session.game.job, action)?.id;
            if (session.game.job !== "PCT" || session.game.config.level !== 90 || !actionId || actionId < 34650 || actionId > 34661)
                throw Error("Invalid selected Dragonsong color spell");
            (node as any).nativeDsrColor = true;
        }
        if (request.painterCast === true) {
            const actionId = actionData(session.game.job, action)?.id;
            if (!session.painterProfile || session.game.job !== "PCT" || !actionId ||
                !(actionId >= 34650 && actionId <= 34661 || actionId >= 34664 && actionId <= 34669 || actionId === 34688))
                throw Error("Invalid selected Pictomancer cast spell");
            (node as any).nativePainterCast = true;
        }
        prepareDsrLeyLines(session,node,request);
        prepareGroundInput(session,node,action,request.groundInstance);
        prepareLayeredInput(session,node,request);
        prepareFriendlyLinkInput(session,node,request);
        prepareAura(session,node,request);
        prepareHealingPayload(session,node,request);prepareDsrWhm(session,node,request);prepareMultiCenter(session,node,request);
        preparePetCommand(session,node,request);
        prepareSourceHealingMagic(node,request);
        prepareDeathProtection(session,node);prepareReceivedHealing(node,request);prepareVital(session,node,request);
        preparePepsis(session,node,request);
        session.nodes.set(request.sequence,node);
        node.setHealTargetCount(healTargetCount);
        prepareFieldInput(session,node,request);
        if(request.healTargetCount!==undefined)(node as any).nativeHealTargetCount=healTargetCount;
        const receipt = { accepted: true, action, sequence: request.sequence };
        session.sequence.set(request.sequence, {fingerprint,receipt:{accepted:false,uncertain:true,action,sequence:request.sequence}});
        try {
            if (action === "RETRACE" && session.dsrLeyLinesProfile && session.game.config.level === 100)
                useSelectedRetrace(session, request.dsrLeyLines, () => session.game.useSkill(action, node, session.actions++));
            else session.game.useSkill(action, node, session.actions++);
        }
        catch(error) { session.faulted=true;throw error; }
        if (session.game.nativePartyOwned && action === "HYPERCHARGE")
            session.hyperchargeLock = session.game.resources.get("NOT_ANIMATION_LOCKED").pendingChange;
        if(availability.instantCast)(node as any).nativeConfirmed=true;
        if(session.game.nativePartyOwned && [80,90,100].includes(session.game.config.level) &&
            session.game.skillsList.get(action).cdName === "cd_GCD")
            session.castingGcd = availability.instantCast ? undefined : node;
        session.sequence.set(request.sequence, {fingerprint,receipt});
        // CN actions 16472 and 16501 have independent gauge windows. The shell's attack
        // counters and post-finisher lockout are not elapsed time. Record accepted inputs only.
        if (session.numericProfile === "cn-2026.10.06-numeric80-v1" || session.game.config.level === 90 || session.game.config.level === 100) {
            if (action === "LIVING_SHADOW") session.summonExpiresAt = session.game.time + 22;
            else if (action === "AUTOMATON_QUEEN") session.summonExpiresAt = session.game.time + 12;
            else if (action === "QUEEN_OVERDRIVE") session.summonExpiresAt = 0;
        }
        if(action==="LITURGY_OF_THE_BELL")session.bellTargets=healTargetCount;
        return {...receipt,state:state(session)};
    }
    if (request.op === "snapshot") return state(session);
    throw new Error("Unknown job engine operation");
}
let lastPriority: PriorityRead | undefined;
(globalThis as any).MoniqiJobEngine = (json: string) => {
    // Consume before parsing. Even failed operations and zero-time updates break reuse.
    const previous = lastPriority;
    lastPriority = undefined;
    const request = JSON.parse(json);
    const result = execute(request, previous);
    if (request.op === "advance" && typeof result === "string") return result;
    const output = JSON.stringify(result);
    if (request.op === "actions" && request.queryProfile !== undefined && reusablePrioritySession(active) &&
        result && typeof result === "object" && "actions" in result)
        lastPriority = { session: active, profile: request.queryProfile, captureRecast: !!request.captureRecast, rows: result.actions };
    return output;
};
