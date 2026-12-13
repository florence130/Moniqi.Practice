using System.Collections.Generic;
using System.Linq;

namespace AnoMech.Core.Combat;

internal enum CombatBarrierOrderProfile { Default, Party100V1 }

// A partial hit needs a complete, observed order for the shields on this recipient.
internal static class CombatPartyBarrierOrder100
{
    internal sealed record Observation(uint[] Statuses, string Evidence)
    {
        internal Observation(float time, uint[] statuses, string report = "6MaK1w4hXbt3cZvQ/6")
            : this(statuses, $"{report} +{time:F3}: same-hit recipient shield order") { }
    }
    private static readonly Observation[] Observations =
    [
        new(115.568f, [1218, 1917, 1362, 297]),
        new(87.723f, [2597, 3903]), new(90.438f, [1178, 3903]), new(123.278f, [2597, 2697, 297]),
        new(123.233f, [1218, 2697, 297]), new(1095.288f, [1362, 2697, 297]),
        new(123.366f, [2697, 1918, 297]),
        new(123.412f, [1178, 1917, 2697, 297]), new(215.638f, [3903, 1362, 297]),
        new(215.55f, [3903, 1362, 1918, 297]), new(277.68f, [2597, 1917]), new(277.68f, [488, 1917]),
        new(460.172f, [1178, 1918, 297]), new(481.773f, [3903, 1917]), new(573.98f, [1178, 3830, 1218, 297]),
        new(752.020f, [3830, 1362, 297]), // 40332 on PLD: 50,883 Guardian, 22,997 Veil, 55,499 Galvanize.
        new(891.405f, [2597, 1362, 297]), new(931.818f, [2597, 1917, 2697]),
        new(967.376f, [2597, 3903, 297]), new(967.42f, [3903, 488, 297]),
        new(593.897f, [1178, 1362], "WLXqHARMnBbC7zaT/1"),
        new(347.785f, [1178, 1362, 297], "cMpjK1z3nTJvrLC7/1"),
        new(552.952f, [488, 1362, 297], "jWqRaMTJ2G1DF96g/130"),
        // Each adjacent pair was consumed in this order on one recipient. Prefer a
        // single hit above when its layers already cover the requested combination.
        new([488, 1917, 1362, 297], "6MaK1w4hXbt3cZvQ/6 +277.680 and +115.568, jWqRaMTJ2G1DF96g/130 +552.952"),
        new([3903, 1362, 2697, 297], "6MaK1w4hXbt3cZvQ/6 +215.638 and +1095.288, joined at Divine Veil"),
        new([2597, 1917, 297], "6MaK1w4hXbt3cZvQ/6 +277.680 and +115.568, joined at Seraphic Veil")
    ];

    // Two recipients of the same Burnished Glory establish the relative order through
    // Improvised Finish: one has Seraphic Veil before it, the other Catalyze after it.
    private static readonly uint[] ScholarPartyOrder = [1917, 2697, 1918, 297];
    internal const string ScholarPartyEvidence = "6MaK1w4hXbt3cZvQ/6, 40170 at +123.412 and +123.366";
    internal static bool HasScholarPartyOrder(IReadOnlyCollection<uint> statuses) =>
        statuses.Count > 1 && statuses.Distinct().Count() == statuses.Count && statuses.All(ScholarPartyOrder.Contains);
    internal static int ScholarPartyPriority(uint status) => System.Array.IndexOf(ScholarPartyOrder, status);

    internal static Observation? Find(IReadOnlyCollection<uint> statuses)
    {
        if (statuses.Count < 2 || statuses.Distinct().Count() != statuses.Count) return null;
        foreach (var row in Observations)
            if (statuses.All(row.Statuses.Contains)) return row;
        return null;
    }
}
