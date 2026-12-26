using System;
using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using static AnoMech.Scenarios.Top.TopConstants;

namespace AnoMech.Scenarios.Top.P3;

internal sealed class TopMonitorsAi : IScenarioAi<TopMonitorState>
{
    public string Name => "莫古力 · 固定小电视";
    internal readonly record struct Spot(Vector2 Point, float? Facing, Sign Mark);

    internal static IReadOnlyDictionary<PartyRole, Spot> Fixed(TopMonitorState state)
    {
        var result = new Dictionary<PartyRole, Spot>();
        var safe = state.Left ? 1 : -1;
        var loaded = 0;
        var other = 0;
        foreach (var role in TopMoogleAi.Priority)
        {
            if (state.Loading.TryGetValue(role, out var status))
            {
                // Holders two and three always take the west. Their beams
                // look north and south respectively. Only the first follows safe.
                (Vector2 point, float beam) = ++loaded switch
                {
                    1 => (new Vector2(safe * 5.6f, -17.8f), safe * MathF.PI / 2),
                    2 => (new Vector2(-15.5f, -6.2f), MathF.PI),
                    _ => (new Vector2(-15.5f, 6.2f), 0),
                };
                var offset = status == StatusId.PlayerMonitorLeft ? MathF.PI / 2 : -MathF.PI / 2;
                result.Add(role, new(point, MathF.IEEERemainder(beam - offset, MathF.Tau), Sign.Bind1 + (loaded - 1)));
            }
            else
            {
                Vector2 point = ++other switch
                {
                    1 => new(safe * 1.3f, -9.3f),
                    2 => new(9.3f, 0),
                    3 => new(18.5f, 0),
                    4 => new(safe * 1.3f, 9.3f),
                    _ => new(safe * 1.3f, 18.4f),
                };
                result.Add(role, new(point, null, Sign.Attack1 + (other - 1)));
            }
        }
        return result;
    }

    public void Run(TopMonitorState state, SimWorld world) => Schedule(state, world, true);

    internal void Schedule(TopMonitorState state, SimWorld world, bool moveParty)
    {
        var ai = new AiManager(world);
        var plan = Fixed(state);
        string Instruction(PartyRole role)
        {
            var spot = plan[role];
            if (spot.Facing is not { } facing)
                return $"攻击{spot.Mark - Sign.Attack1 + 1}，到标记位分散，保持到判定。";
            var face = MathF.Cos(facing) > .5f ? "南" : MathF.Cos(facing) < -.5f ? "北" : facing > 0 ? "东" : "西";
            var beam = spot.Mark == Sign.Bind1 ? state.Left ? "东" : "西" : spot.Mark == Sign.Bind2 ? "北" : "南";
            var side = state.Loading[role] == StatusId.PlayerMonitorLeft ? "左" : "右";
            return $"止步{spot.Mark - Sign.Bind1 + 1}，{side}电视，人物面朝{face}，屏幕向{beam}。";
        }
        world.Teaching.Explain(.1f, TopMonitors.FireAt - .1f, "探测式波动炮",
            state.Left ? "首领左屏，按固定站位引导。" : "首领右屏，按固定站位引导。", Instruction,
            role => new Vector3(plan[role].Point.X, 0, plan[role].Point.Y));
        var spots = new Vector2?[8];
        var approach = new Vector2?[8];
        foreach (var (role, spot) in plan)
        {
            spots[(int)role] = spot.Point;
            approach[(int)role] = spot.Point.Length() > 14 ? Vector2.Normalize(spot.Point) * 14 : spot.Point;
            if (world.Party.Get(role) is { } member) world.Party.TryMarkUnassigned(spot.Mark, member, state);
        }
        if (!moveParty) return;
        ai.Move(.25f, () => AiMove.Create(approach).NaturalOrder(), _ => 5, jitter: 0, arrivalTime: 5, precise: true);
        ai.Move(6.35f, () => AiMove.Create(spots).NaturalOrder(), _ => 8, jitter: 0, arrivalTime: 8, precise: true);
        void Turn(float duration)
        {
            foreach (var (role, spot) in plan)
                if (spot.Facing is { } facing) TopMoogleAi.FaceMonitor(world, role, facing, duration);
        }
        world.Events.Add(TopMonitors.FaceAt, () => Turn(1.4f));
        world.Events.Add(TopMonitors.FireAt, () => Turn(.25f));
        ai.Move(10.65f, () => AiMove.All(new(0, 4)), jitter: .25f);
    }
}
