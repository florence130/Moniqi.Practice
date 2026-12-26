using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Top.P3.BugAssignment;
using static AnoMech.Scenarios.Top.P3.TopHelloWorldState;

namespace AnoMech.Scenarios.Top.P3;

internal sealed class TopHelloWorldAi : IScenarioAi<TopHelloWorldState>
{
    public string Name => "莫古力 · 你好，世界";
    internal static BugAssignment Duty(TopHelloWorldState state, PartyRole role, int round) =>
        (BugAssignment)(((int)state.Opening(role) + round) % 4);

    private const float Ring = 13.63f;
    private const float StackAngle = 156;
    private const float OverflowLane = 12.1f;
    private const float SynchronizationLane = 8.8f;
    private sealed class CarrierTurn(SimCharacter actor, Vector3[] path)
    {
        internal readonly SimCharacter Actor = actor;
        internal readonly long Life = actor.LifeRevision;
        internal readonly Vector3[] Path = path;
        internal int Leg;
    }

    private readonly List<CarrierTurn> turns = new(4);
    private static bool ReverseCarriers(TopHelloWorldState state, int round) =>
        Math.Abs(state.Axes[round] - (round == 0 ? 0 : state.Axes[round - 1])) == 4;

    private static IAiMove Formation(TopHelloWorldState state, int round,
        Func<BugAssignment, int, Vector2?> position)
    {
        var result = new Vector2?[8];
        foreach (var pair in TopMoogleAi.Priority.GroupBy(role => Duty(state, role, round)))
        {
            // When the colors turn by half a circle, exchange the two
            // same-color towers instead of having both carriers run 180°.
            var first = pair.Key is Overflow or Synchronization && ReverseCarriers(state, round) ? 1 : -1;
            result[(int)pair.First()] = position(pair.Key, first);
            result[(int)pair.Last()] = position(pair.Key, -first);
        }
        return AiMove.Create(result).NaturalOrder();
    }

    private static Vector2 Point(float degrees, float radius)
    {
        var angle = degrees * MathF.PI / 180;
        return new Vector2(MathF.Sin(angle), -MathF.Cos(angle)) * radius;
    }

    private static IAiMove Turn(TopHelloWorldState state, int round, float progress)
    {
        var previous = round == 0 ? 0 : state.Axes[round - 1] * 45;
        return Formation(state, round, (kind, side) =>
        {
            if (kind is Local or Remote) return round == 0 && progress == 0 ? Vector2.Zero : null;
            var offset = kind == Overflow ? 45 : StackAngle;
            var from = previous + (ReverseCarriers(state, round) ? -side : side) * offset;
            var to = state.Axes[round] * 45 + side * offset;
            var travel = MathF.IEEERemainder(to - from, 360);
            return Point(from + progress * travel, kind == Overflow ? OverflowLane : SynchronizationLane);
        });
    }

    internal static IAiMove TowerSpots(TopHelloWorldState state, int round) =>
        Formation(state, round, (kind, side) =>
        {
            var axis = state.Axes[round] * 45;
            return kind switch
            {
                Overflow => Point(axis + side * 45, 14.65f),
                Synchronization => Point(axis + side * StackAngle, Ring),
                Remote => Point(axis + side * 169, Ring),
                Local when round == 3 => Point(axis + side * 178, 15),
                _ => Point(axis + side * 75, 14.25f),
            };
        });

    private static IAiMove Collect(TopHelloWorldState state, SimParty party, int round)
    {
        var spots = TowerSpots(state, round);
        return Formation(state, round, (kind, side) =>
        {
            if (kind is not (Local or Remote)) return null;
            var source = kind == Local ? Overflow : Synchronization;
            var pair = TopMoogleAi.Priority.Where(role => Duty(state, role, round) == source);
            var holder = (side < 0) != ReverseCarriers(state, round) ? pair.First() : pair.Last();
            var position = party.Get(holder) is { } actor ? actor.Placement().Position2 : spots[(int)holder]!.Value;
            if (kind == Local) return position;
            // Stop just inside contact on the tether-facing edge. The two
            // blue seats must still be within 10y until both have picked up.
            var approach = Point(state.Axes[round] * 45 + side * 169, Ring) - position;
            return approach.LengthSquared() > 1 ? position + Vector2.Normalize(approach) * 1.1f : position;
        });
    }

    public void Run(TopHelloWorldState state, SimWorld world) => Schedule(state, new(world), world);

    private void ScheduleApproach(TopHelloWorldState state, SimWorld world, AiManager ai, int round, float hit)
    {
        var depart = FirstTowers + Interval * round + .1f;
        var delta = Math.Abs(state.Axes[round] - (round == 0 ? 0 : state.Axes[round - 1]));
        var legs = Math.Min(3, Math.Min(delta, 8 - delta));
        var staging = Turn(state, round, 0);
        var bends = legs <= 1 ? Array.Empty<IAiMove>() :
            Enumerable.Range(1, legs).Select(i => Turn(state, round, (float)i / legs)).ToArray();
        var spots = TowerSpots(state, round);
        var carriers = new Vector2?[8];
        var lines = new Vector2?[8];
        var paths = new Dictionary<PartyRole, Vector3[]>(4);
        var longest = 0f;
        foreach (var role in TopMoogleAi.Priority)
        {
            var slot = (int)role;
            if (Duty(state, role, round) is Local or Remote)
            {
                lines[slot] = spots[slot];
                continue;
            }
            var path = bends.Append(spots).Select(move => move[slot]!.Value)
                .Select(p => new Vector3(p.X, 0, p.Y)).ToArray();
            paths.Add(role, path);
            carriers[slot] = new(path[0].X, path[0].Z);
            var from = staging[slot]!.Value;
            var length = Vector3.Distance(new(from.X, 0, from.Y), path[0]);
            for (var i = 1; i < path.Length; ++i) length += Vector3.Distance(path[i - 1], path[i]);
            longest = Math.Max(longest, length);
        }

        var departCarriers = AiMove.Create(carriers).NaturalOrder();
        var departLines = AiMove.Create(lines).NaturalOrder();
        ai.Move(depart, () => departCarriers, jitter: 0, precise: true);
        world.Events.Add(depart, () =>
        {
            turns.Clear();
            foreach (var (role, path) in paths)
            {
                if (world.Party.Get(role) is not { } member || !member.IsAlive()) continue;
                if (member is SimPlayer) world.Teaching.Point(role, path[^1], world.Events.Elapsed + hit - depart);
                if (path.Length > 1 && world.Party.IsBotDriven(member)) turns.Add(new(member, path));
            }
        });
        var lineStart = Math.Clamp(depart + longest / AiManager.RunSpeed + .35f, hit - 7f, hit - 4.65f);
        ai.Move(lineStart, () => departLines, jitter: 0, precise: true);
        world.Events.Add(hit, turns.Clear);
    }

    internal void AdvanceTurns(SimWorld world)
    {
        for (var i = turns.Count - 1; i >= 0; --i)
        {
            var turn = turns[i];
            var member = turn.Actor;
            var bend = turn.Path[turn.Leg];
            if (!member.IsAlive() || member.LifeRevision != turn.Life || !world.Party.IsBotDriven(member) ||
                member is SimPartyNpc { NavigationEnabled: false } || member.IsForcedMoving ||
                member.MoveDestination is { } destination && destination != bend)
            {
                turns.RemoveAt(i);
                continue;
            }
            if (member.MovementLocked || Vector3.DistanceSquared(member.Position, bend) > 1f) continue;
            var next = turn.Path[++turn.Leg];
            member.MovePreciselyTo(next, AiManager.TravelSpeed(world, member, Vector3.Distance(member.Position, next), false));
            if (turn.Leg == turn.Path.Length - 1) turns.RemoveAt(i);
        }
    }

    internal static bool ReturnsToCenter(TopHelloWorldState state, PartyRole role, float elapsed)
    {
        var round = (int)MathF.Floor((elapsed - FirstBlast) / Interval);
        return round is >= 0 and < 3 && Duty(state, role, round) is Overflow or Synchronization;
    }

    internal void Schedule(TopHelloWorldState state, AiManager ai, SimWorld world)
    {
        turns.Clear();
        void Move(float at, IAiMove move, float? deadline = null) =>
            ai.Move(at, () => move, _ => deadline, jitter: 0, arrivalTime: deadline, precise: true);
        Move(.1f, Turn(state, 0, 0));
        for (var round = 0; round < 4; ++round)
        {
            var index = round;
            var hit = FirstBlast + Interval * round;
            var axis = state.Axes[round] * 45;
            ScheduleApproach(state, world, ai, round, hit);
            if (round == 3)
            {
                Move(hit + .55f, Formation(state, round, (kind, side) =>
                    kind == Remote ? Point(axis + side * 169, 6) : null));
                Move(hit + 4, Formation(state, round, (kind, side) =>
                    kind == Remote ? Point(axis + side * 123, 9) : null));
                continue;
            }
            ai.Move(hit + .94f, () => Collect(state, world.Party, index), jitter: 0, precise: true);
            Move(hit + 2.05f, Formation(state, round, (kind, side) =>
                kind == Remote ? Point(axis + side * 122, 11) : null));
            // Break the close tether off the carrier's radial path. Once
            // the rot explodes the old carrier can run straight through to center.
            Move(hit + 3.35f, Formation(state, round, (kind, side) =>
                kind == Local ? Point(axis + side * 16, 6.5f) : null));
            Move(hit + 10f, Turn(state, round + 1, 0));
        }
        Move(97, AiMove.All(new(0, 4)), CriticalErrorAt + 1);
    }
}
