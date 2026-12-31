using System;
using System.Numerics;

namespace AnoMech.Scenarios.Umad.P4KefkaSays;

internal static class MysterySafeSpots
{
    private const float ConeHalfAngle = MathF.PI / 4f;

    internal static Vector2 Near(MysteryCast mystery) =>
        Search(mystery, 2f, 6f, Vector2.Zero, Clearance, requiredClearance: 1.5f);

    internal static Vector2 Far(MysteryCast mystery) =>
        Search(mystery, 8f, 12f, new(0f, 10f), Clearance);

    internal static Vector2 Thunder(MysteryCast mystery) =>
        Search(mystery, 5f, 5f, new(0f, 5f), LineClearance);

    private static Vector2 Search(MysteryCast mystery, float inner, float outer, Vector2 best,
        Func<Vector2, MysteryCast, float> clearance, float? requiredClearance = null)
    {
        var bestClear = float.NegativeInfinity;
        for (var radius = inner; radius <= outer; radius += 0.5f)
        {
            for (var degrees = 0; degrees < 360; degrees += 2)
            {
                var angle = degrees * MathF.PI / 180f;
                var point = new Vector2(MathF.Sin(angle) * radius, MathF.Cos(angle) * radius);
                var distance = clearance(point, mystery);
                if (distance <= bestClear) continue;
                bestClear = distance;
                best = point;
            }
            if (bestClear >= requiredClearance) break;
        }
        return best;
    }

    internal static float LineClearance(Vector2 point, MysteryCast mystery) =>
        ThrummingThunder.Clearance(point, mystery.LightningOffset, mystery.LightningOrientation);

    private static float Clearance(Vector2 q, MysteryCast mystery)
    {
        var min = LineClearance(q, mystery);
        var r = q.Length();
        var qBearing = MathF.Atan2(q.X, q.Y);

        for (var i = 0; i < 4; i++)
        {
            if ((i + mystery.BlizzardOffset) % 2 != 0) continue;
            var coneBearing = MathF.PI / 2f * i + MathF.PI / 4f;
            var d = AngleDiff(qBearing, coneBearing);
            min = MathF.Min(min, r * MathF.Sin(d - ConeHalfAngle));
        }
        return min;
    }

    private static float AngleDiff(float a, float b)
    {
        var d = MathF.Abs(a - b) % (2f * MathF.PI);
        return d > MathF.PI ? 2f * MathF.PI - d : d;
    }
}
