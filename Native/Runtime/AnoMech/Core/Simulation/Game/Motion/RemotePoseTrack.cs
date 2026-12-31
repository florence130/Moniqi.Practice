using System;
using System.Collections.Generic;
using System.Numerics;

namespace AnoMech.Core.Game.Motion;

// Display time runs on sender deltas. Machine clocks need no common origin. The
// encounter always reads the last accepted pose, never this presentation cursor.
internal sealed class RemotePoseTrack
{
    private readonly record struct Sample(double At, Vector3 Position, Vector3 Velocity);
    private readonly Queue<Sample> samples = new(32);
    private Sample previous;
    private Sample latest;
    private double cursor;
    private long lastStamp;
    private float age;
    private bool seeded;
    internal const float MaximumPrediction = .12f;
    internal const float DisplayDelay = .075f;
    internal const float SnapDistance = 15f;

    internal Vector3 Velocity => age < MaximumPrediction ? latest.Velocity : default;

    internal void Clear()
    {
        samples.Clear();
        previous = latest = default;
        seeded = false;
        lastStamp = 0;
        age = 0;
    }

    internal void Push(Vector3 position, Vector3 velocity, long stamp)
    {
        // Repeated poses while another seat is moving must not extend a stale run.
        if (seeded && position == latest.Position && velocity == latest.Velocity) return;
        var interval = stamp > 0 && lastStamp > 0 && stamp > lastStamp
            ? Math.Min(2d, (stamp - lastStamp) / 1000d) : age;
        lastStamp = stamp;
        if (!seeded || interval > .5 || age > .5f || Vector3.DistanceSquared(latest.Position, position) > SnapDistance * SnapDistance)
        {
            samples.Clear();
            previous = latest = new(0, position, velocity);
            cursor = -DisplayDelay;
            seeded = true;
        }
        else
        {
            latest = new(latest.At + interval, position, velocity);
            if (samples.Count == 32) previous = samples.Dequeue();
            samples.Enqueue(latest);
            // Do not replay a queue of old frames after a hitch or reconnect.
            cursor = Math.Max(cursor, latest.At - 2 * DisplayDelay);
        }
        age = 0;
    }

    internal Vector3 Advance(float seconds, float lead)
    {
        age += seconds;
        var drift = latest.At - cursor - DisplayDelay;
        cursor = Math.Min(latest.At + MaximumPrediction,
            cursor + seconds * Math.Clamp(1 + drift * 2, .9, 1.15));
        var at = Math.Min(cursor + lead, latest.At + MaximumPrediction);
        while (samples.TryPeek(out var sample) && sample.At <= at) previous = samples.Dequeue();
        if (samples.TryPeek(out var next) && next.At > previous.At)
            return Vector3.Lerp(previous.Position, next.Position, (float)Math.Clamp((at - previous.At) / (next.At - previous.At), 0, 1));
        var speed = latest.Velocity;
        if (speed.LengthSquared() > 100) speed = default;
        return latest.Position + speed * (float)Math.Clamp(at - latest.At, 0, MaximumPrediction);
    }
}
