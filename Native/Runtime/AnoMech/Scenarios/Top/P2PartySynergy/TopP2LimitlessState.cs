using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Top.P2PartySynergy;

internal sealed class TopP2LimitlessState
{
    internal Placement North { get; }
    internal Placement South { get; }
    internal Placement Sagittarius { get; }
    internal Direction Shield { get; }
    internal IReadOnlyList<PartyRole> InitialTethers { get; }
    internal IReadOnlyList<PartyRole> Meteors { get; }
    internal SimTether? NorthLine { get; set; }
    internal SimTether? SouthLine { get; set; }
    internal PartyRole? Charged { get; set; }
    internal Placement? Arrow { get; set; }

    internal TopP2LimitlessState(Rng rng)
    {
        // Rotate and mirror the recorded 22y formation for practice. The frequency
        // and correlation of the live orientations are not known.
        var north = rng.NextObj(Direction.NE, Direction.NW);
        North = Edge(north);
        South = Edge(north.Flip());
        Sagittarius = Edge(Direction.Cardinal[rng.Next(4)]);
        Shield = rng.NextObj(Direction.W, Direction.E).RotateRad(rng.NextSign() * MathF.PI / 6);
        var roles = Enum.GetValues<PartyRole>();
        InitialTethers = rng.Shuffle(roles).Take(2).ToArray();
        Meteors = rng.Shuffle(roles.Where(role => !role.IsTank())).Take(3).ToArray();
    }

    internal static Placement Edge(Direction direction) => direction.Apply(new Placement(new Vector3(0, 0, -22), 0));
}
