import { getConditionalReplacement } from "../../../Sources/Combat/External/xivintheshell/src/Game/Skills";
import { actionData, manualButton } from "./action-data";
import { groundInputAlias } from "./ground-effects";
import { ownedNumericSession } from "./numeric-inputs";
import { bardRotation100, edenAutoTiming } from "./numeric-timing";
import { actionRow, type PriorityRow } from "./action-rows";
import { sessionIndex, sessionSkills, type SkillIndex } from "./skill-index";

export function reusablePrioritySession(session: any) {
    return session.game.nativePartyOwned === true && (session.edenAutoTiming === edenAutoTiming ||
        session.numericProfile === "cn-2026.10.06-numeric80-v1" || session.numericProfile === "cn-2026.10.06-numeric90-v1");
}

export type PriorityRead = {
    session: any, profile: string, captureRecast: boolean,
    rows: PriorityRow[]
};

export function seatCandidates(session: any) {
    const keys: string[] = [];
    for (const [key, skill] of sessionIndex(session).native) {
        if (skill.startOnHotbar && getConditionalReplacement(key, session.game) !== key ||
            session.game.getSkillAvailabilityStatus(key).status.unavailableReasons.length === 0) keys.push(key);
    }
    return { keys };
}

function supportsPriority(session: any, profile: unknown) {
    switch (profile) {
        case "cn-2026.10.06-policy-action-rows80-v1":
            return session.game.config.level === 80 && ownedNumericSession(session);
        case "cn-2026.10.06-dsr-policy-action-rows90-v1":
            return session.game.config.level === 90;
        case "cn-2026.10.06-brd-action-rows100-v1":
            return session.bardProfile === bardRotation100;
        case "fru-ranged-policy-action-rows100-v1":
            return session.edenAutoTiming === edenAutoTiming && (session.game.job === "BRD" || session.game.job === "MCH");
        case "fru-enrage-priority-action-rows100-v1":
            return session.edenAutoTiming === edenAutoTiming;
        default: return false;
    }
}

function validateQuery(session: any, request: any) {
    const { actionId, actionKey, queryProfile, priorityKeys } = request;
    if (actionId !== undefined && (!Number.isInteger(actionId) || actionId <= 0 || actionId > 0xffffffff))
        throw new Error("Invalid action query id");
    if (actionKey !== undefined && typeof actionKey !== "string") throw new Error("Invalid action query key");
    if (queryProfile === undefined && priorityKeys === undefined) return;
    if (!supportsPriority(session, queryProfile) || actionId !== undefined || actionKey !== undefined ||
        !Array.isArray(priorityKeys) || priorityKeys.length < 1 || priorityKeys.length > 64 ||
        priorityKeys.some(key => typeof key !== "string" || key.length > 128 || !key.trim() || /[\u0000-\u001f\u007f-\u009f]/.test(key)) ||
        new Set(priorityKeys).size !== priorityKeys.length) throw new Error("Invalid selected priority action query");
}

function priorityRows(session: any, request: any, index: SkillIndex | undefined, previous?: PriorityRead) {
    // A declined seat recommendation may be followed immediately by the full host query.
    // Only source rows may be reused. Membership and tier expansion start from the new keys.
    let priorRows: Map<string, PriorityRow> | undefined;
    if (previous && previous.session === session && previous.profile === request.queryProfile &&
        previous.captureRecast === !!request.captureRecast)
        priorRows = new Map(previous.rows.map(row => [row.key, row]));
    const candidates = new Set<string>(request.priorityKeys);
    const replacements = reusablePrioritySession(session) ? new Map<string, string>() : undefined;
    const native = index?.native ?? sessionSkills(session.game.job, session).filter(([key]) => {
        const id = actionData(session.game.job, key)?.id;
        return (typeof id === "number" ? id : groundInputAlias(session.game.job, key)) > 0;
    });
    // Expand level tiers first, including upgrades with no button. Preserve the one forward
    // pass over synced hotbar entries so a later alias cannot rewrite an earlier choice.
    if (index) for (const [key] of index.tierSources)
        if (candidates.has(key)) candidates.add(index.tiers.get(key)!);
    for (const [key, skill] of index?.buttons ?? native) {
        if (!candidates.has(key) || !index && !skill.startOnHotbar) continue;
        const resolved = priorRows?.get(key)?.resolvedAction ?? getConditionalReplacement(index?.tiers.get(key) ?? key, session.game);
        replacements?.set(key, resolved);
        candidates.add(resolved);
    }
    const owned = ownedNumericSession(session);
    const actions: PriorityRow[] = [];
    for (const [key, skill] of native) {
        if (!candidates.has(key)) continue;
        actions.push(priorRows?.get(key) ?? actionRow(session, request, key, skill, index, owned, undefined, replacements?.get(key)));
    }
    return { actions };
}

function requestedSkills(session: any, request: any, index: SkillIndex | undefined, button?: { key: string }) {
    const { actionKey, actionId } = request;
    const skills = index?.all ?? sessionSkills(session.game.job, session);
    if (button) {
        if (actionKey !== undefined && actionKey !== button.key) return [];
        return index?.byKey.get(button.key) ?? skills.filter(([key]) => key === button.key);
    }
    if (index && actionId !== undefined) {
        const entries = index.byId.get(actionId) ?? [];
        return actionKey === undefined ? entries : entries.filter(([key]) => key === actionKey);
    }
    if (index && actionKey !== undefined) return index.byKey.get(actionKey) ?? [];
    if (actionId === undefined && actionKey === undefined) return skills;
    return skills.filter(([key]) => (actionKey === undefined || key === actionKey) && (actionId === undefined ||
        (actionData(session.game.job, key)?.id ?? groundInputAlias(session.game.job, key)) === actionId));
}

export function queryActions(session: any, request: any, previous?: PriorityRead) {
    validateQuery(session, request);
    const index = session.edenAutoTiming === edenAutoTiming || session.game.config.level === 90 ||
        session.numericProfile === "cn-2026.10.06-numeric80-v1" ? sessionIndex(session) : undefined;
    if (request.queryProfile !== undefined) return priorityRows(session, request, index, previous);
    const owned = ownedNumericSession(session);
    const button = owned && request.actionId !== undefined ? manualButton(session.game.job, request.actionId) : undefined;
    const skills = requestedSkills(session, request, index, button);
    return { actions: skills.map(([key, skill]) => actionRow(session, request, key, skill, index, owned, button, undefined)) };
}
