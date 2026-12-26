using System;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Top.P1;

internal sealed class TopP1Ai : IScenarioAi<TopP1State>
{
    public string Name => "莫古力 · 循环程序";

    internal static TopPair Rank(TopPair pair) =>
        TopMoogleAi.Rank(pair.First) < TopMoogleAi.Rank(pair.Second)
            ? pair : new(pair.Second, pair.First);

    internal static void MarkWave(SimWorld world, object owner, TopPair attack, TopPair ignore)
    {
        world.Party.ClearOwnedMarks(owner);
        void Mark(TopPair pair, Sign first, Sign second)
        {
            var ranked = Rank(pair);
            if (world.Party.Get(ranked.First) is { } high) world.Party.TryMarkUnassigned(first, high, owner);
            if (world.Party.Get(ranked.Second) is { } low) world.Party.TryMarkUnassigned(second, low, owner);
        }
        Mark(attack, Sign.Attack1, Sign.Attack2);
        Mark(ignore, Sign.Ignore1, Sign.Ignore2);
    }

    internal static IAiMove Resolve(TopOrdinals ordinals, TopLoopWave wave, bool collect)
    {
        var towers = Rank(ordinals.Pair(wave.TowerNumber));
        var tethers = Rank(ordinals.Pair(wave.TetherNumber));
        var positions = new Vector2?[8];
        var towerSides = new[] { wave.First.Side, wave.Second.Side };
        var tetherSides = Enum.GetValues<TopCardinal>().Except(towerSides).ToArray();
        var highFirst = wave.First.Side < wave.Second.Side;
        positions[(int)towers.First] = (highFirst ? wave.First : wave.Second).Position;
        positions[(int)towers.Second] = (highFirst ? wave.Second : wave.First).Position;
        positions[(int)tethers.First] = TopLoopWave.Point(tetherSides.Min(), collect ? 10.8f : 14.75f);
        positions[(int)tethers.Second] = TopLoopWave.Point(tetherSides.Max(), collect ? 10.8f : 14.75f);
        var side = wave.First.Clockwise ? -1 : 1;
        var nextTowers = Rank(ordinals.Pair((wave.Index + 1) % 4 + 1));
        var nextTethers = Rank(ordinals.Pair((wave.Index + 3) % 4 + 1));
        void Wait(TopPair pair, float degrees)
        {
            var angle = side * degrees * MathF.PI / 180;
            positions[(int)pair.First] = Rotate(TopLoopWave.Point(towerSides.Min(), 12.7f), angle);
            positions[(int)pair.Second] = Rotate(TopLoopWave.Point(towerSides.Max(), 12.7f), angle);
        }
        Wait(nextTowers, 5);
        Wait(nextTethers, 12);
        return AiMove.Create(positions).NaturalOrder();
    }

    private static Vector2 Rotate(Vector2 point, float angle) =>
        Vector2.Transform(point, Matrix3x2.CreateRotation(angle));

    private static Vector2 Position(SimWorld world, PartyRole role) =>
        world.Party.Get(role) is { } member ? new(member.Position.X, member.Position.Z) : default;

    private static float Turn(Vector2 from, Vector2 to) =>
        MathF.IEEERemainder(MathF.Atan2(to.Y, to.X) - MathF.Atan2(from.Y, from.X), MathF.Tau);

    internal static Vector2[] WaitingSpots(Vector2[] from, Vector2[] available)
    {
        var best = new Vector2[from.Length];
        var cost = float.PositiveInfinity;
        void Match(int i, float total)
        {
            if (total >= cost) return;
            if (i == from.Length)
            {
                cost = total;
                available.CopyTo(best, 0);
                return;
            }
            for (var j = i; j < available.Length; j++)
            {
                (available[i], available[j]) = (available[j], available[i]);
                var turn = Turn(from[i], available[i]);
                Match(i + 1, total + turn * turn);
                (available[i], available[j]) = (available[j], available[i]);
            }
        }
        Match(0, 0);
        return best;
    }

    public void Run(TopP1State state, SimWorld world) => Schedule(state, world, new(world));

    private static IAiMove Opening(SimWorld? preparing = null) =>
        AiMove.Create(Enumerable.Range(0, 8).Select(i =>
            preparing == null || preparing.Party.Get(i) is { } member && preparing.Party.IsBotDriven(member)
                ? (Vector2?)Rotate(new(0, 12.7f), (i - 3.5f) * .1f) : null).ToArray()).NaturalOrder();

    internal static void Prepare(SimWorld world, AiManager ai, float remaining) =>
        ai.Move(MathF.Max(2.25f, remaining - 4), () => Opening(world), jitter: 0);

    internal static void Schedule(TopP1State state, SimWorld world, AiManager ai)
    {
        ai.Move(0, () => Opening(), jitter: 0);
        foreach (var wave in state.Waves)
        {
            var collect = Resolve(state.Loop, wave, true);
            var spread = Resolve(state.Loop, wave, false);
            var pair = Rank(state.Loop.Pair(wave.TetherNumber));
            var start = wave.Index == 0 ? wave.ShowAt + .15f : wave.CollectAt - .52f;
            ScheduleOuterPaths(world, ai, start, pair, state.Loop.Pair(wave.TowerNumber), spread);
            if (wave.Index == 0)
            {
                var approach = new Vector2?[8];
                approach[(int)pair.First] = new(-1.5f, 3.8f);
                approach[(int)pair.Second] = new(1.5f, 3.8f);
                ai.Move(start, () => AiMove.Create(approach).NaturalOrder(), jitter: 0, precise: true);
            }
            var expected = new Vector2?[8];
            expected[(int)pair.First] = collect[(int)pair.First];
            expected[(int)pair.Second] = collect[(int)pair.Second];
            var forecast = AiMove.Create(expected).NaturalOrder();
            for (var step = 0; step < 15; ++step)
            {
                var at = wave.CollectAt + .1f + step * .31f;
                IAiMove intercept = forecast;
                world.Events.Add(at, () => intercept = ApproachFreeLines(pair, world, collect));
                ai.Move(at, () => intercept, jitter: 0, precise: true);
            }
            var release = new Vector2?[8];
            release[(int)pair.First] = spread[(int)pair.First];
            release[(int)pair.Second] = spread[(int)pair.Second];
            ai.Move(wave.TowerAt - 3.55f, () => AiMove.Create(release).NaturalOrder(), jitter: 0, precise: true);
        }
        ai.Move(state.Waves[^1].BlasterAt + .4f, () => AiMove.All(new(0, 12.5f)), jitter: .35f);
    }

    private static void ScheduleOuterPaths(SimWorld world, AiManager ai, float start, TopPair pair, TopPair towers, IAiMove spread)
    {
        var paths = new IAiMove?[5];
        var noMove = AiMove.Create().NaturalOrder();
        world.Events.Add(start, () =>
        {
            var points = Enumerable.Range(0, paths.Length).Select(_ => new Vector2?[8]).ToArray();
            var waiting = TopMoogleAi.Priority.Where(role => !pair.Contains(role) && !towers.Contains(role)).ToArray();
            var spots = WaitingSpots(waiting.Select(role => Position(world, role)).ToArray(),
                waiting.Select(role => spread[(int)role]!.Value).ToArray());
            foreach (var role in TopMoogleAi.Priority)
            {
                var index = (int)role;
                if (pair.Contains(role) || spread[index] is not { } destination) continue;
                var from = Position(world, role);
                if (!towers.Contains(role)) destination = spots[Array.IndexOf(waiting, role)];
                var angle = Turn(from, destination);
                var legs = Math.Clamp((int)MathF.Ceiling(MathF.Abs(angle) / (MathF.PI / 5)), 1, paths.Length);
                var firstLeg = paths.Length - legs;
                for (var i = 1; i < legs && from.LengthSquared() > 1; ++i)
                    points[firstLeg + i - 1][index] = Rotate(Vector2.Normalize(from) * 13.4f, angle * i / legs);
                points[^1][index] = destination;
            }
            for (var i = 0; i < paths.Length; ++i) paths[i] = AiMove.Create(points[i]).NaturalOrder();
        });
        for (var i = 0; i < paths.Length; ++i)
        {
            var leg = i;
            ai.Move(start + i * 1.4f, () => paths[leg] ?? noMove, jitter: 0, precise: true);
        }
    }

    private static IAiMove ApproachFreeLines(TopPair pair, SimWorld world, IAiMove collect)
    {
        var positions = new Vector2?[8];
        var holders = world.Children.OfType<SimTether>()
            .Where(t => t.IsActive && t.TetherId == TopConstants.TetherId.PassableTether)
            .Select(t => t.A).OfType<ISimPartyMember>().ToArray();
        var free = holders.Where(holder => !pair.Contains(holder.Role))
            .Select(holder => Position(world, holder.Role)).Select(point => point.Length() > .3f ?
                Vector2.Normalize(point) * MathF.Min(point.Length() * .7f, 3.2f) : point).ToArray();
        var waiting = new[] { pair.First, pair.Second }.Where(role => holders.All(h => h.Role != role)).ToArray();
        foreach (var holder in holders.Where(h => pair.Contains(h.Role)))
            positions[(int)holder.Role] = collect[(int)holder.Role];
        if (waiting.Length == 2 && free.Length == 2)
        {
            var a = Position(world, waiting[0]);
            var b = Position(world, waiting[1]);
            if (Vector2.Distance(a, free[1]) + Vector2.Distance(b, free[0]) <
                Vector2.Distance(a, free[0]) + Vector2.Distance(b, free[1])) Array.Reverse(free);
        }
        for (var i = 0; i < Math.Min(waiting.Length, free.Length); ++i) positions[(int)waiting[i]] = free[i];
        return AiMove.Create(positions).NaturalOrder();
    }
}
