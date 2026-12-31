using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Game.Party;

namespace AnoMech.Scenarios.Dragonsong.P2SanctityOfTheWard;

// Sanctity of the Ward, first half ("二运" swords): the dragon's eye and Thordan's gaze, Ser
// Zephirin's four alternating Sacred Sever stacks, and Sers Adelphel and Janlenoux charging round the
// rim leaving Brightspheres. Bearings are degrees clockwise from north.
public sealed class DragonsongP2SanctityOfTheWardState
{
    // cactbot phase 2 with 0 = Sanctity of the Ward starting (634.7).
    public const float GazeAt = 17.7f;
    public static float SeverAt(int hit) => 17.5f + hit * 1.8f;
    public const int SeverHits = 4;
    // The three Shining Blade legs, 1.554s apart (P2 log 111.03s on), and when each Brightsphere goes
    // off after the first: the same in all three logs, three quick ones per leg.
    public static float ChargeAt(int leg) => 17.61f + leg * 1.554f;
    private static readonly float[] SphereAfterCharge = [2.35f, 2.67f, 3.02f, 3.95f, 4.27f, 4.62f, 5.51f, 5.82f, 6.18f];
    public static float SphereAt(int sphere) => ChargeAt(0) + SphereAfterCharge[sphere];
    public const int SpheresPerKnight = 9;

    // Each knight's path: from the middle out to the rim, then twice 112.5° around it, the same way.
    public bool Clockwise { get; }
    // The dragon's eye, 40y out on one of the eight spokes.
    public float EyeBearing { get; }
    public float ThordanBearing { get; }
    public const float ThordanRimRadius = 25f;
    // Ser Zephirin's diagonal; Sever 1 goes to the half away from him.
    public float ZephirinBearing { get; }
    public PartyRole FirstSever { get; }
    public PartyRole SecondSever { get; }

    public DragonsongP2SanctityOfTheWardState(Rng rng, Moniqi.Control.Protocol.DragonsongTargetPlan? targets = null)
    {
        Clockwise = rng.NextBool();
        EyeBearing = rng.Next(8) * 45f;
        ZephirinBearing = 45f + rng.Next(4) * 90f;
        var roles = Enum.GetValues<PartyRole>().OrderBy(_ => rng.Next(int.MaxValue)).ToArray();
        FirstSever = roles[0];
        SecondSever = roles[1];
        ThordanBearing = (EyeBearing + (2 + rng.Next(5)) * 45f) % 360f;
        if (targets?.Has("p2.sever") == true)
        {
            FirstSever = targets.One("p2.sever", "1");
            SecondSever = targets.One("p2.sever", "2");
        }
    }

    // The knight that starts east of the middle faces south when the path turns clockwise.
    public float[] RimPoints(bool eastKnight)
    {
        var first = eastKnight == Clockwise ? 180f : 0f;
        var step = Clockwise ? 112.5f : -112.5f;
        return [first, first + step, first + 2 * step];
    }

    public IReadOnlyDictionary<PartyRole, bool> EastGroup()
        => DragonsongP2SanctityOfTheWardMoguAi.SeverSides(FirstSever, SecondSever, ZephirinBearing < 180f);

    // BossMod's P2SanctityOfTheWard1Hints: each half waits off Ser Zephirin's diagonal, turned the way
    // the charges turn, then moves on once the 3rd (or, when the charges come late, the 5th) sphere has
    // gone off. "Early" when Zephirin's eastern diagonal is the southeast one and the charges turn
    // clockwise, or northeast and anticlockwise.
    public bool ChargesEarly
    {
        get
        {
            var east = ZephirinBearing < 180f ? ZephirinBearing : ZephirinBearing - 180f;
            return east > 90f == Clockwise;
        }
    }

    public float SafeBearing(bool eastHalf, float offset)
    {
        var bearing = ZephirinBearing + (Clockwise ? offset : -offset);
        bearing = (bearing % 360f + 360f) % 360f;
        var onEast = bearing is > 0f and < 180f;
        return onEast == eastHalf ? bearing : bearing + 180f;
    }
}
