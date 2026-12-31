using System;
using System.Numerics;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Tea;

// Strategy angles start north and turn clockwise. Actor headings start south.
internal static class TeaArena
{
    internal static Vector2 Flat(SimCharacter actor) => new(actor.Position.X, actor.Position.Z);
    internal static Vector3 Xz(Vector2 point) => new(point.X, 0, point.Y);
    internal static Vector2 Clock(float degrees, float radius)
    {
        var radians = degrees * MathF.PI / 180;
        return radius * new Vector2(MathF.Sin(radians), -MathF.Cos(radians));
    }
    internal static Vector2 Rotate(Vector2 point, float degrees) =>
        Vector2.Transform(point, Matrix3x2.CreateRotation(degrees * MathF.PI / 180));
    internal static float Heading(Vector2 from, Vector2 to) => MathF.Atan2(to.X - from.X, to.Y - from.Y);
    internal static bool Within(Vector2 point, Vector2 center, float radius) =>
        Vector2.DistanceSquared(point, center) <= radius * radius;
    internal static bool BehindCover(Vector2 origin, Vector2 point, Vector2 obstacle, float radius)
    {
        var delta = point - origin;
        var length = delta.LengthSquared();
        if (length < .001f) return false;
        var t = Vector2.Dot(obstacle - origin, delta) / length;
        return t is > 0 and < 1 && Within(origin + t * delta, obstacle, radius);
    }
}
