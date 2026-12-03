using System.Linq;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Scenarios.Dsr;

internal static class DsrCauterizeRoles
{
    internal static Rules.Hazard? Lane(Rules.DsrEncounter encounter, Rules.PartyMember member)
    {
        if (encounter.Phase != Rules.Phase.P6Dragons || !member.Alive) return null;
        var lanes = encounter.Hazards.Where(h => h.IsWildCharge && !h.Resolved && h.Resolve >= encounter.Time).ToArray();
        if (lanes.Length != 2) return null;
        var action = member.Slot switch { 0 => 27966, 1 => 27967, _ => member.Element switch { "Boiling" or "Pyretic" => 27967, "Freezing" or "DeepFreeze" => 27966, _ => 0 } };
        return action != 0 ? lanes.FirstOrDefault(h => h.ActionId == action) : lanes.OrderBy(h => Rules.Vec2.Distance(member.Position, h.Origin)).ThenBy(h => h.ActionId).First();
    }

    internal static Rules.Vec2 Position(Rules.Hazard lane, Rules.PartyMember member)
        => lane.Origin + Rules.Vec2.Direction(lane.Facing) * (member.Slot < 2 ? 16 : 30);

    internal static bool WrongSide(Rules.DsrEncounter encounter, Rules.PartyMember member, Rules.Vec2 point)
    {
        if (encounter.Phase != Rules.Phase.P6Dragons || member.Element is not ("Boiling" or "Freezing" or "Pyretic" or "DeepFreeze")) return false;
        var dark = encounter.FindActor("NidhoggP6"); var light = encounter.FindActor("HraesvelgrP6");
        if (dark == null || light == null) return false;
        var darkSide = Rules.Vec2.Distance(point, dark.Position) < Rules.Vec2.Distance(point, light.Position);
        return darkSide ? member.Element is "Boiling" or "Pyretic" : member.Element is "Freezing" or "DeepFreeze";
    }
}
