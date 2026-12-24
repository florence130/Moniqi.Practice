using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game.Party;
using static AnoMech.Scenarios.Top.TopConstants;

namespace AnoMech.Scenarios.Top.P1;

internal readonly record struct TopPair(PartyRole First, PartyRole Second)
{
    internal bool Contains(PartyRole role) => First == role || Second == role;
}

internal sealed class TopOrdinals
{
    private readonly PartyRole[] seats;

    internal TopOrdinals(IEnumerable<PartyRole> order)
    {
        seats = order.ToArray();
        if (seats.Length != 8 || seats.Distinct().Count() != 8 || seats.Any(role => !Enum.IsDefined(role)))
            throw new ArgumentException("Each TOP seat must occur exactly once.", nameof(order));
    }

    internal TopPair Pair(int number) => new(seats[2 * number - 2], seats[2 * number - 1]);
    internal int Number(PartyRole role) => Array.IndexOf(seats, role) / 2 + 1;
    internal static ushort Status(int number) => number switch
    {
        1 => StatusId.FirstInLine,
        2 => StatusId.SecondInLine,
        3 => StatusId.ThirdInLine,
        4 => StatusId.FourthInLine,
        _ => throw new ArgumentOutOfRangeException(nameof(number))
    };
}

internal enum TopCardinal { North, East, South, West }

internal readonly record struct TopLoopSite(TopCardinal Side, bool Clockwise)
{
    // The eight 31492 origins are 12y along a cardinal and 3y to either side.
    internal Vector2 Position => TopLoopWave.Point(Side, 12f) +
        TopLoopWave.Point((TopCardinal)(((int)Side + 1) % 4), Clockwise ? 3f : -3f);
}

internal readonly record struct TopLoopWave(int Index, TopLoopSite First, TopLoopSite Second)
{
    internal int TowerNumber => Index + 1;
    internal int TetherNumber => (Index + 2) % 4 + 1;
    // Provisional offsets from combat entry. The practice countdown is outside this clock.
    internal float TowerAt => 29.1f + Index * 9f;
    internal float BlasterAt => TowerAt + .1f;
    internal float ShowAt => TowerAt - 10f;
    internal float CollectAt => TowerAt - 8.1f;

    internal static Vector2 Point(TopCardinal side, float distance) => side switch
    {
        TopCardinal.North => new(0, -distance),
        TopCardinal.East => new(distance, 0),
        TopCardinal.South => new(0, distance),
        TopCardinal.West => new(-distance, 0),
        _ => throw new ArgumentOutOfRangeException(nameof(side))
    };
}

internal sealed class TopP1State
{
    internal TopOrdinals Loop { get; }
    internal TopPair InitialTethers { get; }
    internal IReadOnlyList<TopLoopWave> Waves { get; }
    internal TopOrdinals Missiles { get; }
    internal TopFlamePattern Flames { get; }
    internal IReadOnlyList<PartyRole> CannonTargets { get; }

    internal TopP1State(Rng rng)
    {
        var seats = Enum.GetValues<PartyRole>();
        Loop = new(rng.Shuffle(seats));
        var initial = rng.Shuffle(seats);
        InitialTethers = new(initial[0], initial[1]);
        // A pair is a quarter- or half-turn apart. Shuffle each offset ring first,
        // then interleave the four resulting pairs without repeating a site.
        var pairs = new List<(TopLoopSite First, TopLoopSite Second)>();
        foreach (var clockwise in new[] { false, true })
        {
            var sides = rng.Shuffle(Enum.GetValues<TopCardinal>());
            for (var i = 0; i < 4; i += 2)
                pairs.Add((new(sides[i], clockwise), new(sides[i + 1], clockwise)));
        }
        Waves = Array.AsReadOnly(rng.Shuffle(pairs.ToArray())
            .Select((pair, index) => new TopLoopWave(index, pair.First, pair.Second)).ToArray());
        Missiles = new(rng.Shuffle(seats));
        Flames = new(rng.Next(6), rng.NextSign());
        CannonTargets = rng.Shuffle(seats.Where(role => role is not (PartyRole.MainTank or PartyRole.OffTank)));
    }
}

// Opposite cones leave two safe sectors. The first axis is measured clockwise from north.
internal readonly record struct TopFlamePattern(int Axis, int Turn)
{
    internal const float Step = MathF.PI / 6;
    internal float Angle(int tick) => (Axis + Turn * tick) * Step;
}

internal readonly record struct TopMissileWave(int Index)
{
    internal int MissileNumber => Index + 1;
    internal int CannonNumber => (Index + 2) % 4 + 1;
    internal float HitAt => 17.1f + Index * 6;
    internal float Duration => 12f + Index * 6;
    internal ushort MissileStatus => Index switch
    {
        0 => StatusId.GuidedMissile,
        1 => StatusId.GuidedMissileSecond,
        2 => StatusId.GuidedMissileThird,
        3 => StatusId.GuidedMissileFourth,
        _ => throw new ArgumentOutOfRangeException(nameof(Index))
    };
    internal ushort CannonStatus => Index switch
    {
        0 => StatusId.CondensedWaveCannonFirst,
        1 => StatusId.CondensedWaveCannonSecond,
        2 => StatusId.CondensedWaveCannonThird,
        3 => StatusId.CondensedWaveCannonFourth,
        _ => throw new ArgumentOutOfRangeException(nameof(Index))
    };
}
