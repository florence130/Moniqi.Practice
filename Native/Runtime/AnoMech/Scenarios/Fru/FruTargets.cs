using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using Moniqi.Control.Protocol;

namespace AnoMech.Scenarios.Fru;

internal static class FruTargets
{
    internal static DragonsongTargetPlan? For(SimWorld world) =>
        (world.SimEvents.Listener as Encounter.FruEncounterScenario)?.Targets;

    internal static PartyRole[] Roles(this DragonsongTargetPlan plan, string id, string choice = "yes") =>
        plan.Seats(id, choice).Select(seat => (PartyRole)seat).ToArray();

    internal static PartyRole One(this DragonsongTargetPlan? plan, string id, PartyRole rolled) =>
        plan?.Has(id) == true ? (PartyRole)plan.Seats(id, "yes").Single() : rolled;

    internal static void ResolveSplit(DragonsongTargetPlan? plan, string id, ref bool pairs, ref bool supports)
    {
        if (plan?.Has(id) != true) return;
        pairs = plan.Choice(id, 0) != "spread";
        supports = plan.Choice(id, 0) == "yes";
    }

    // A dead or displaced target cannot bypass the mechanic's live eligibility check.
    // Rank explicitly selected players ahead of seed-filled ones, then preserve roll order.
    internal static SimCharacter Eligible(DragonsongTargetPlan? plan, string id, IEnumerable<SimCharacter> pool, SimCharacter rolled)
    {
        if (plan?.Has(id) != true) return rolled;
        int Rank(SimCharacter member)
        {
            if (member is not ISimPartyMember seat) return 4;
            var pinned = plan.IsPinned(id, (int)seat.Role);
            return plan.Choice(id, (int)seat.Role) == "yes" ? pinned ? 0 : 1 : pinned ? 3 : 2;
        }
        return pool.Prepend(rolled).OrderBy(Rank).First();
    }

    internal static SimCharacter[] Ordered(SimWorld world, string id, IEnumerable<SimCharacter> shuffled, int count)
    {
        var plan = For(world);
        if (plan?.Has(id) != true) return shuffled.Take(count).ToArray();
        var members = shuffled.ToArray();
        var order = id == "fru.bound" ? plan.Roles(id) :
            Enumerable.Range(1, 4).Select(i => plan.Roles(id, i.ToString()).Single()).ToArray();
        var picks = order.Select(role => members.FirstOrDefault(m => m is ISimPartyMember p && p.Role == role)).ToArray();
        var remaining = new Queue<SimCharacter>(members.Where(m => !picks.Contains(m))
            .OrderBy(m => m is ISimPartyMember p && plan.IsPinned(id, (int)p.Role)));
        for (var i = 0; i < picks.Length; ++i)
            if (picks[i] == null && remaining.TryDequeue(out var member)) picks[i] = member;
        return picks.OfType<SimCharacter>().ToArray();
    }
}
