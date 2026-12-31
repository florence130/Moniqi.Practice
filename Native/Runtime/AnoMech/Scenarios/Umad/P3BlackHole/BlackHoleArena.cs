using System.Numerics;
using AnoMech.Core.Game.Ai;

namespace AnoMech.Scenarios.Umad.P3BlackHole;

internal static class BlackHoleArena
{
    internal const float ArenaRadius = 20f;

    internal static IAiMove StackCentre() => AiMove.All(Vector2.Zero);

    internal static Vector2 RotateVec(Vector2 v, float radians)
    {
        var cos = MathF.Cos(radians);
        var sin = MathF.Sin(radians);
        return new Vector2(v.X * cos - v.Y * sin, v.X * sin + v.Y * cos);
    }
}
