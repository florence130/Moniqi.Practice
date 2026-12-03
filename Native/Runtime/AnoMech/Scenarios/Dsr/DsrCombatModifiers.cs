using System.Collections.Generic;
using System.Linq;

namespace AnoMech.Scenarios.Dsr;

public static class DsrCombatModifiers
{
    public static bool OrdinaryOutgoingContextKnown(IEnumerable<ushort> sourceStatuses)
        => sourceStatuses.All(id => id is 2775 or 2776 or 2777 or 1204 or 158 or 1871 or 1895 or 1191 or 1457 or 155 or 297 or 1918 or 2607 or 2608 or 2609);

    public static bool OrdinaryTargetContextKnown(IEnumerable<ushort> targetStatuses)
        => targetStatuses.All(id => id is 1204 or 158 or 1871 or 1895 or 1193 or 155);

    public static bool FriendlyHealingTargetContextKnown(IEnumerable<ushort> targetStatuses)
        => targetStatuses.All(id => id is 1204 or 158 or 1871 or 1895 or 1191 or 1457 or 155 or 297 or 1918 or 2607 or 2608 or 2609);

    public static bool ProbeIncomingContextKnown(IEnumerable<ushort> sourceStatuses, IEnumerable<ushort> targetStatuses)
        => sourceStatuses.All(id => id is 1871 or 1895 or 155) && targetStatuses.All(id => id is 1204 or 158 or 155);
}
