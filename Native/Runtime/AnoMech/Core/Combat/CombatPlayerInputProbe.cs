#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace AnoMech.Core.Combat;

public static class CombatPlayerInputProbe
{
    public static IReadOnlyList<CombatJobModelAction> Candidates(IReadOnlyList<CombatJobModelAction> actions,
        Func<uint,CombatJobActionMetadata?> metadata)
        => actions.Where(action => action.Ready && action.ComboReady && action.HotbarEntry && action.DamagePotency > 0 &&
            action.Kind is "spell" or "weaponskill" or "ability" && metadata(action.ActionId) is { CanTargetHostile: true, HasTargetPermissions: true }).ToArray();
}
