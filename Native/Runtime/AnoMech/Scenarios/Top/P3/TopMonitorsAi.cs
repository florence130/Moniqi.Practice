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
                    1 => (new Vector2(safe * 7.4f, -17.6f), safe * MathF.PI / 2),
                    2 => (new Vector2(-11.8f, -8.25f), MathF.PI),
                    _ => (new Vector2(-11.8f, 8.25f), 0),
                };
                var offset = status == StatusId.PlayerMonitorLeft ? MathF.PI / 2 : -MathF.PI / 2;
                result.Add(role, new(point, MathF.IEEERemainder(beam - offset, MathF.Tau), Sign.Bind1 + (loaded - 1)));
            }
            else
            {
                Vector2 point = ++other switch
                {
                    1 => new(safe * 1.25f, -12.5f),
                    2 => new(12.05f, -4.5f),
                    3 => new(18, 4.8f),
                    4 => new(safe * 4.55f, 11.95f),
                    _ => new(safe * 1.15f, 19.1f),
                };
                result.Add(role, new(point, null, Sign.Attack1 + (other - 1)));
            }
        }
        return result;
    }

    public void Run(TopMonitorState state, SimWorld world)
    {
        var ai = new AiManager(world);
        var plan = Fixed(state);
        var spots = new Vector2?[8];
        var approach = new Vector2?[8];
        foreach (var (role, spot) in plan)
        {
            spots[(int)role] = spot.Point;
            approach[(int)role] = spot.Point.Length() > 14 ? Vector2.Normalize(spot.Point) * 14 : spot.Point;
            if (world.Party.Get(role) is { } member) world.Party.TryMarkUnassigned(spot.Mark, member, state);
        }
        ai.Move(.25f, () => AiMove.Create(approach).NaturalOrder(), _ => 5, jitter: 0, arrivalTime: 5, precise: true);
        ai.Move(6.35f, () => AiMove.Create(spots).NaturalOrder(), _ => 8, jitter: 0, arrivalTime: 8, precise: true);
        void Turn(float duration)
        {
            foreach (var (role, spot) in plan)
                if (spot.Facing is { } facing) TopMoogleAi.FaceMonitor(world, role, facing, duration);
        }
        world.Events.Add(TopMonitors.FaceAt, () => Turn(1.4f));
        world.Events.Add(9.95f, () => Turn(.35f));
        ai.Move(10.65f, () => AiMove.All(new(0, 4)), jitter: .25f);
    }
}
