import { Event, Resource } from "../../../Sources/Combat/External/xivintheshell/src/Game/Resources";
import { Aspect } from "../../../Sources/Combat/External/xivintheshell/src/Game/Common";
import { Potency } from "../../../Sources/Combat/External/xivintheshell/src/Game/Potency";

// Roller Dash occupies the first two punch intervals. The original summon node
// retains the battery snapshot and target. Each strike snapshots buffs at impact.
const attacks = [
    ["ROLLER_DASH", 240], ["ARM_PUNCH", 120], ["ARM_PUNCH", 120],
    ["ARM_PUNCH", 120], ["PILE_BUNKER", 340], ["CROWNED_COLLIDER", 390],
] as const;

export function initializeQueen(game: any) {
    if (!game.nativePartyOwned || game.job !== "MCH" || ![80, 90, 100].includes(game.config.level)) return;
    // The practice route includes both finishers even at the synced level 80 opening.
    if (game.config.level === 80) game.resources.set(new Resource("QUEEN_FINISHERS", 2, 0));
    const queen = game.resources.get("QUEEN");
    const punches = game.resources.get("QUEEN_PUNCHES");
    const finishers = game.resources.get("QUEEN_FINISHERS");
    let next: Event | undefined;
    let ordered = false;
    function schedule(delay: number, step: () => void) {
        const node = queen.node;
        const event = new Event("owned queen", delay, () => {
            if (next !== event || queen.node !== node || !queen.availableAmount()) return;
            next = undefined;
            step();
        });
        next = event;
        game.addEvent(event);
    }
    function strike() {
        const remaining = punches.availableAmount();
        game.resolveQueenPotency(queen.node);
        if (remaining > 0) {
            punches.consume(1);
            schedule(remaining === 4 ? 3.12 : 1.56, strike);
        } else {
            finishers.consume(1);
            if (finishers.availableAmount()) schedule(2, strike);
            else {
                game.tryConsumeResource("BATTERY_BONUS", true);
                // m7104 mon_sp004 is 141 frames, mon_sp006 is 30 frames.
                schedule(141 / 30, () => {
                    game.nativeQueen.departing = true;
                    schedule(1, () => {
                        game.nativeQueen.departing = false;
                        game.tryConsumeResource("QUEEN", true);
                    });
                });
            }
        }
    }
    game.nativeQueen = {
        departing: false,
        deploy(node: any) {
            if (next) next.canceled = true;
            this.departing = false;
            ordered = false;
            queen.node = node;
            punches.gain(4);
            finishers.gain(2);
            queen.gain(attacks.length);
            for (const [sourceSkill, minimum] of attacks) {
                node.addDoTPotency(new Potency({
                    config: game.config, sourceTime: game.getDisplayTime(), sourceSkill,
                    aspect: Aspect.Physical, description: "", targetList: node.targetList,
                    basePotency: game.calculateQueenPotency(minimum, minimum * 2), snapshotTime: undefined,
                }), "QUEEN");
            }
            schedule(5.5, strike);
        },
        canOverdrive: () => !ordered && queen.availableAmount() > 0 && finishers.availableAmount() === 2 && !!next,
        overdrive() {
            if (!next || !this.canOverdrive()) return;
            // The command closes at acceptance, before the next tick delivers Pile Bunker.
            ordered = true;
            next.canceled = true;
            game.tryConsumeResource("QUEEN_PUNCHES", true);
            // Keep the original summon as emitter even when the command precedes the dash.
            schedule(0, strike);
        },
    };
}
