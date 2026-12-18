using System;

namespace AnoMech.Core.Native.Interfaces;

// Times are relative to the movement entry, not the beginning of the action.
internal readonly record struct MovementKey(float Frame, float Fraction);
internal sealed record MovementTrack(int Start, int Length, MovementKey[] Keys)
{
    // Keep measured keys and plateaus exact. Retail interpolation between keys isn't verified.
    public float Progress(float t)
    {
        var frame = t * Length;
        if (frame <= Keys[0].Frame) return 0;
        for (var i = 1; i < Keys.Length; i++)
        {
            var right = Keys[i];
            if (frame > right.Frame) continue;
            var left = Keys[i - 1];
            var u = (frame - left.Frame) / (right.Frame - left.Frame);
            return float.Lerp(left.Fraction, right.Fraction, u);
        }
        return 1;
    }
}
