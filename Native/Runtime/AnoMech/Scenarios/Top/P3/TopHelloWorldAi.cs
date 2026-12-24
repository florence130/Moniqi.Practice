using System;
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

    public void Run(TopHelloWorldState state, SimWorld world) => Schedule(state, new(world), world.Party);

    internal static bool ReturnsToCenter(TopHelloWorldState state, PartyRole role, float elapsed)
    {
        var round = (int)MathF.Floor((elapsed - FirstBlast) / Interval);
        return round is >= 0 and < 3 && Duty(state, role, round) is Overflow or Synchronization;
    }

    internal static void Schedule(TopHelloWorldState state, AiManager ai, SimParty party)
    {
        void Move(float at, IAiMove move, float? deadline = null) =>
            ai.Move(at, () => move, _ => deadline, jitter: 0, arrivalTime: deadline, precise: true);
        Move(.1f, Turn(state, 0, 0));
        for (var round = 0; round < 4; ++round)
        {
            var index = round;
            var hit = FirstBlast + Interval * round;
            var axis = state.Axes[round] * 45;
            for (var step = 1; step <= 4; ++step)
                Move(hit - 9.65f + (step - 1) * 1.23f, Turn(state, round, step / 4f));
            Move(hit - 4.65f, TowerSpots(state, round), hit - 1.35f);
            if (round == 3)
            {
                Move(hit + .55f, Formation(state, round, (kind, side) =>
                    kind == Remote ? Point(axis + side * 169, 6) : null));
                Move(hit + 4, Formation(state, round, (kind, side) =>
                    kind == Remote ? Point(axis + side * 123, 9) : null));
                continue;
            }
            ai.Move(hit + .94f, () => Collect(state, party, index), jitter: 0, precise: true);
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
