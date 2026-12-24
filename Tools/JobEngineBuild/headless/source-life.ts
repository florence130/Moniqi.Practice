import { confirmedResurrection } from "./resurrection";

// These are session settings, externally owned bindings or ongoing recovery
// clocks. In particular, cancelling ADDERSGALL's pending event stops all ticks.
const persistent = new Set([
    "MANA", "PARTY_SIZE", "IN_COMBAT", "REAR_POSITIONAL", "FLANK_POSITIONAL", "STORED_AUTO",
    "NEXT_DRAW", "IRON_WILL", "DEFIANCE", "GRIT", "ROYAL_GUARD",
    "CLOSED_POSITION", "DANCE_PARTNER", "KARDIA", "KARDION", "ADDERSGALL", "LILY_TIMER", "LILLIES",
]);

// Read the actual constructor result after owned link configuration. Metadata
// alone misses e.g. PLD's constructor grant and configured links.
export function initializeSourceLife(session: any, resources: any[]) {
    const level = session.game.config.level;
    if (!session.game.nativePartyOwned || !session.ownedResurrection ||
        !((level === 80 && session.numericProfile === "cn-2026.10.06-numeric80-v1") ||
          (level === 90 && session.numericProfile === "cn-2026.10.06-numeric90-v1") ||
          (level === 100 && session.numericProfile === "cn-2026.10.06-numeric100-v1"))) return;
    session.lifeDefaults = resources.map(({key, value, enabled, remaining}) =>
        ({key, value, enabled, recurring: remaining != null}));
}

function clearPersonalState(session: any) {
    const game = session.game;
    // Snapshot slots exclude cooldowns and hostile effects. Never rebuild the
    // session or detach an already published periodic node from its timer.
    for (const {key, value, enabled, recurring} of session.lifeDefaults) {
        if (persistent.has(key)) continue;
        const resource = game.resources.get(key);
        if (resource.node && (game.hotResources.includes(key) || game.dotResources.includes(key))) continue;
        // Do not cancel constructor clocks (notably POLYGLOT) or refill spent
        // cards, canvases and gauges. Timed personal grants expire on death.
        const timed = !recurring && resource.pendingChange != null;
        if (!recurring) resource.removeTimer();
        const retained = timed ? 0 : Math.min(value, resource.availableAmountIncludingDisabled());
        resource.overrideCurrentValue(retained);
        resource.enabled = enabled;
        session.nativeGrants?.delete(key + ":self");
    }
    for (const key of ["MOVEMENT", "NOT_CASTER_TAXED", "NOT_ANIMATION_LOCKED"]) {
        const lock = game.resources.get(key);
        lock.removeTimer();
        lock.overrideCurrentValue(lock.maxValue);
    }
    session.partyResourceGrants?.clear();
    delete session.persistentPet;
    delete session.summonExpiresAt;
}

export function transitionSourceLife(session: any, request: any) {
    const {target, revision} = request;
    const previous = session.sourceLife;
    if (!session.lifeDefaults ||
        typeof target !== "string" || !target || !Number.isSafeInteger(revision) || revision < 1 ||
        (previous && (previous.target !== target || revision <= previous.revision)))
        throw Error("Invalid owned source life transition");
    const dead = request.op === "sourceDeath";
    if (!dead) {
        const mana = session.game.resources.get("MANA");
        if (!previous?.dead || revision !== previous.revision + 1 || !Number.isInteger(request.mana) ||
            request.mana < 0 || request.mana > mana.maxValue) throw Error("Unmatched revived source life");
        if (request.receipt != null) confirmedResurrection(session, request);
        else mana.overrideCurrentValue(request.mana);
    }
    // A delayed callback may have granted a personal effect during the dead
    // interval. Sweep again before allowing the first input of the new life.
    clearPersonalState(session);
    session.sourceLife = {target, revision, dead};
}
