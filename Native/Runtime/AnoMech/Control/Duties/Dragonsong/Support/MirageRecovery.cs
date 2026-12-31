#nullable enable
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;

namespace AnoMech.Control;

public sealed partial class ClientCombatRuntime
{
    private PartySupportPlan? PrepareMirageRecovery(SupportInput input, DragonsongFight fight, float clock)
    {
        var threats = MirageForecast.Rank(input.World, fight, input.Source, clock, ShieldAt, seat =>
            activeModelPlans.Values.Any(plan => plan.Source != input.Source && plan.Source.IsAlive() && plan.Target == seat && plan.Healing && DragonsongRecovery.IsEyeDirectHeal(plan.Action.ActionId)));
        var urgent = threats.Where(t => t.Urgent).Select(t => t.Seat).ToArray();
        if (urgent.Length >= 2 && input.Group(urgent, split: true, deadline: threats[0].Remaining, coverFirst: true) is { } group)
            return group;
        foreach (var threat in threats)
            if (input.Direct(threat.Seat, threat.Remaining) is { } direct) return direct;
        return null;
    }
}
