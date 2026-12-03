using System;
using System.Collections.Generic;
using System.Linq;

namespace AnoMech.Core.Combat;

internal static class CombatRaidBurstPlanner
{
    internal static double First(double end, IReadOnlyList<double> ready, double opener = 2.5, double recast = 120)
    {
        if (!double.IsFinite(end) || !double.IsFinite(opener) || !double.IsFinite(recast) || recast <= 0 ||
            ready.Any(r => !double.IsFinite(r) || r < 0)) throw new ArgumentOutOfRangeException(nameof(ready));
        var intervals = ready.Where(r => r + .7 <= end).Select(r =>
            (Ready: r, Latest: end - .7 - Math.Floor((end - .7 - r) / recast) * recast)).ToArray();
        if (intervals.Length == 0) return double.PositiveInfinity;
        // Each interval preserves that provider's maximum number of uses before the deadline.
        // Choose the earliest point covered by the most intervals; outliers retain their own count-first policy.
        return intervals.Select(i => Math.Max(opener, i.Ready)).Append(opener).Distinct()
            .OrderByDescending(t => intervals.Count(i => t >= i.Ready && t <= i.Latest))
            .ThenBy(t => t).First();
    }
}
