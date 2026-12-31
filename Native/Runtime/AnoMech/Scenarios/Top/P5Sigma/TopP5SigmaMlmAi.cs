using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Scenarios.Top.P5Sigma;

internal sealed class TopP5SigmaMlmAi
{
    private static readonly Sign[] Signs = [
        Sign.Bind1, Sign.Bind2, Sign.Bind3, Sign.Circle,
        Sign.Attack4, Sign.Attack3, Sign.Attack2, Sign.Attack1
    ];
    private readonly TopP5SigmaState state;
    private readonly PartyRole[] queue;
    private readonly PartyRole[] spread;
    private readonly Vector2[] rays;
    private readonly Vector2[] towers;

    internal TopP5SigmaMlmAi(TopP5SigmaState state)
    {
        this.state = state;
        int[] columns = [2, 0, 3, 1];
        queue = columns.SelectMany(column => state.Order.List.Skip(2 * column).Take(2)
            .OrderBy(TopMoogleAi.Rank)).ToArray();
        var skipped = new[] { state.Order[state.FirstMissing], state.Order[state.SecondMissing] };
        var pairs = queue.Chunk(2).ToArray();
        var full = pairs.Where(pair => !pair.Any(skipped.Contains)).ToArray();
        var half = pairs.Where(pair => pair.Any(skipped.Contains))
            .Select(pair => (bait: pair.Single(skipped.Contains), other: pair.Single(role => !skipped.Contains(role)))).ToArray();
        spread = [
            half[1].bait, full[1][1], full[0][1], half[0].other,
            half[1].other, full[1][0], full[0][0], half[0].bait
        ];
        rays = Enumerable.Range(0, 8).Select(index =>
        {
            var angle = state.NewNorthA.RadiansFromNorth + (index + .5f) * MathF.PI / 4;
            return new Vector2(MathF.Sin(angle), -MathF.Cos(angle));
        }).ToArray();
        towers = rays.Select(AdjacentTower).ToArray();
    }

    private Vector2 AdjacentTower(Vector2 ray)
    {
        var far = state.GlitchType == GlitchType.Far;
        var selected = state.Towers.Where(t => t != null)
            .Select(t => (direction: Vector2.Normalize(new Vector2(t!.Position.X, t.Position.Z)), t.MinPlayers))
            .Where(t => MathF.Abs(Vector2.Dot(ray, t.direction) - (far ? .92388f : .70711f)) < .01f)
            .MaxBy(t => t.MinPlayers);
        return selected.direction;
    }

    internal void Schedule(AiManager ai, bool moveParty = true)
    {
        ai.Automarker(22, () => spread.Zip(Signs).ToDictionary(p => p.First, p => p.Second), owner: state);
        if (!moveParty) return;
        ai.Move(14.1f, Lineup, jitter: .1f);
        ai.Move(22.05f, () => Radial(rays, state.GlitchType == GlitchType.Far ? 18.2f : 11.9f, .75f),
            _ => 29.4f, jitter: .06f, arrivalTime: 29.4f, precise: true);
        ai.Move(32, () => Radial(rays, 4), jitter: .1f);
        ai.Move(36, () => Radial(towers, 1.75f), _ => 39.25f, jitter: .03f, arrivalTime: 39.25f, precise: true);
        ai.Move(41.5f, () => Radial(towers, state.GlitchType == GlitchType.Far ? 19f : 17f),
            jitter: .08f, precise: true);
    }

    private IAiMove Lineup() => AiMove.Create(
        new(-4.5f, -17), new(-4.5f, -14), new(-1.5f, -17), new(-1.5f, -14),
        new(1.5f, -17), new(1.5f, -14), new(4.5f, -17), new(4.5f, -14)
    ).Assignments(queue).ApplyPositions(state.NewNorthA.Apply);

    private IAiMove Radial(Vector2[] directions, float radius, float baitOffset = 0) =>
        AiMove.Create(directions.Select((direction, index) =>
            (Vector2?)(direction * (radius + (index is 0 or 7 ? baitOffset : 0)))).ToArray()).Assignments(spread);
}
