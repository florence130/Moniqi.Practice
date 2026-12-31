#nullable enable
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    internal bool TryPrepareTrinityTankRecovery(SimPartyNpc source, CombatJobModelBridge model, float timeToImpact,
        out PartySupportPlan? support)
    {
        support = null;
        if (transport == null) return false;
        var ranked = TrinityForecast.AtImpact(game.World, timeToImpact, ShieldAt);
        if (ranked.Length == 0) return false;
        var input = new SupportInput(this, source, model);
        support = input.Group(ranked.Select(t => t.Tank).ToArray(), split: true, deadline: timeToImpact, coverFirst: true);
        if (support == null && ranked[0].NeedsBenediction(timeToImpact))
            support = input.Benediction(ranked[0].Tank, timeToImpact);
        return support != null;
    }
}
