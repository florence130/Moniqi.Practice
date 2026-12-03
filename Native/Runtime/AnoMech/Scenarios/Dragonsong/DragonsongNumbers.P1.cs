using System.Collections.Generic;
using AnoMech.Core.EnemyActions;

namespace AnoMech.Scenarios.Dragonsong;

public static partial class DragonsongNumbers
{
    // Per-recipient unmitigated medians. Missing non-tank buster/auto sides retain the duty's
    // approximate 0.66 defence ratio; these are not measured non-tank hits.
    private static readonly Dictionary<uint, (uint Tank, uint Other)> P1Hits = new()
    {
        [25297] = (308058, 466755),
        [25299] = (20739, 31423),
        [25300] = (40902, 63205),
        [25301] = (148950, 225682),
        [25303] = (33246, 51153),
        [25308] = (3012, 4538),
        [25309] = (40048, 61457),
        [25311] = (37732, 60438),
        [25582] = (34229, 51109),
        [28531] = (15882, 24064),
        [28532] = (25300, 38333),
    };

    // UNVERIFIED outside the observed Steel auto/raidwide samples: the common multiplier is
    // fitted to their retained unmitigated hits, not read from a server damage formula.
    internal static IncomingHit? P1Hit(uint actionId, bool steel = false)
        => P1Hits.TryGetValue(actionId, out var hit)
            ? new IncomingHit(hit.Tank * (steel ? 30u : 1u), hit.Other * (steel ? 30u : 1u),
                hit.Tank * (steel ? 30u : 1u), hit.Other * (steel ? 30u : 1u))
            : null;
}
