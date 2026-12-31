import { getAllSkills, getAutoReplacedSkillName } from "../../../Sources/Combat/External/xivintheshell/src/Game/Skills";
import { actionData } from "./action-data";
import { groundInputAlias } from "./ground-effects";
import { ownedNumericSession } from "./numeric-inputs";

// Skill identities and input aliases are fixed at initialization. Keep only these
// in the index; potency, replacements, availability and combo state stay live.
// Session-only additions must not leak through full rows, indexed lookups, or direct input.
export function admitsSkill(session: any, key: string) {
    return session.game.job !== "SMN" || key !== "PHYSICK" || ownedNumericSession(session);
}
export function sessionSkills(job: Parameters<typeof getAllSkills>[0], session?: any) {
    const skills = [...getAllSkills(job)];
    return job === "SMN" && !(session && ownedNumericSession(session))
        ? skills.filter(([key]) => key !== "PHYSICK") : skills;
}
function buildIndex(session: any) {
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
    const tierSources = native.filter(([key]) => tiers.has(key));
    const buttons = native.filter(([key, skill]) => skill.startOnHotbar || syncedButtons.has(key));
    return { all, byId, byKey, native, tiers, tierSources, syncedButtons, buttons };
}

export type SkillIndex = ReturnType<typeof buildIndex>;

export function sessionIndex(session: any): SkillIndex {
    return session.edenSkills ??= buildIndex(session);
}
