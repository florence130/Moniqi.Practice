#nullable enable
using System.Numerics;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;

namespace AnoMech.Control;

internal static class RecoveryTarget
{
    internal static bool InRange(SimCharacter source, SimCharacter target, CombatJobActionMetadata row) =>
        Vector3.Distance(source.Position, target.Position) <= row.EffectiveRange + source.HitboxRadius + target.HitboxRadius;

    // Keep the original patient order on equal coverage. The center can be the
    // caster even when no injured party member is a legal targeted center.
    internal static SimCharacter? GroupCenter(SimCharacter source, SimCharacter[] patients, CombatJobActionMetadata row,
        bool targeted, bool split, bool coverFirst)
    {
        if (patients.Length < 2) return null;
        bool Covers(SimCharacter center, SimCharacter member) => Vector3.Distance(center.Position, member.Position) <= row.EffectRange;
        int Count(SimCharacter center)
        {
            var count = 0;
            foreach (var member in patients)
                if (Covers(center, member)) count++;
            return count;
        }

        var center = targeted && !split ? patients[0] : source;
        var best = -1;
        if (targeted && split)
        {
            foreach (var candidate in patients)
            {
                if (coverFirst && !Covers(candidate, patients[0]) || !InRange(source, candidate, row)) continue;
                var count = Count(candidate);
                if (count <= best) continue;
                best = count;
                center = candidate;
            }
        }
        if (targeted && !InRange(source, center, row) || coverFirst && !Covers(center, patients[0])) return null;
        return (best < 0 ? Count(center) : best) >= 2 ? center : null;
    }
}
