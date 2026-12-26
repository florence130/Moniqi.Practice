using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Game.Party;

namespace AnoMech.Scenarios.Dragonsong.P3DiveFromGrace;

public enum JumpKind { High, Forward, Backward }

internal static class MoguJumpPositions
{
    public const float Facing = -MathF.PI / 2;

    public static float Letter(JumpKind? kind, bool arrows, int index) => kind switch
    {
        JumpKind.Forward => 90,
        JumpKind.Backward => 270,
        _ when arrows => 180,
        _ => 90 * (1 + Math.Clamp(index, 0, 2)),
    };

    public static bool SecondLeft(JumpKind? kind, bool first) => kind switch
    {
        JumpKind.Backward => true,
        JumpKind.Forward => false,
        _ => first,
    };
}

// Nidhogg's phase from three FFLogs kills (P3 timeline as logged): Dive from Grace's three jump
// waves with their towers, Geirskogul baits and Gnash/Lash wheels, Drachenlance, the four counted
// towers with the two Soul Tethers, and the closing Drachenlance. Bearings clockwise from north.
public sealed class DragonsongP3DiveFromGraceState
{
    private static readonly int[][] CountedTowerPatterns = [[2, 2, 2, 2], [1, 1, 2, 4], [1, 1, 3, 3], [1, 2, 2, 3]];

    public const float FinalChorusAt = 2.31f;
    // Nidhogg turns targetable with Final Chorus's raidwide, not at P3 0 (three kills: 2.26..2.28).
    public const float NidhoggTargetableAt = 2.27f;
    public const float OrdersAt = 15.49f;
    public const float DirectionsAt = 21.24f;
    public static readonly float[] JumpAt = [30.30f, 40.29f, 51.31f];
    public static readonly float[] TowersAt = [36.90f, 46.87f, 57.89f];
    public static readonly float[] ComboAt = [22.63f, 44.11f];
    public static readonly float[] EyeAt = [30.48f, 51.94f];
    // Each wheel pair: first wheel, second wheel.
    public static readonly float[][] WheelAt = [[33.87f, 36.99f], [55.36f, 58.47f]];
    public const float GeirskogulCast = 4.5f;
    public static float GeirskogulAimAt(int wave) => TowersAt[wave] + 2.62f;
    public const float FirstDrachenlanceAt = 70.57f;
    public const float FourTowersAt = 77.03f;
    public const float TethersAt = 76.98f;
    public const float SoulTetherAt = 84.10f;
    public const float LastGeirskogulAimAt = 79.64f;
    public const float LastDrachenlanceAt = 108.8f;
    // The end, the same in all three kills: Revenge of the Horde begins (10.7s, the P3 enrage), Nidhogg
    // falls two seconds in (112.37 in the first kill) and dissolves, and P4 begins at 124.70.
    public const float RevengeOfTheHordeAt = 110.27f;
    public const float NidhoggFallsAt = 112.37f;
    public const float EndAt = 124.70f;

    public const float JumpTowerOffset = 14f;
    public const float FourTowerRadius = 11.31f;

    public IReadOnlyDictionary<PartyRole, int> Order { get; }
    public IReadOnlyDictionary<PartyRole, JumpKind> Kind { get; }
    private readonly int[] columns = new int[8];
    private readonly bool[] arrows = new bool[4];
    // All four combinations occur in the 64 complete P3 samples. Each bar decides its own pair.
    public bool LashFirst { get; }
    public bool SecondLashFirst { get; }
    // Soakers per intercardinal tower (45, 135, 225, 315).
    public IReadOnlyList<int> FourTowerCounts { get; }
    public float? FirstDrachenlanceBearing { get; }
    internal float FirstDrachenlanceTargetRoll { get; }
    // The drake on this intercardinal tethers instead of casting the last Geirskogul.
    public int TetheringDrake { get; }

    public DragonsongP3DiveFromGraceState(Rng rng, DragonsongP3DiveFromGraceStateOverrides? overrides = null,
        Moniqi.Control.Protocol.DragonsongTargetPlan? targets = null)
    {
        overrides ??= new();
        var forced = overrides.JumpOrder is { Count: 8 };
        var roles = forced ? overrides.JumpOrder!.ToArray() : Enum.GetValues<PartyRole>().OrderBy(_ => rng.Next(int.MaxValue)).ToArray();
        var order = new Dictionary<PartyRole, int>();
        var kind = new Dictionary<PartyRole, JumpKind>();
        var arrowGroups = overrides.ArrowGroups;
        if (arrowGroups is < 1 or > 6) throw new ArgumentOutOfRangeException(nameof(overrides.ArrowGroups));
        if (arrowGroups is null && forced) arrowGroups = (overrides.SecondArrows ?? rng.NextBool()) ? 3 : 1;
        if (arrowGroups is null)
        {
            var supported = Enumerable.Range(1, 6).Where(mask => overrides.SecondArrows is not { } second || ((mask & 2) != 0) == second).ToArray();
            // UNVERIFIED: equal training selection is not the retail pattern probability distribution.
            arrowGroups = supported[rng.Next(supported.Length)];
        }
        var kindsByOrder = Enumerable.Range(1, 3).Select(o =>
        {
            var size = o == 2 ? 2 : 3;
            var group = Enumerable.Repeat(JumpKind.High, size).ToArray();
            if ((arrowGroups.Value & (1 << (o - 1))) != 0)
            {
                group[size - 2] = JumpKind.Forward;
                group[size - 1] = JumpKind.Backward;
            }
            return forced ? group : group.OrderBy(_ => rng.Next(int.MaxValue)).ToArray();
        }).ToArray();
        for (var i = 0; i < 8; i++)
        {
            var o = i < 3 ? 1 : i < 5 ? 2 : 3;
            order[roles[i]] = o;
            kind[roles[i]] = kindsByOrder[o - 1][i - (o == 1 ? 0 : o == 2 ? 3 : 5)];
        }
        Order = order;
        Kind = kind;
        LashFirst = overrides.LashFirst ?? rng.NextBool();
        SecondLashFirst = overrides.SecondLashFirst ?? overrides.LashFirst ?? rng.Fork("p3-second-wheel").NextBool();
        // UNVERIFIED: equal family selection is training coverage, not recovered retail probability.
        FourTowerCounts = overrides.FourTowerCounts ?? CountedTowerPatterns[rng.Next(CountedTowerPatterns.Length)].OrderBy(_ => rng.Next(int.MaxValue)).ToArray();
        FirstDrachenlanceBearing = overrides.DrachenlanceCardinal * 90f;
        if (FirstDrachenlanceBearing == null) FirstDrachenlanceTargetRoll = rng.NextSingle();
        TetheringDrake = overrides.TetheringDrake ?? rng.Next(4);
        if (targets?.Has("p3.order") == true)
            foreach (var role in roles)
            {
                order[role] = targets.Choice("p3.order", (int)role)[0] - '0';
                kind[role] = Enum.Parse<JumpKind>(targets.Choice("p3.arrow", (int)role), ignoreCase: true);
            }
        var next = new int[4];
        foreach (var role in Enum.GetValues<PartyRole>())
        {
            columns[(int)role] = next[order[role]]++;
            arrows[order[role]] |= kind[role] != JumpKind.High;
        }
    }

    internal int Column(PartyRole role) => columns[(int)role];
    public IEnumerable<PartyRole> InOrder(int o) => Order.Where(p => p.Value == o).Select(p => p.Key).OrderBy(r => r);

    public float Letter(PartyRole role)
    {
        var order = Order[role];
        if (order == 2) return 0f;
        return MoguJumpPositions.Letter(Kind[role], arrows[order], Column(role));
    }

    public bool SecondLeft(PartyRole role) => Order[role] == 2 && MoguJumpPositions.SecondLeft(Kind[role], Column(role) == 0);
}
