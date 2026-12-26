using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game.Party;

namespace AnoMech.Scenarios.Dragonsong.P2StrengthOfTheWard;

// P2 from Thordan's first Ascalon's Mercy to the Ascalon's Might after Heavenly Heel, including
// Strength of the Ward ("一运"). Bearings are degrees clockwise from north.
public sealed class DragonsongP2StrengthOfTheWardState
{
    internal bool PaladinTakesHeel { get; set; }

    // cactbot phase 2 with 0 = Ascalon's Mercy Concealed starting (550.0).
    public const float SpiralThrustAt = 33.0f;
    public static float HeavyImpactAt(int ring) => 33.0f + ring * 1.9f;
    public const int HeavyImpactRings = 5;
    public const float MercyConesAt = 38.1f;
    // The summoned ring (block clock after the intro; P2 log - 8.6): the knights appear 24.0,
    // "帝王的荣耀！" 30.36, the knights leave 32.9 and Thordan 33.2, the first four land 34.3 and
    // Grinnaux 48.4.
    public const float SummonAt = 15.4f;
    public const float GloryAt = 21.76f;
    public const float KnightsLeaveAt = 24.3f;
    public const float ThordanLeavesAt = 24.6f;
    // Scenario clock (P2 log time - 8.6s): back for the second Mercy, and the knights' warp-out (video 2).
    public const float ThordanBackAt = 34.4f;
    public const float KnightsWarpOutAt = 57.6f;
    public const float KnightsGoneAfter = 3f;
    public const float KnightsLandAt = 25.7f;
    public const float GrinnauxLandsAt = 39.8f;
    // Ser Grinnaux's void zones begin (P2 log 48.87s); they go off 9s later.
    public const float DimensionalCollapseAt = 40.27f;
    public const float LeapMarkerAt = 40.18f;
    public const float ThordanEdgeAt = 40.36f;
    public const float BashTethersAt = 44.49f;
    // The leaps, the charges and Dragon's Rage going off (P2 log 57.88s, 58.20s, 58.28s).
    public const float LeapAt = 49.28f;
    public const float BashAt = 49.6f;
    public const float DragonsRageAt = 49.68f;
    public const float TowersAt = 52.8f;

    // The two opposite 8-way directions no Spiral Thrust starts from or crosses to.
    public int SafeGap { get; }
    // Each knight's 8-way start, one per remaining opposite pair.
    public IReadOnlyList<int> SpiralKnights { get; }
    public float GuerriqueBearing { get; }
    public Vector3 ImpactOrigin => DragonsongConstants.Bearing(GuerriqueBearing, 7f);

    // Where King Thordan reappears. The two charge sources are 10y out, at ±120°.
    public float ThordanBearing { get; }
    internal Vector3 KnightSpot(bool left) =>
        DragonsongConstants.Bearing(ThordanBearing + (left ? -120f : 120f), 10f);

    public IReadOnlyList<PartyRole> Leapers { get; }
    public PartyRole RageTarget { get; }
    internal PartyRole LeftBashTarget { get; }
    internal PartyRole RightBashTarget { get; }

    public DragonsongP2StrengthOfTheWardState(Rng rng, Moniqi.Control.Protocol.DragonsongTargetPlan? targets = null)
    {
        SafeGap = rng.Next(4);
        GuerriqueBearing = rng.Fork("dsr-p2-heavy-impact").Next(4) * 90f;
        SpiralKnights = Enumerable.Range(0, 4).Where(pair => pair != SafeGap).Select(pair => pair + (rng.NextBool() ? 4 : 0)).ToArray();
        ThordanBearing = rng.Next(8) * 45f;
        var nonTanks = Enum.GetValues<PartyRole>().Where(r => r is not (PartyRole.MainTank or PartyRole.OffTank))
            .OrderBy(_ => rng.Next(int.MaxValue)).ToArray();
        Leapers = nonTanks.Take(3).ToArray();
        RageTarget = nonTanks[3];
        // The six initial 84 tethers in the clears were on players without blue marks.
        var initial = rng.Fork("dsr-p2-bash").Shuffle(nonTanks.Skip(3).ToArray()).ToArray();
        LeftBashTarget = initial[0];
        RightBashTarget = initial[1];
        if (targets?.Has("p2.strength") == true)
        {
            Leapers = targets.Roles("p2.strength", "leap");
            RageTarget = targets.One("p2.strength", "stack");
            LeftBashTarget = targets.One("p2.bash", "left");
            RightBashTarget = targets.One("p2.bash", "right");
        }
    }

    // The safe gap's two bearings, one in each half of the Mogu split: the A-1-B-2 half (north to
    // southeast) is the off tank's, the 4-D-3-C half (northwest to south) the main tank's.
    public float StGapBearing => SafeGap * 45f;
    public float MtGapBearing => SafeGap * 45f + 180f;
}
