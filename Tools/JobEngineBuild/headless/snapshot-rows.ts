import { getAllResources } from "../../../Sources/Combat/External/xivintheshell/src/Game/Resources";
import { RESOURCES } from "../../../Sources/Combat/External/xivintheshell/src/Game/Data";
import { edenAutoTiming } from "./numeric-timing";

// The pinned maps replace entries only through set() and initialize(). The build
// adapter bumps nativeSlotRevision on those writes, including a zero-time press.
function snapshotCatalog(game: any) {
    const resourceSlots: any[] = [], hostileSlots: any[] = [], cooldownSlots: any[] = [];
    getAllResources(game.job).forEach((info, key) => {
        if (info.isCoolDown) {
            cooldownSlots.push({ key, live: game.cooldowns.get(key) });
            return;
        }
        const data = (RESOURCES as any)[key];
        const statusId = data?.id ?? null;
        if (data?.specialDebuff || game.debuffs.hasAny(key)) {
            const targets = [];
            for (let number = 1; number <= 16; number++) targets.push(game.debuffs.get(key, number));
            hostileSlots.push({ key, statusId, targets });
        } else {
            resourceSlots.push({ key, live: game.resources.get(key), grantKey: key + ":self", statusId,
                name: data?.label?.zh ?? data?.name ?? key, timeout: info.maxTimeout });
        }
    });
    return { resourceSlots, hostileSlots, cooldownSlots, revision: game.nativeSlotRevision,
        resources: game.resources, cooldowns: game.cooldowns, debuffs: game.debuffs };
}

function snapshotSlots(session: any): ReturnType<typeof snapshotCatalog> {
    const game = session.game;
    const owned = session.edenAutoTiming === edenAutoTiming ||
        session.numericProfile === "cn-2026.10.06-numeric80-v1" || session.numericProfile === "cn-2026.10.06-numeric90-v1";
    if (!owned || game.nativeSlotRevision === undefined) return snapshotCatalog(game);
    const slots = session.snapshotCatalog;
    if (slots && slots.revision === game.nativeSlotRevision && slots.resources === game.resources &&
        slots.cooldowns === game.cooldowns && slots.debuffs === game.debuffs) return slots;
    return session.snapshotCatalog = snapshotCatalog(game);
}

// Catalog identity and row reuse are private to one session. The projection is
// consumed immediately, so dynamic rows and events never cross a model tick.
export function snapshotRows(session: any, encodeAdvance: boolean) {
    const resources: any[] = [];
    const debuffs: any[] = [];
    const cooldowns: any[] = [];
    // Never reuse amounts, pending events, grants or availability between snapshots.
    const slots = snapshotSlots(session);
    const encode = encodeAdvance && session.game.nativePartyOwned === true && slots === session.snapshotCatalog;
    writeCooldowns(slots, cooldowns, encode);
    writeDebuffs(session, slots, debuffs, encode);
    writeResources(session, slots, resources, debuffs, encode);
    return { resources, debuffs, cooldowns, encode };
}

type Slots = ReturnType<typeof snapshotCatalog>;

function writeCooldowns(slots: Slots, cooldowns: any[], encode: boolean) {
    for (const slot of slots.cooldownSlots) {
        const key = slot.key;
        const cd = slot.live;
        if (encode && slot.idle && cd.nativeMatchesIdle(slot.idle)) {
            cooldowns.push(slot.idle.json);
            continue;
        }
        // In the pinned CoolDown implementation stacksAvailable() delegates to
        // the same base availableAmount(). Keep both reads on the reference path.
        const value = encode ? cd.currentValue : cd.availableAmount();
        const stacks = encode ? value : cd.stacksAvailable();
        const nextStack = cd.timeTillNextStackAvailable();
        const currentStackCd = cd.currentStackCd(), maxStacks = encode ? cd.maxValue : cd.maxStacks();
        const idle = encode && nextStack === 0;
        const row = { key, value, stacks, nextStack, currentStackCd, maxStacks };
        const output = encode ? JSON.stringify(row) : row;
        if (idle) slot.idle = { value, currentStackCd, maxStacks, json:output };
        cooldowns.push(output);
    }
}

function writeDebuffs(session: any, slots: Slots, debuffs: any[], encode: boolean) {
    for (const slot of slots.hostileSlots) {
        const key = slot.key;
        for (let target = 1; target <= slot.targets.length; target++) {
            const r = slot.targets[target - 1];
            const value = encode ? r.currentValue : r.availableAmountIncludingDisabled();
            const remaining = r.pendingChange?.timeTillEvent ?? 0;
            if (value > 0 || remaining > 0)
                debuffs.push({ key, target, value, remaining, ticks: r.tickCount, statusId: slot.statusId,
                    grant: session.nativeGrants?.get(key + ":" + target) ?? null });
        }
    }
}

function writeResources(session: any, slots: Slots, resources: any[], debuffs: any[], encode: boolean) {
    for (const slot of slots.resourceSlots) {
        const key = slot.key;
        const r = slot.live;
        // Including disabled resources reads the unmodified amount, even while suppressed.
        const value = encode ? r.currentValue : r.availableAmountIncludingDisabled();
        const max = r.maxValue, enabled = r.enabled;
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
}
