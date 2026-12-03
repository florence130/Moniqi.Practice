using System;
using System.Collections.Generic;
using System.Linq;

namespace AnoMech.Core.Combat;

// Exact lexicographic scheduling on a fixed time grid for one non-charged cooldown.
// Source readiness/resource admission and the real weave budget remain caller-owned.
internal static class CombatCooldownPlanner
{
    internal readonly record struct Window(double Start, double End);
    internal readonly record struct Plan(double First, int Uses, double BuffOverlap);

    internal static Plan Solve(double now, double recast, double end, double lockSeconds,
        double effectSeconds, IReadOnlyList<Window> uptime, IReadOnlyList<Window> buffs, double step = .1)
    {
        if (!double.IsFinite(now) || !double.IsFinite(end) || !double.IsFinite(recast) || recast <= 0 ||
            !double.IsFinite(step) || step <= 0 || end < now || end - now > 1800 ||
            !double.IsFinite(lockSeconds) || lockSeconds < 0 || !double.IsFinite(effectSeconds) || effectSeconds < 0)
            throw new ArgumentOutOfRangeException(nameof(now));
        var n = (int)Math.Floor((end - now) / step + 1e-7) + 1;
        var cooldownSteps = Math.Max(1, (int)Math.Ceiling(recast / step - 1e-7));
        var merged = new List<Window>();
        foreach (var piece in buffs.SelectMany(b => uptime.Select(u => new Window(Math.Max(b.Start, u.Start), Math.Min(b.End, u.End))))
            .Where(w => w.End > w.Start).OrderBy(w => w.Start))
        {
            if (merged.Count > 0 && piece.Start <= merged[^1].End)
                merged[^1] = new(merged[^1].Start, Math.Max(merged[^1].End, piece.End));
            else merged.Add(piece);
        }
        var best = new Plan[n + 1];
        best[n] = new(double.PositiveInfinity, 0, 0);
        for (var i = n - 1; i >= 0; --i)
        {
            best[i] = best[i + 1];
            var at = now + i * step;
            var legal = false;
            if (at + lockSeconds <= end)
                foreach (var window in uptime)
                    if (at >= window.Start && at + lockSeconds <= window.End) { legal = true; break; }
            if (!legal) continue;
            var tail = best[Math.Min(n, i + cooldownSteps)];
            double reward = 0;
            foreach (var window in merged)
            {
                if (effectSeconds == 0)
                {
                    if (at >= window.Start && at < window.End) { reward = 1; break; }
                }
                else reward += Math.Max(0, Math.Min(at + effectSeconds, Math.Min(end, window.End)) - Math.Max(at, window.Start));
            }
            var take = new Plan(at, 1 + tail.Uses, reward + tail.BuffOverlap);
            if (take.Uses > best[i].Uses || take.Uses == best[i].Uses && take.BuffOverlap >= best[i].BuffOverlap - 1e-7)
                best[i] = take;
        }
        return best[0];
    }
}
