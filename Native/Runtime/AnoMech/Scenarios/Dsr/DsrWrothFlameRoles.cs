using System.Collections.Generic;
using System.Linq;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Scenarios.Dsr;

internal static class DsrWrothFlameRoles
{
    internal static IReadOnlyDictionary<int, Rules.Vec2> Plan(Rules.DsrEncounter encounter)
    {
        var result = new Dictionary<int, Rules.Vec2>();
        if (encounter.Phase != Rules.Phase.P6Dragons) return result;
        var spreads = encounter.Hazards.Where(h => !h.Resolved && h.ActionId == 29739).OrderBy(h => h.TargetSlot).ToArray();
        var stacks = encounter.Hazards.Where(h => !h.Resolved && h.ActionId == 29740).OrderBy(h => h.TargetSlot).ToArray();
        if (spreads.Length != 4 || stacks.Length != 2) return result;
        var tail = encounter.Cues.LastOrDefault(c => c.Kind == "CastStart" && c.ActorKey == "NidhoggP6" && c.ActionId is 27947 or 27949)?.ActionId == 27949;
        var x = tail ? 16 : 6;
        for (var i = 0; i < spreads.Length; i++) result[spreads[i].TargetSlot] = new(-x, -18 + i * 12);
        for (var i = 0; i < stacks.Length; i++)
            foreach (var member in encounter.Party.Where(p => p.Alive && (encounter.WrothNavigationMask(stacks[i]) & (1 << p.Slot)) != 0))
                result[member.Slot] = new(x, i == 0 ? -6 : 6);
        return result;
    }
}
