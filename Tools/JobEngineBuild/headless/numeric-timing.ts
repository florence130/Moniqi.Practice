import { Debug } from "../../../Sources/Combat/External/xivintheshell/src/Game/Common";

export const edenAutoTiming = "fru-recorded-auto-timing-100-v1";

export const bardRotation100 = "cn-2026.10.06-brd-rotation100-v1";

export function numericTiming(profile: unknown, skill: string, sourceTime: number, snapshotTime: number, applicationTime: number, encounterTiming?: string) {
    // The source event loop may resolve an auto within its epsilon before the nominal hit time.
    const normalizeAuto = profile === "cn-2026.10.06-numeric80-v1" || profile === "cn-2026.10.06-numeric90-v1" ||
        (profile === "cn-2026.10.06-numeric100-v1" && (encounterTiming === edenAutoTiming || encounterTiming === bardRotation100));
    const roundoff = encounterTiming === bardRotation100 && sourceTime > 0
        ? 2 * 2 ** (Math.floor(Math.log2(sourceTime)) - 52) : 0;
    if (normalizeAuto && skill === "ATTACK" &&
        Number.isFinite(sourceTime) && Number.isFinite(applicationTime) &&
        sourceTime > applicationTime && sourceTime - applicationTime <= Debug.epsilon + roundoff)
        sourceTime = applicationTime;
    return { sourceTime, snapshotTime, applicationTime };
}
