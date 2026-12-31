using System;
using System.Collections.Generic;
using System.Linq;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Scenarios.Dsr;

internal sealed class DsrHazardRoutes
{
    internal readonly record struct Route(float Distance, Rules.Vec2 Waypoint);
    private readonly Rules.DsrEncounter encounter;
    private readonly Rules.Hazard[] obstacles;
    private readonly Rules.Vec2 start;
    private readonly Dictionary<(int X, int Z), float> distance = new();
    private readonly Dictionary<(int X, int Z), Rules.Vec2> firstStep = new();
    internal bool Active { get; }

    internal DsrHazardRoutes(Rules.DsrEncounter encounter, Rules.Hazard[] hazards, Rules.Vec2 start)
    {
        this.encounter = encounter; this.start = start;
        obstacles = hazards.Where(h => h.Resolved && h.Shape == Rules.Shape.Circle &&
            h.Label != "净化池" && h.PersistentFrom <= encounter.Time && h.PersistentUntil > encounter.Time).ToArray();
        Active = obstacles.Length > 0 && !obstacles.Any(h => Rules.Vec2.Distance(h.Origin, start) <= h.Radius + .05f);
        if (!Active) return;
        var queue = new PriorityQueue<(int X, int Z), float>();
        for (int x = -20; x <= 20; x += 2)
        for (int z = -20; z <= 20; z += 2)
        {
            var point = new Rules.Vec2(x, z);
            if (Rules.Vec2.Distance(start, point) > 3 || !Clear(start, point)) continue;
            var cost = Rules.Vec2.Distance(start, point);
            distance[(x,z)] = cost; firstStep[(x,z)] = point; queue.Enqueue((x,z), cost);
        }
        while (queue.TryDequeue(out var node, out var cost))
        {
            if (cost > distance[node]) continue;
            var point = new Rules.Vec2(node.X, node.Z);
            for (int dx = -2; dx <= 2; dx += 2)
            for (int dz = -2; dz <= 2; dz += 2)
            {
                if (dx == 0 && dz == 0) continue;
                var next = (X:node.X+dx, Z:node.Z+dz);
                var destination = new Rules.Vec2(next.X, next.Z);
                if (!Clear(point, destination)) continue;
                var candidate = cost + Rules.Vec2.Distance(point, destination);
                if (distance.TryGetValue(next, out var previous) && candidate >= previous) continue;
                distance[next] = candidate;
                firstStep[next] = Rules.Vec2.Distance(start, firstStep[node]) < .1f ? destination : firstStep[node];
                queue.Enqueue(next, candidate);
            }
        }
    }

    internal bool TryGet(Rules.Vec2 destination, out Route route)
    {
        route = new(Rules.Vec2.Distance(start, destination), destination);
        if (!Active) return true;
        if (Clear(start, destination)) return true;
        var best = float.PositiveInfinity;
        var waypoint = start;
        var x0 = (int)MathF.Round(destination.X / 2) * 2;
        var z0 = (int)MathF.Round(destination.Y / 2) * 2;
        for (int dx = -2; dx <= 2; dx += 2)
        for (int dz = -2; dz <= 2; dz += 2)
        {
            var node = (X:x0+dx, Z:z0+dz);
            if (!distance.TryGetValue(node, out var travelled)) continue;
            var point = new Rules.Vec2(node.X, node.Z);
            if (!Clear(point, destination)) continue;
            var cost = travelled + Rules.Vec2.Distance(point, destination);
            if (cost >= best) continue;
            best = cost; waypoint = firstStep[node];
        }
        if (float.IsPositiveInfinity(best)) return false;
        route = new(best, waypoint); return true;
    }

    internal bool Clear(Rules.Vec2 from, Rules.Vec2 to)
    {
        if (encounter.IsSquare ? MathF.Max(MathF.Abs(to.X), MathF.Abs(to.Y)) > encounter.ArenaRadius - 1
            : to.Length > encounter.ArenaRadius - 1) return false;
        var segment = to - from;
        var lengthSquared = Rules.Vec2.Dot(segment, segment);
        foreach (var obstacle in obstacles)
        {
            var t = lengthSquared <= .0001f ? 0 : Math.Clamp(Rules.Vec2.Dot(obstacle.Origin - from, segment) / lengthSquared, 0, 1);
            if (Rules.Vec2.Distance(from + segment * t, obstacle.Origin) <= obstacle.Radius + .05f) return false;
        }
        return true;
    }
}
