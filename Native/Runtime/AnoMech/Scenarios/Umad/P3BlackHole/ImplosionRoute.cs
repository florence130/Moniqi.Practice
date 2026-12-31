using System.Numerics;
using AnoMech.Core.Game.Ai;
using static AnoMech.Scenarios.Umad.P3BlackHole.BlackHoleArena;

namespace AnoMech.Scenarios.Umad.P3BlackHole;

// Both waves use Chaos's first snapshot. For each diagonal and radius, score its
// clearance only once, then compare against each seat's next Slap destination.
internal sealed class ImplosionRoute
{
    private const float BorderInset = 1f;
    private const float MinChaosDistance = 4f;
    private const float ConeLean = 0.18f;
    private const float SlapRadius = 13f;
    private const float SlapClearance = 1.5f;
    private readonly Vector2?[] first = new Vector2?[8];
    private readonly Vector2?[] second = new Vector2?[8];

    private ImplosionRoute(Vector2 center)
    {
        Array.Fill(first, center);
        Array.Fill(second, center);
    }

    internal IAiMove ForWave(int wave) => AiMove.Create(wave == 0 ? first : second).NaturalOrder();

    internal static ImplosionRoute Find(Vector2 center, float axis, IAiMove goals, Vector2[] slapCentres)
    {
        var route = new ImplosionRoute(center);
        Span<float> costs = stackalloc float[8];
        costs.Fill(float.MaxValue);
        for (var k = 0; k < 4; k++)
        {
            var diagonal = Diagonal(axis, k);
            var max = MathF.Min(RayToArenaBorder(center, RotateVec(diagonal, ConeLean)),
                RayToArenaBorder(center, RotateVec(diagonal, -ConeLean))) - BorderInset;
            var firstDirection = LeanAway(diagonal, axis);
            var secondDirection = LeanAway(diagonal, axis + MathF.PI / 2f);
            for (var radius = MinChaosDistance; radius <= max; radius += 0.25f)
            {
                var a = center + firstDirection * radius;
                var b = center + secondDirection * radius;
                var clearance = MathF.Min(Clearance(a, slapCentres), Clearance(b, slapCentres));
                route.Consider(a, b, MathF.Max(0f, -clearance) * 100f, goals, costs);
            }
        }
        return route;
    }

    private void Consider(Vector2 a, Vector2 b, float penalty, IAiMove goals, Span<float> costs)
    {
        for (var i = 0; i < costs.Length; i++)
        {
            var cost = Vector2.Distance(b, goals[i] ?? Vector2.Zero) + penalty;
            if (!(cost < costs[i])) continue;
            costs[i] = cost;
            first[i] = a;
            second[i] = b;
        }
    }

    private static float Clearance(Vector2 spot, Vector2[] centers)
    {
        var distance = float.MaxValue;
        foreach (var center in centers)
            distance = MathF.Min(distance, Vector2.Distance(spot, center));
        return distance - SlapRadius - SlapClearance;
    }

    private static Vector2 Diagonal(float baseAxis, int k)
    {
        var theta = baseAxis + MathF.PI / 4f + k * (MathF.PI / 2f);
        return new Vector2(MathF.Sin(theta), MathF.Cos(theta));
    }

    private static Vector2 LeanAway(Vector2 dir, float coneAxisAngle)
    {
        var coneAxis = new Vector2(MathF.Sin(coneAxisAngle), MathF.Cos(coneAxisAngle));
        var perp = RotateVec(coneAxis, MathF.PI / 2f);
        if (Vector2.Dot(perp, dir) < 0f) perp = -perp;
        var lean = MathF.Sign(dir.X * perp.Y - dir.Y * perp.X) * ConeLean;
        return RotateVec(dir, lean);
    }

    private static float RayToArenaBorder(Vector2 from, Vector2 dir)
    {
        var proj = Vector2.Dot(from, dir);
        return -proj + MathF.Sqrt(proj * proj + ArenaRadius * ArenaRadius - from.LengthSquared());
    }
}
