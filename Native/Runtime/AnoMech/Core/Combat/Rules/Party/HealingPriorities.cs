#nullable enable
using System;
using System.Collections.Generic;

namespace AnoMech.Core.Combat;

// Ordered source keys. A level sync may resolve a key to its lower-level action.
internal static class HealingPriorities
{
    private sealed class Priority(string[] group, string[] direct)
    {
        internal readonly IReadOnlyList<string> Group = Array.AsReadOnly(group);
        internal readonly IReadOnlyList<string> Direct = Array.AsReadOnly(direct);
        internal readonly IReadOnlyList<string> Both = Array.AsReadOnly<string>([.. group, .. direct]);
    }

    private static readonly Priority WhiteMage = new(["AFFLATUS_RAPTURE", "MEDICA_II", "MEDICA"],
        ["TETRAGRAMMATON", "AFFLATUS_SOLACE", "CURE_II", "CURE", "REGEN"]);
    private static readonly Priority Scholar = new(["INDOMITABILITY", "WHISPERING_DAWN", "SUCCOR"],
        ["EXCOGITATION", "LUSTRATE", "PHYSICK"]);
    private static readonly Priority Astrologian = new(["CELESTIAL_OPPOSITION", "ASPECTED_HELIOS", "HELIOS"],
        ["EXALTATION", "ESSENTIAL_DIGNITY", "CELESTIAL_INTERSECTION", "ASPECTED_BENEFIC", "BENEFIC_II", "BENEFIC"]);
    private static readonly Priority Sage = new(["IXOCHOLE", "HOLOS", "PHYSIS_II", "PROGNOSIS"],
        ["DRUOCHOLE", "TAUROCHOLE", "DIAGNOSIS"]);

    internal static IReadOnlyList<string> For(uint job, bool group, bool allowDirectFallback)
    {
        var order = job switch { 24 => WhiteMage, 28 => Scholar, 33 => Astrologian, 40 => Sage, _ => null };
        if (order == null) return Array.Empty<string>();
        if (!group) return order.Direct;
        return allowDirectFallback ? order.Both : order.Group;
    }
}
