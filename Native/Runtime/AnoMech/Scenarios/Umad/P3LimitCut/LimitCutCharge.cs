using System;
using System.Linq;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Umad.P3LimitCut.UmadP3LimitCutState;

namespace AnoMech.Scenarios.Umad.P3LimitCut;

internal static class LimitCutCharge
{
    internal static void Prepare(SimParty party, SimEnemy? clone, PartyRole role, int spot,
        Func<SimCharacter[], SimCharacter> pickRandom)
    {
        if (clone == null) return;
        var target = ChargeTarget(party, role, pickRandom);
        var origin = SpotPosition(spot);
        var facing = target == null ? SpotHeading(spot) + MathF.PI :
            MathF.Atan2(target.Position.X - origin.X, target.Position.Z - origin.Z);
        clone.SetPosition(new Placement(origin, facing));
    }

    private static SimCharacter? ChargeTarget(SimParty party, PartyRole role, Func<SimCharacter[], SimCharacter> pickRandom)
    {
        if (party.Get(role) is { } numbered && numbered.IsAlive()) return numbered;
        var alive = party.ActiveMembers().Where(member => member.IsAlive()).ToArray();
        return alive.Length == 0 ? null : pickRandom(alive);
    }
}
