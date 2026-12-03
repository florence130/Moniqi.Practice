using System;
using System.Numerics;

namespace AnoMech.Core.Native.Interfaces;

internal static class BoundedSteering
{
    internal static Vector2 Approach(Vector2 position, Vector2 target, float tolerance, float maximumSpeed, float frameSeconds)
    {
        var offset = target - position;
        var distance = offset.Length();
        if (!float.IsFinite(distance) || distance <= tolerance || !float.IsFinite(frameSeconds) || frameSeconds <= 0 || maximumSpeed <= 0)
            return Vector2.Zero;
        var strength = MathF.Min(1f, (distance - tolerance * .5f) / (maximumSpeed * frameSeconds));
        return offset * (strength / distance);
    }
}
