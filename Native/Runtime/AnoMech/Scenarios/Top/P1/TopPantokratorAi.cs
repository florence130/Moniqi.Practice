using System;
using System.Numerics;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using static AnoMech.Core.Game.Party.PartyRole;

namespace AnoMech.Scenarios.Top.P1;

internal enum TopRoute { StackChasesFire, FireChasesStack }

internal sealed class TopPantokratorAi(TopRoute route) : IScenarioAi<TopP1State>
{
    public string Name => route == TopRoute.StackChasesFire ? "莫古力 · 分摊追火" : "莫古力 · 火追分摊";

    public void Run(TopP1State state, SimWorld world) => Schedule(state, new(world));

    internal void Schedule(TopP1State state, AiManager ai)
    {
        var first = new TopMissileWave(0).HitAt;
        for (var tick = 0; tick < TopPantokrator.FlameCount; ++tick)
        {
            var step = tick - 3;
            var at = first + step * TopPantokrator.Interval;
            var positions = Positions(state, route, step);
            var depart = tick == 0 ? TopPantokrator.FirstFlame + .1f : at - 1.62f;
            var turn = at - ((step % 3) switch { 1 => 1.18f, 2 => 1.55f, _ => 1.75f });
            if (step is >= 0 and < 10 && step % 3 == 0)
            {
                var pair = state.Missiles.Pair(1 + step / 3);
                var leaving = new Vector2?[8];
                var staying = new Vector2?[8];
                foreach (var role in Enum.GetValues<PartyRole>())
                    (pair.Contains(role) ? leaving : staying)[(int)role] = positions[(int)role];
                var away = AiMove.Create(leaving).NaturalOrder();
                var stack = AiMove.Create(staying).NaturalOrder();
                ai.Move(at - 2, () => away, jitter: 0, precise: true);
                ai.Move(turn, () => stack, jitter: 0, precise: true);
            }
            else if (step is > 0 and < 12)
            {
                var returning = state.Missiles.Pair(1 + (step - 1) / 3);
                var cross = new Vector2?[8];
                var rotate = new Vector2?[8];
                foreach (var role in Enum.GetValues<PartyRole>())
                    (returning.Contains(role) ? cross : rotate)[(int)role] = positions[(int)role];
                var returnMove = AiMove.Create(cross).NaturalOrder();
                var groupMove = AiMove.Create(rotate).NaturalOrder();
                ai.Move(depart, () => returnMove, jitter: 0, precise: true);
                ai.Move(turn, () => groupMove, jitter: 0, precise: true);
            }
            else
                ai.Move(depart, () => positions, jitter: 0, precise: true);
        }
        ai.Move(37.4f, CannonPositions, _ => TopPantokrator.FirstCannon - .3f, jitter: 0,
            arrivalTime: TopPantokrator.FirstCannon - .3f, precise: true);
    }

    internal static IAiMove Positions(TopP1State state, TopRoute route, int step)
    {
        var positions = new Vector2?[8];
        var chase = route == TopRoute.StackChasesFire;
        var direction = state.Flames.Turn;
        var sector = state.Flames.Angle(step + 3) - MathF.PI / 2;
        for (var number = 1; number <= 4; ++number)
        {
            var pair = TopP1Ai.Rank(state.Missiles.Pair(number));
            var (radius, angle) = (step - (number - 1) * 3, chase) switch
            {
                (0, true) => (17.5f, -9f),
                (1, true) => (4f, -6f),
                (0, false) => (6.5f, 24f),
                (1, false) => (14.5f, -29f),
                (_, true) => (11.8f, 24f),
                (_, false) => (12.25f, -24f)
            };
            var point = Point(sector + direction * angle * MathF.PI / 180, radius);
            positions[(int)pair.First] = point;
            positions[(int)pair.Second] = -point;
        }
        return AiMove.Create(positions).NaturalOrder();
    }

    internal static IAiMove CannonPositions()
    {
        var positions = new Vector2?[8];
        positions[(int)MainTank] = Point(-45 * MathF.PI / 180, 14);
        positions[(int)OffTank] = Point(40 * MathF.PI / 180, 14);
        PartyRole[] arc = [PhysRangedDps, RegenHealer, MeleeDpsA, MeleeDpsB, ShieldHealer, CasterDps];
        for (var i = 0; i < arc.Length; ++i)
            positions[(int)arc[i]] = Point((-115 - i * 26) * MathF.PI / 180, 10);
        return AiMove.Create(positions).NaturalOrder();
    }

    private static Vector2 Point(float angle, float radius) => new(radius * MathF.Sin(angle), -radius * MathF.Cos(angle));
}
