using System;
using System.Numerics;
using AnoMech.Core.Game.Ai;
using static AnoMech.Scenarios.Tea.TeaArena;

namespace AnoMech.Scenarios.Tea.P1LivingLiquid;

internal sealed partial class LivingLiquid
{
    private const float SafeLaneSquared = 2 * 2;

    private Vector2 AfterFeed(int seat) => Time >= FirstWave - WaveLead
        ? WavePosition(seat) : WaitClearOfOrbs(seat, Relative(0, 8), 6);

    private Vector2 WaitClearOfOrbs(int seat, Vector2 point, float seconds, float clearance = 2)
    {
        if (Seat(seat) is not { } member) return point;
        var from = Flat(member);
        var best = from;
        var distance = -1f;
        var required = clearance * clearance;
        Consider(0);
        for (var angle = 5; angle <= 60 && distance < required; angle += 5)
        {
            Consider(-angle);
            if (distance < required) Consider(angle);
        }
        if (Numerical && distance < SafeLaneSquared)
        {
            // A ring can be cut off by the hand on one side and an adjacent doll on the other.
            var axis = Vector2.Normalize(point);
            for (var radius = 9; radius <= 18 && distance < SafeLaneSquared; radius++)
                for (var angle = 0; angle <= 60 && distance < SafeLaneSquared; angle += 5)
                {
                    Consider(angle, axis * radius);
                    if (distance < SafeLaneSquared) Consider(-angle, axis * radius);
                }
        }
        return best;

        void Consider(float angle, Vector2? origin = null)
        {
            var candidate = Rotate(origin ?? point, angle);
            if (!DryPath(from, candidate)) return;
            if (Numerical && Time < 50.9f && !ClearOfDolls(seat, candidate)) return;
            var separation = OrbClearanceSquared(from, candidate, seconds);
            if (separation <= distance) return;
            distance = separation;
            best = candidate;
        }
    }

    private bool DryPath(Vector2 from, Vector2 to)
    {
        foreach (var rage in tornadoes)
            if (ClosestSquared(from - Flat(rage), to - from, 1) <= WaterRadius * WaterRadius) return false;
        return true;
    }

    private bool ClearOfDolls(int seat, Vector2 candidate)
    {
        for (var i = 0; i < dolls.Length; i++)
        {
            if (dolls[i] is not { } doll) continue;
            var start = Flat(doll.Actor);
            if (seat != i + 4)
            {
                if (Within(candidate, start, 8.5f)) return false;
                continue;
            }
            // The doll follows the handler across the chord, not along the ring.
            var path = candidate - start;
            if (ClosestSquared(start - Flat(liquid), path, 1) <= 4 * 4 ||
                hand != null && ClosestSquared(start - Flat(hand), path, 1) <= 3 * 3) return false;
        }
        return true;
    }

    // Compare in each orb's frame of reference. A safe destination can still
    // require running straight through the orb, or be unsafe after arrival.
    private float OrbClearanceSquared(Vector2 from, Vector2 to, float seconds)
    {
        var duration = Vector2.Distance(from, to) / AiManager.SprintSpeed;
        var velocity = duration > 0 ? (to - from) / duration : Vector2.Zero;
        var nearest = float.MaxValue;
        foreach (var orb in orbs)
        {
            var start = Flat(orb.Actor);
            var travel = OrbSpeed * orb.Axis;
            nearest = Math.Min(nearest, ClosestSquared(from - start, velocity - travel, duration));
            if (seconds > duration)
                nearest = Math.Min(nearest, ClosestSquared(to - start - duration * travel, -travel, seconds - duration));
        }
        return nearest;
    }

    private static float ClosestSquared(Vector2 offset, Vector2 velocity, float duration)
    {
        var speedSquared = velocity.LengthSquared();
        if (speedSquared == 0) return offset.LengthSquared();
        var closest = Math.Clamp(-Vector2.Dot(offset, velocity) / speedSquared, 0, duration);
        return (offset + closest * velocity).LengthSquared();
    }
}
