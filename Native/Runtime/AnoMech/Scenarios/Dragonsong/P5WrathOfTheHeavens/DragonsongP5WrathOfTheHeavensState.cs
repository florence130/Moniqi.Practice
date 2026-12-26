using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Game.Party;

namespace AnoMech.Scenarios.Dragonsong.P5WrathOfTheHeavens;

// King Thordan's return through the first trio, from three FFLogs kills (P5 0 = the phase's first
// event; the cast/marker times below are theirs, ±0.1s). Vedrfolnir and the two Spiral Pierce knights
// come from one side (the dive side), Darkscale and Vidofnir from the two sides square to it; Ser
// Grinnaux (Empty Dimension's 6y pocket) stands 9y out on the dive side or across it (two kills to
// one), Ser Charibert (Altar Flare) across from him. Bearings clockwise from north.
public sealed class DragonsongP5WrathOfTheHeavensState
{
    public const float IncarnationAt = 0f;
    public const float DragonsEyeAt = 7.07f;
    public const float KnightsOfTheRoundAt = 21.63f;
    public const float WrathCastAt = 24.75f;
    public const float UntargetableAt = 31.8f;
    public const float TethersAt = 34.49f;
    public const float TwistingDiveCastAt = 34.58f;
    public const float ChainLightningAt = 38.18f;
    public const float ThunderstruckAt = 39.16f;
    public const float SkywardLeapAt = 40.58f;
    public const float SpiralPierceAt = 40.62f;
    public const float GreenMarkerAt = 40.62f;
    // Twisters stand where everyone was a moment after the charges; touched, they throw.
    public const float TwisterSnapshotAt = 41.0f;
    public const float TwistersActiveAt = 42.0f;
    public const float RevealedCastAt = 42.84f;
    public const float ProteansAt = 46.93f;
    public static readonly float[] LiquidHeavenAt = [47.02f, 48.18f, 49.33f, 50.49f, 51.64f];
    public const float LiquidPoolVisualDelay = 1.1f;
    // Estimated from occupancy after each release. Baits commonly overlap the first two drops.
    internal const float FirstLiquidContactDelay = 3.5f;
    internal const float RepeatLiquidContactDelay = 2.5f;
    public const float LiquidPoolsEndAt = 58f;
    public static readonly float[] AltarFlareCastAt = [46.94f, 48.45f, 49.96f, 51.47f];
    public const float AltarFlareCast = 4f;
    public const float CauterizeCastAt = 47.73f;
    public const float EmptyDimensionCastAt = 49.07f;
    public const float ChainLightningResolveAt = 54.18f;
    public const float ReappearAt = 55.0f;
    public const float AncientQuagaCastAt = 55.11f;
    public const float HeavenlyHeelCastAt = 67.52f;
    public static readonly float[] AscalonsMightAt = [74.64f, 76.33f, 77.98f];

    public const float KnightRadius = 23f;
    public const float GrinnauxRadius = 9f;

    public float DiveBearing { get; }
    public float GrinnauxBearing { get; }
    public float CharibertBearing => GrinnauxBearing + 180f;
    public PartyRole LeapTarget { get; }
    // [0] tethered to the knight at the dive side's -30°, [1] to the one at +30°.
    public IReadOnlyList<PartyRole> SpiralTargets { get; }
    public IReadOnlyList<PartyRole> Thunderstruck { get; }
    public PartyRole GreenTarget { get; }
    public PartyRole LiquidTarget { get; }
    public PartyRole AltarTarget { get; }

    public bool Vulnerable(PartyRole role) => role == LeapTarget || SpiralTargets.Contains(role);

    public DragonsongP5WrathOfTheHeavensState(Rng rng, DragonsongP5WrathOfTheHeavensStateOverrides? overrides = null,
        Moniqi.Control.Protocol.DragonsongTargetPlan? targets = null)
    {
        overrides ??= new();
        DiveBearing = (overrides.DiveCardinal ?? rng.Next(4)) * 90f;
        GrinnauxBearing = DiveBearing + ((overrides.GrinnauxOnDiveSide ?? rng.Next(3) < 2) ? 0f : 180f);
        var roles = Enum.GetValues<PartyRole>().OrderBy(_ => rng.Next(int.MaxValue)).ToArray();
        LeapTarget = overrides.LeapTarget ?? roles[0];
        SpiralTargets = overrides.SpiralTargets is { Count: 2 } s ? s : roles.Where(r => r != LeapTarget).Take(2).ToArray();
        var idle = Enum.GetValues<PartyRole>().Where(r => !Vulnerable(r)).OrderBy(_ => rng.Next(int.MaxValue)).ToArray();
        Thunderstruck = overrides.Thunderstruck is { Count: 2 } t ? t : Enum.GetValues<PartyRole>()
            .OrderBy(_ => rng.Next(int.MaxValue)).Where(r => r != overrides.LiquidTarget && r != overrides.AltarTarget).Take(2).ToArray();
        // Moeshen P5A/B. A green bait may carry Thunderstruck. Neither fire
        // chase selects a lightning player. The green bait joins the Altar pool.
        GreenTarget = overrides.GreenTarget ?? idle.First(r => r != overrides.LiquidTarget);
        LiquidTarget = overrides.LiquidTarget is { } liquid && !Thunderstruck.Contains(liquid)
            ? liquid : idle.First(r => r != GreenTarget && !Thunderstruck.Contains(r));
        var altar = new[] { LeapTarget, SpiralTargets[0], SpiralTargets[1], GreenTarget }
            .Where(r => !Thunderstruck.Contains(r)).ToArray();
        AltarTarget = overrides.AltarTarget is { } fire && !Thunderstruck.Contains(fire) ? fire : rng.NextObj(altar);
        if (targets?.Has("p5.wrath") == true)
        {
            LeapTarget = targets.One("p5.wrath", "leap");
            SpiralTargets = [targets.One("p5.wrath", "line1"), targets.One("p5.wrath", "line2")];
            AltarTarget = targets.One("p5.altar");
            GreenTarget = targets.One("p5.wrath", "green");
            LiquidTarget = targets.One("p5.wrath", "liquid");
        }
        if (targets?.Has("p5.thunder") == true) Thunderstruck = targets.Roles("p5.thunder");
    }
}
