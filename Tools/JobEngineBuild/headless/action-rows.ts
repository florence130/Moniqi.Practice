import { resurrectionRule } from "./resurrection";
import { deathRule } from "./death-protection";
import { petCommandRule } from "./pet-commands";
import { RESOURCES } from "../../../Sources/Combat/External/xivintheshell/src/Game/Data";
import { actionData } from "./action-data";
import { getAutoReplacedSkillName, getConditionalReplacement } from "../../../Sources/Combat/External/xivintheshell/src/Game/Skills";
import { groundInputAlias, groundEffectAlias } from "./ground-effects";
import { vitalRule } from "./vital-states";
import { dispelRule } from "./dispel";
import { absoluteHealingRule } from "./absolute-healing";
import { layeredRule } from "./layered-barriers";
import { healingPayloadRule } from "./healing-payloads";
import { hitRecoveryAction } from "./hit-recovery";
import { multiCenterRule } from "./multicenter-healing";
import { weaponRecoveryRule } from "./weapon-hit-recovery";
import { auraRule } from "./dynamic-auras";

// Only level- and job-specific metadata lives in the session catalog. Recompute
// all replacements, pet commands, potencies and availability after each change.
export type PriorityRow = { key: string, resolvedAction: string };
type ActionIndex = { tiers: ReadonlyMap<string, string>, syncedButtons: ReadonlySet<string> };

function describe(session: any, key: string, skill: any, index: ActionIndex | undefined, owned: boolean) {
    const data = actionData(session.game.job,key);
    const pet = owned ? undefined : petCommandRule(session,key), aura = auraRule(session,key);
    const multi = multiCenterRule(session,key), layered = layeredRule(session,key);
    const payload = session.ownedHealingPayloads ? healingPayloadRule(session.game,key,session) : undefined;
    const recovery = !!weaponRecoveryRule(session,key);
    return {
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
}

function readAvailability(session: any, key: string, skill: any, captureRecast: boolean) {
    const availability = session.game.getSkillAvailabilityStatus(key);
    if (key === "WILDFIRE" && session.hyperchargeLock &&
        session.hyperchargeLock === session.game.resources.get("NOT_ANIMATION_LOCKED").pendingChange)
        availability.wildfireAfterHypercharge = true;
    if (captureRecast && (session.dsrLeyLinesProfile || session.ordinaryRecastProfile || session.actionTimingProfile) &&
        (skill.kind === "spell" || skill.kind === "weaponskill"))
        availability.capturedRecastTime = skill.recastTimeFn(session.game);
    return availability;
}

export function actionRow(session: any, request: any, key: string, skill: any, index: ActionIndex | undefined,
    owned: boolean, button: {id: number} | undefined, replacement: string | undefined) {
    const catalog = index ? (session.actionMetadata ??= new Map()) : undefined;
    let meta = catalog?.get(key);
    if (!meta) {
        meta = describe(session, key, skill, index, owned);
        catalog?.set(key, meta);
    }
    const pet = owned ? petCommandRule(session, key) : meta.pet;
    const resolvedAction = replacement ?? getConditionalReplacement(index?.tiers.get(key) ?? key, session.game);
    const petEffect = pet?.EffectActionId ?? 0;
    const area = meta.aoe || !!pet?.PartyArea;
    const damage = skill.potencyFn(session.game);
    const healing = meta.fixedHeal ?? skill.healingPotencyFn(session.game);
    const combo = !skill.nativeCombo || session.game.resources.get(skill.nativeCombo.resource).availableAmount() === skill.nativeCombo.resourceValue;
    const availability = readAvailability(session, key, skill, request.captureRecast);
    return {
        key, id: button?.id ?? meta.id, nativeInputActionId: meta.input, nativeEffectActionId: meta.effect,
        ...(button && button.id !== request.actionId ? { manualInputActionId: request.actionId } : {}),
        levelResolvedAction: meta.levelAction, resolvedAction, hasCombo: !!skill.nativeCombo,
        hotbarEntry: skill.startOnHotbar || index?.syncedButtons.has(key) === true,
        grantedResource: skill.nativeResource ?? ((RESOURCES as any)[key] ? key : null),
        cdName: skill.cdName, secondaryCdName: skill.secondaryCd?.cdName ?? null,
        name: meta.name, unlockLevel: skill.unlockLevel, kind: skill.kind, petCommandEffectActionId: petEffect,
        dynamicAuraHealing: meta.aura, aoeHeal: area, layeredBarrier: meta.layered,
        damagePotency: damage, healingPotency: healing, deathProtection: meta.death, vitalState: meta.vital,
        absoluteHealing: meta.absolute, dispel: meta.dispel, resurrection: meta.resurrect, comboReady: combo,
        overTime: meta.overTime, hitRecovery: meta.recovery, explicitHitRecovery: meta.explicitRecovery,
        availability
    };
}
