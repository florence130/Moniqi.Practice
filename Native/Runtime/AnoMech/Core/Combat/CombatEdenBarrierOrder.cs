using System.Collections.Generic;
using System.Linq;

namespace AnoMech.Core.Combat;

// Same-target absorbed events in the fixed party's 6MaK1w4hXbt3cZvQ/6 kill.
// Only subsets of an observed combination have a supported consumption order.
internal static class CombatEdenBarrierOrder
{
    private static readonly (float Time, uint[] Statuses)[] Observations =
    [
        (115.568f, [1218, 1917, 1362, 297]),
        (87.723f, [2597, 3903]), (90.438f, [1178, 3903]), (123.278f, [2597, 2697, 297]),
        (123.412f, [1178, 1917, 2697, 297]), (215.638f, [3903, 1362, 297]),
        (215.55f, [3903, 1362, 1918, 297]), (277.68f, [2597, 1917]), (277.68f, [488, 1917]),
        (460.172f, [1178, 1918, 297]), (481.773f, [3903, 1917]), (573.98f, [1178, 3830, 1218, 297]),
        (891.405f, [2597, 1362, 297]), (931.818f, [2597, 1917, 2697]),
        (967.376f, [2597, 3903, 297]), (967.42f, [3903, 488, 297])
    ];

    internal static (float Time, uint[] Statuses)? Find(IReadOnlyCollection<uint> statuses)
    {
        if (statuses.Count < 2 || statuses.Distinct().Count() != statuses.Count) return null;
        foreach (var row in Observations)
            if (statuses.All(row.Statuses.Contains)) return row;
        return null;
    }
}
