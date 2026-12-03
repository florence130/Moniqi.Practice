using System;
using System.Collections.Generic;
using System.Linq;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Scenarios.Dsr;

internal static class DsrHallowedPlumeRoles
{
    internal static IReadOnlyDictionary<int, Rules.Vec2> Plan(Rules.DsrEncounter encounter)
    {
        var result = new Dictionary<int, Rules.Vec2>();
        if (encounter.Phase != Rules.Phase.P6Dragons) return result;
        var plume = encounter.Hazards.FirstOrDefault(h => h.ActionId == 27945 && !h.Resolved && h.Resolve >= encounter.Time);
        var cast = encounter.CurrentCast("HraesvelgrP6");
        if (plume == null && cast?.ActionId is not (27939 or 27940 or 27942 or 27943)) return result;
        var wing = plume == null ? null : encounter.Hazards.FirstOrDefault(h => h.ActionId is 27941 or 27944 && Math.Abs(h.Resolve - plume.Resolve) < .01f);
        var far = plume?.NearestFarthest ?? cast!.ActionId is 27940 or 27943;
        var safeY = wing != null ? -wing.Origin.Y : cast!.ActionId is 27939 or 27940 ? -11 : 11;
        var second = cast?.Group == "P6HallowedWingsPlume2" || plume != null && encounter.Hazards.Any(h =>
            h.ActionId is 27948 or 27950 && Math.Abs(h.Resolve - plume.Resolve) < .01f);
        var dive = plume == null ? null : encounter.Hazards.FirstOrDefault(h => h.ActionId == 27966 && !h.IsWildCharge && Math.Abs(h.Resolve - plume.Resolve) < .01f);
        var safeX = dive == null ? 0 : -dive.Origin.X;
        var offset = 9f;
        if (second)
        {
            var tail = encounter.CurrentCast("NidhoggP6")?.ActionId == 27949 || plume != null && encounter.Hazards.Any(h =>
                h.ActionId == 27950 && Math.Abs(h.Resolve - plume.Resolve) < .01f);
            offset = tail ? 20 : 8;
        }
        foreach (var member in encounter.Party.Where(p => p.Alive))
        {
            var tank = member.Slot < 2;
            var x = safeX + (tank == far ? -offset : offset);
            result[member.Slot] = new(x, safeY + (tank ? member.Slot == 0 ? 9 : -9 : 0));
        }
        return result;
    }
}
