using System;
using System.Collections.Generic;
using System.Linq;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Scenarios.Dsr;

internal static class DsrWyrmsbreathRoles
{
    internal static IReadOnlyDictionary<int, Rules.Vec2> Plan(Rules.DsrEncounter encounter)
    {
        var result = new Dictionary<int, Rules.Vec2>();
        if (encounter.Phase != Rules.Phase.P6Dragons) return result;
        var breaths = encounter.Hazards.Where(h => !h.Resolved && h.ActionId is 27958 or 27959).ToArray();
        if (breaths.Length != 6) return result;
        var first = breaths.Any(h => h.AllowOppositeBreath);
        var shared = encounter.Hazards.Any(h => !h.Resolved && h.ActionId == 27961);
        if (first)
        {
            var fire = breaths.Where(h => h.ActionId == 27958).OrderBy(h => h.TargetSlot).ToArray();
            var ice = breaths.Where(h => h.ActionId == 27959).OrderBy(h => h.TargetSlot).ToArray();
            var pairs = new[] { new Rules.Vec2(0, 7.7f), new Rules.Vec2(-5.5f, 18.3f), new Rules.Vec2(5, 18.3f) };
            for (var i = 0; i < 3; i++)
            {
                result[fire[i].TargetSlot] = pairs[i] + new Rules.Vec2(.4f, 0);
                result[ice[i].TargetSlot] = pairs[i] - new Rules.Vec2(.4f, 0);
            }
            result[0] = shared ? new(-.3f, -9) : new(-12.5f, -14.5f);
            result[1] = shared ? new(.3f, -9) : new(12.5f, -14.5f);
        }
        else
        {
            foreach (var group in breaths.GroupBy(h => h.ActionId))
            {
                var members = group.OrderBy(h => h.TargetSlot).ToArray();
                for (var i = 0; i < members.Length; i++)
                {
                    var angle = (17 + 12 * i) * MathF.PI / 180;
                    var sign = members[i].ActionId == 27958 ? 1 : -1;
                    result[members[i].TargetSlot] = members[i].Origin + new Rules.Vec2(sign * MathF.Cos(angle), -sign * MathF.Sin(angle)) * 24;
                }
            }
            result[0] = shared ? new(-.3f, 0) : new(-14.8f, -12);
            result[1] = shared ? new(.3f, 0) : new(14.3f, 12.1f);
        }
        return result;
    }

    internal static int OppositePartner(Rules.DsrEncounter encounter, Rules.Hazard breath, IReadOnlyList<Rules.Vec2> positions)
        => !breath.AllowOppositeBreath ? -1 : encounter.Hazards.Where(h => h.ActionId is 27958 or 27959 &&
                h.ActionId != breath.ActionId && h.Resolve == breath.Resolve && h.TargetSlot >= 0 && encounter.Party[h.TargetSlot].Alive)
            .OrderBy(h => Rules.Vec2.Distance(positions[h.TargetSlot], positions[breath.TargetSlot]))
            .Select(h => h.TargetSlot).FirstOrDefault(-1);
}
