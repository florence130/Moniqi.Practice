#nullable enable
using System.Linq;

namespace AnoMech.Scenarios.Dragonsong;

internal static class NidhoggRecovery
{
    internal static bool OpeningCanWait(float? clock, decimal healthFraction, bool raidwideSoon)
        => !raidwideSoon && healthFraction >= .50m &&
            clock >= DragonsongAutoAttack.Times.P3Nidhogg[2] + 1f &&
            clock < P3DiveFromGrace.DragonsongP3DiveFromGraceState.JumpAt[0] - 5f;

    internal static bool ScholarCanWait(float? clock, decimal healthFraction, bool tank)
    {
        if (clock == null) return false;
        var chorus = P3DiveFromGrace.DragonsongP3DiveFromGraceState.FinalChorusAt +
            DragonsongActions.FinalChorusAoe.Timing.DamageDelay;
        var towers = P3DiveFromGrace.DragonsongP3DiveFromGraceState.FourTowersAt;
        // Non-tanks have no assigned follow-up after Chorus. The four counted towers occur between tank autos.
        return !tank && clock >= chorus && clock < 10f && healthFraction >= .5m ||
            clock >= towers - 6f && clock < towers && healthFraction >= .75m;
    }

    internal static bool AfterTethersCanWait(float? clock, decimal healthFraction, bool exposed, bool raidwideSoon)
        => !exposed && !raidwideSoon && healthFraction > .30m &&
            clock > P3DiveFromGrace.DragonsongP3DiveFromGraceState.SoulTetherAt + 1.5f &&
            clock < DragonsongAutoAttack.Times.P3Nidhogg[^1];

    internal static bool HasAnotherGcd(float clock, bool tank)
    {
        // After the last wheel, the next assigned party hit is the four counted towers.
        // Reserve a full GCD plus application time. Both tank autos still have to be covered.
        var dive = P3DiveFromGrace.DragonsongP3DiveFromGraceState.WheelAt[1][1];
        var towers = P3DiveFromGrace.DragonsongP3DiveFromGraceState.FourTowersAt;
        return clock > dive + 1 && clock + 3.5f < towers && (!tank ||
            !DragonsongAutoAttack.Times.P3Nidhogg.Any(at => at >= clock - .5f && at <= clock + 3.5f));
    }

    internal static bool CoveredDiveHeal(bool immediateHit, decimal healthFraction, bool otherDirectCast)
        => otherDirectCast && !immediateHit && healthFraction >= .80m;
}
