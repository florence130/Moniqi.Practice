using System;
using System.Collections.Generic;
using System.Linq;

namespace AnoMech.Core.Combat;

internal static class CombatRaidBurstPlanner
{
    // Preserve pull-specific cooldowns and the spacing of earned actions in a recorded burst.
    // The caller supplies one level-100 job's chronological inputs and the engine's charge clock.
    internal static int[] CarryLevel100Recasts(uint job, IReadOnlyList<(uint Action, int TimeMs)> inputs,
        Func<uint, (double Ready, double Recast)?> readCooldown)
    {
        var times = inputs.Select(i => i.TimeMs).ToArray();
        var cooldowns = new Dictionary<uint, (double Ready, double Recast)>();
        var offsets = new Dictionary<uint, int>();
        var signs = new List<int>(3);
        int lastNinjutsu = -1;
        uint dance = 0;
        for (int i = 0; i < inputs.Count; i++)
        {
            var (action, time) = inputs[i];
            bool anchor = job switch
            {
                38 => action is 15997 or 15998 or 16011 or 16013,
                24 => action == 136,
                30 => action is 16493 or 2264 or 36957 or 36958 or 3566,
                32 => action == 3639,
                35 => action is 7517 or 7519,
                _ => false
            };
            if (anchor)
            {
                var clock = cooldowns.TryGetValue(action, out var planned) ? planned : readCooldown(action);
                if (clock is { Recast: > 0 } cd)
                {
                    times[i] = Math.Max(time, (int)Math.Ceiling(cd.Ready * 1000 - 1e-6));
                    offsets[action] = times[i] - time;
                    cooldowns[action] = (times[i] / 1000d + cd.Recast, cd.Recast);
                }
            }
            if (job == 38 && action is 15997 or 15998) dance = action;
            uint parent = job switch
            {
                38 when action is >= 15999 and <= 16002 or 16192 or 16196 => dance,
                24 when action == 37009 => 136,
                30 when action == 25774 => 16493,
                30 when action == 16492 => 2264,
                32 when action == 25755 => 3639,
                _ => 0
            };
            if (job == 30 && action is 2259 or 2261 or 2263 or >= 18805 and <= 18807) signs.Add(i);
            if (parent != 0 && offsets.TryGetValue(parent, out int parentShift)) times[i] += parentShift;
            if (job == 30 && action is >= 2265 and <= 2271 or 16491 or 16492 or 7403 or >= 18873 and <= 18881)
            {
                int first = signs.Count > 0 ? signs[0] : i;
                // A carried Kassatsu can push its signs past the start of the next Raiton.
                // Keep the original intra-chain spacing and at least one legal recovery
                // between chains. A long downtime absorbs the drift naturally.
                int shift = times[i] - time;
                if (lastNinjutsu >= 0 && times[lastNinjutsu] > inputs[lastNinjutsu].TimeMs)
                {
                    int recovery = inputs[lastNinjutsu].Action == 7403 || action is >= 18873 and <= 18881 ? 1000 : 1500;
                    shift = Math.Max(shift, times[lastNinjutsu] + recovery - inputs[first].TimeMs);
                }
                foreach (var sign in signs) times[sign] = inputs[sign].TimeMs + shift;
                times[i] = time + shift;
                lastNinjutsu = i;
                signs.Clear();
            }
            if (job == 38 && action is 16192 or 16196) dance = 0;
        }
        return times;
    }

    internal static bool IsTeamBuff(byte? job, uint action) => (job, action) switch
    {
        (23, 118 or 25785) or (28, 7436) or (22, 3557) or (35, 7520) or (39, 24405) or
        (30, 36957) or (38, 16196) or (27, 25801) or (42, 34675) => true,
        _ => false
    };

    internal static float[] GroupWindows(IEnumerable<float> anchors)
    {
        var windows = new List<float>();
        float previous = float.NegativeInfinity;
        foreach (var at in anchors.Order())
        {
            if (at - previous > 20f) windows.Add(at);
            previous = at;
        }
        return windows.ToArray();
    }

    private const float PlannedBurstSeconds = 15;

    internal static (float Left, float UntilNext) WindowState(IReadOnlyList<float> windows, float now)
    {
        float left = 0, next = float.MaxValue;
        foreach (var at in windows)
        {
            if (now >= at - 1 && now <= at + PlannedBurstSeconds) left = Math.Max(left, at + PlannedBurstSeconds - now);
            if (at > now) next = Math.Min(next, at - now);
        }
        return (left, next);
    }

    internal static double TimeUntilBurstEffect((float Left, float UntilNext)? planned, bool active, double recast)
    {
        if (active) return 0;
        if (planned is not { } window) return double.PositiveInfinity;
        if (window.Left <= 0 || window.Left > PlannedBurstSeconds) return window.UntilNext;
        // The anchor is an input. Allow one GCD for its effect to reach the recipient or target.
        return Math.Max(0, recast - (PlannedBurstSeconds - window.Left));
    }

    internal static bool ReserveForWindow((float Left, float UntilNext) window, double recast, double? targetLifetime = null) =>
        window.Left <= 0 && window.UntilNext > 1 && window.UntilNext < recast && double.IsFinite(recast) &&
        !(targetLifetime >= 0 && targetLifetime <= window.UntilNext);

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
