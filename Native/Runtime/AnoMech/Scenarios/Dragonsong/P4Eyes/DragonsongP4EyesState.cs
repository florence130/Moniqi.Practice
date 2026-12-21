using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game.Party;

namespace AnoMech.Scenarios.Dragonsong.P4Eyes;

// The eyes from three FFLogs kills (P4 timeline as logged, cactbot phase 4): Resentment, Hatebound's
// random four red (Clawbound, tethered to the red left eye) and four blue (Fangbound, to the blue
// right eye), two yellow orbs for two reds each and four blue orbs for one red each, red and blue
// swapping on contact (both Bound and Determined for 3s), four Mirage Dives on two reds each
// (Piercing Resistance Down for 13s), and Steep in Rage. Bearings clockwise from north.
public sealed class DragonsongP4EyesState
{
    public const float TargetableAt = 2.9f;
    public const float ResentmentAt = 10.23f;
    public const float HateboundAt = 18.63f;
    public const float ColorsAt = 19.39f;
    // Orbs appear with the colours; yellow grows every 3s (poppable after two growths, bursts at 9s),
    // blue every 6s (poppable after two, bursts at 18s).
    public const float YellowReadyAt = ColorsAt + 6f;
    public const float YellowBurstAt = ColorsAt + 9f;
    public const float BlueReadyAt = ColorsAt + 12f;
    public const float BlueBurstAt = ColorsAt + 18f;
    public const float MirageDiveAt = 44.73f;
    public static readonly float[] DiveAt = [45.53f, 50.65f, 55.79f, 60.92f];
    public const float ColorsEndAt = 67.93f;
    public const float SteepInRageAt = 70.71f;
    public const float SwapLockout = 3f;

    // Eyes 10y west (blue, right eye) and east (red, left eye) of the centre; orbs as logged.
    public const float EyeOffset = 10f;
    public static readonly float[] YellowOrbX = [-17f, 17f];
    public static readonly (float X, float Z)[] BlueOrbs = [(-10f, -7f), (10f, -7f), (-10f, 7f), (10f, 7f)];

    internal HashSet<float> PoppedYellowOrbs { get; } = [];
    internal HashSet<(float X, float Z)> PoppedBlueOrbs { get; } = [];

    public IReadOnlySet<PartyRole> InitialRed { get; }
    // For each dive, which two of the reds (in party order) the drakes pick.
    public IReadOnlyList<(int A, int B)> DivePicks { get; }

    // Filled as the fight runs: the two dived on each wave.
    internal List<(PartyRole Role, Vector3 Position)>[] Dived { get; } = [[], [], [], []];

    public DragonsongP4EyesState(Rng rng, DragonsongP4EyesStateOverrides? overrides = null,
        Moniqi.Control.Protocol.DragonsongTargetPlan? targets = null)
    {
        overrides ??= new();
        InitialRed = (overrides.InitialRed is { Count: 4 } red ? red : Enum.GetValues<PartyRole>().OrderBy(_ => rng.Next(int.MaxValue)).Take(4)).ToHashSet();
        if (targets?.Has("p4.color") == true) InitialRed = targets.Roles("p4.color", "red").ToHashSet();
        DivePicks = overrides.DivePicks ?? Enumerable.Range(0, 4).Select(_ =>
        {
            var a = rng.Next(4);
            var b = (a + 1 + rng.Next(3)) % 4;
            return (a, b);
        }).ToArray();
    }
}
