using System;
using System.Numerics;
using AnoMech.Core.Game;

namespace AnoMech.Scenarios.Umad;

internal static class ThrummingThunder
{
    private const float HalfWidth = 5f;
    private const float Length = 40f;
    public const float BaseRotation = -MathF.PI / 4f;

    private static readonly Vector2[] Anchors =
    [
        new(24.75f, -3.54f), new(17.68f, -10.61f),
        new(10.61f, -17.68f), new(3.54f, -24.75f)
    ];

    public static int Count => Anchors.Length;
    public static bool IsReal(int index, int offset) => (index + offset) % 2 == 0;

    public static Vector2 Anchor(int index, float orientation) =>
        new(Anchors[index].X * orientation, Anchors[index].Y);

    public static Placement PlacementAt(int index, float orientation)
    {
        var anchor = Anchor(index, orientation);
        return new(new(anchor.X, 0f, anchor.Y), BaseRotation * orientation);
    }

    public static float Clearance(Vector2 position, int offset, float orientation)
    {
        var rotation = BaseRotation * orientation;
        var forward = new Vector2(MathF.Sin(rotation), MathF.Cos(rotation));
        var right = new Vector2(forward.Y, -forward.X);
        var min = float.PositiveInfinity;
        for (var i = 0; i < Count; i++)
        {
            if (!IsReal(i, offset)) continue;
            var relative = position - Anchor(i, orientation);
            var along = Vector2.Dot(relative, forward);
            if (along is < 0f or > Length) continue;
            min = MathF.Min(min, MathF.Abs(Vector2.Dot(relative, right)) - HalfWidth);
        }
        return min;
    }
}
