using System;
using System.Collections.Generic;
using System.Linq;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Scenarios.Dsr;

internal static class DsrContactOrbRoles
{
    internal sealed record PlanResult(Dictionary<int, Rules.Vec2> Goals, Dictionary<int, Rules.Hazard> Assignments);

    internal static PlanResult Plan(Rules.DsrEncounter encounter, int playerSlot)
    {
        var goals = new Dictionary<int, Rules.Vec2>();
        var assignments = new Dictionary<int, Rules.Hazard>();
        if (encounter.Phase != Rules.Phase.P4Eyes) return new(goals, assignments);
        var orbs = encounter.Hazards.Where(h => h.ContactOrb && !h.Resolved).ToArray();
        var gilded = orbs.Any(h => h.GildedOrb);
        foreach (var orb in orbs.Where(h => h.GildedOrb == gilded))
        {
            var group = encounter.Party.Where(member => member.Alive && member.EyeColor == orb.RequiredEyeColor &&
                    !assignments.ContainsKey(member.Slot))
                .OrderBy(member => Rules.Vec2.Distance(member.Position, orb.Origin)).ThenBy(member => member.Slot)
                .Take(orb.RequiredCount).ToArray();
            var waitingRadius = Rules.EyeOrbRules.ContactRadius(orb.GildedOrb, Rules.EyeOrbRules.BurstAge(orb.GildedOrb)) + .6f;
            var waitingPoint = orb.Origin - orb.Origin.Normalized * waitingRadius;
            var together = group.Length == orb.RequiredCount && group.All(member =>
                Rules.Vec2.Distance(member.Position, orb.Origin) <= waitingRadius + .15f);
            var destination = encounter.Time >= orb.ReadyAt && together ? orb.Origin : waitingPoint;
            foreach (var member in group)
            {
                assignments.Add(member.Slot, orb);
                if (member.Slot != playerSlot) goals.Add(member.Slot, destination);
            }
        }
        return new(goals, assignments);
    }
}
