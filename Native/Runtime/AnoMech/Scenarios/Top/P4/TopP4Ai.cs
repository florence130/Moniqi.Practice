using System;
using System.Numerics;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using static AnoMech.Core.Game.Party.PartyRole;

namespace AnoMech.Scenarios.Top.P4;

internal sealed class TopP4Ai : IScenarioAi<TopP4State>
{
    public string Name => "莫古力 · P4 八方向炮";

    private static readonly PartyRole[] West = [MainTank, PhysRangedDps, RegenHealer, MeleeDpsA];
    private static readonly PartyRole[] East = [OffTank, CasterDps, ShieldHealer, MeleeDpsB];

    public void Run(TopP4State state, SimWorld world) => Schedule(state, new(world));

    internal static void Schedule(TopP4State state, AiManager ai)
    {
        for (var i = 0; i < 3; ++i)
        {
            var round = i;
            var at = TopP4.BaitAt(round);
            var depart = round == 0 ? at - 5.5f : TopP4.StackAt(round - 1) + .25f;
            ai.Move(depart, Spread, _ => at - .25f, jitter: 0, arrivalTime: at - .25f, precise: true);
            ai.Move(at + .78f, () => Stack(state.Marked(round), round == 1 ? 9.5f : 14), jitter: 0, precise: true);
        }
        ai.Move(TopP4.Opening + 32.9f, () => AiMove.All(new(0, 9)), jitter: 0, precise: true);
    }

    private static Vector2 Point(float angle, float radius)
    {
        var radians = angle * MathF.PI / 180;
        return new(MathF.Sin(radians) * radius, MathF.Cos(radians) * radius);
    }

    private static IAiMove Spread()
    {
        var spots = new Vector2?[8];
        for (var row = 0; row < 4; ++row)
        {
            var angle = 112.5f - 22.5f * row;
            spots[(int)West[row]] = Point(-angle, 14);
            spots[(int)East[row]] = Point(angle, 14);
        }
        return AiMove.Create(spots).NaturalOrder();
    }

    internal static IAiMove Stack((PartyRole First, PartyRole Second) marked, float radius)
    {
        var spots = new Vector2?[8];
        foreach (var role in West) spots[(int)role] = Point(-19, radius);
        foreach (var role in East) spots[(int)role] = Point(19, radius);
        void Trade(PartyRole[] column, PartyRole oppositeMelee)
        {
            var a = Array.IndexOf(column, marked.First);
            var b = Array.IndexOf(column, marked.Second);
            if (a < 0 || b < 0) return;
            var lower = (int)column[Math.Max(a, b)];
            var other = (int)oppositeMelee;
            (spots[lower], spots[other]) = (spots[other], spots[lower]);
        }
        Trade(West, MeleeDpsB);
        Trade(East, MeleeDpsA);
        return AiMove.Create(spots).NaturalOrder();
    }

    internal static void MarkStacks(SimWorld world, TopP4State state, int round)
    {
        var pair = state.Marked(round);
        var spots = Stack(pair, 1);
        foreach (var role in new[] { pair.First, pair.Second })
            if (spots[(int)role] is { } point && world.Party.Get(role) is { } member)
                world.Party.TryMarkUnassigned(point.X < 0 ? Sign.Bind1 : Sign.Bind2, member, state);
    }
}
