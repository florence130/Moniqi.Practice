using System.Collections.Generic;
using System.Linq;

namespace AnoMech.Core.Combat;

// CN actions 185, 186, 24291, 24292 and 37034 name the mutually
// exclusive base shields. The two critical bonuses are separate statuses.
internal static class CombatHealerShieldPolicy
{
    internal const string Profile = "owned-healer-shields-v1";
    internal static bool Eukrasian(uint status) => status is 2607 or 2609;
    internal static bool Managed(uint status) => status is 297 or 1918 or 2607 or 2608 or 2609 or 3365;
    internal static bool Replaces(uint incoming, uint current) =>
        incoming == current || Eukrasian(incoming) && (current == 297 || Eukrasian(current));

    internal static bool Allows(uint incoming, uint amount, IReadOnlyList<CombatShieldEntry> current)
    {
        foreach (var row in current)
        {
            var prior = row.Key.StatusId;
            if (incoming == 297 && Eukrasian(prior)) return false;
            if (!Replaces(incoming, prior) || prior == 297 && Eukrasian(incoming)) continue;
            if (row.RemainingHp > amount) return false;
        }
        return true;
    }

    internal static CombatShieldKey[] Replaced(IReadOnlyList<CombatShieldEntry> current,
        IReadOnlyList<CombatHealerBarrierGrant> grants) =>
        current.Where(row => grants.Any(g => Replaces(g.Status, row.Key.StatusId))).Select(row => row.Key).ToArray();
}
