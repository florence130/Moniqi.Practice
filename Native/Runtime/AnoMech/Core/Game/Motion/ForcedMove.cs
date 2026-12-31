using System;
using System.Numerics;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Game.Motion;

// A move the mechanic makes, whatever the character wants. Says what happens, never which packet
// shows it: each CharacterMotion picks the delivery retail uses for its kind of character.
internal abstract record ForcedMove
{
    // Retain the originating mechanic's decision when a room forwards the move
    // to its owner. Protection can differ between the host and that owner.
    internal bool KeepInPractice { get; init; }

    // Away from `From`, by a Knockback sheet row an ActionEffect carried. The client applies it to
    // its own player itself, except for a row the server sends as the push packet.
    public sealed record Knockback(Vector3 From, KnockbackRow Row) : ForcedMove;

    public sealed record Attract(Vector3 To, float Speed) : ForcedMove;
    public sealed record March(Vector3 To, float DurationSeconds) : ForcedMove;

    // A scripted push, which no Knockback row describes: the server sends it as the push packet.
    // Along a world heading (Placement.Rotation convention)...
    public sealed record Push(float Heading, float Distance, float DurationSeconds) : ForcedMove;

    // ...or away from a point.
    public sealed record PushAway(Vector3 From, float Distance, float DurationSeconds) : ForcedMove
    {
        internal Push Along(float heading) => new(heading, Distance, DurationSeconds) { KeepInPractice = KeepInPractice };
    }

    // The server carry (ActorControl 0xF1), UMAD P1's arrows.
    public sealed record Carry(Vector3 To, ushort? Timeline = null) : ForcedMove;

    // The icefloor slide (ActorControl 0xDF), FRU P2 Frost Armor.
    public sealed record IceSlide(Vector3 To, float DurationSeconds) : ForcedMove;

    public sealed record Teleport(Placement To) : ForcedMove;

    public sealed record Skill(Placement To, uint Action) : ForcedMove
    {
        // Known CN windows for missing files and headless sessions without an installed client.
        // 30 Hz remains an unverified conversion from timeline units to simulation seconds.
        private const float FramesPerSecond = 30f;
        internal static (int Start, int Length) Frames(uint action) => action switch
        {
            94 or 96 or 7515 => (0, 21),
            112 => (3, 18),
            155 or 7419 or 37008 => (0, 20),
            2262 => (11, 10),
            7386 or 34646 or 36926 or 36934 or 36951 => (0, 15),
            7492 => (0, 9),
            7493 => (4, 17),
            7506 => (0, 12),
            16010 => (0, 17),
            16461 => (0, 16),
            16480 => (11, 22),
            24295 => (4, 13),
            24401 or 24402 or 24403 => (5, 16),
            25753 => (0, 31),
            25762 => (5, 9),
            25777 => (6, 9),
            25835 => (5, 13),
            34684 => (2, 19),
            // CN 2026.11.25 PvP AnimationEnd C117/C177 start and length.
            29065 => (0, 16),
            29079 => (0, 15),
            29084 => (0, 31),
            29092 => (3, 12),
            29123 => (5, 8),
            29229 => (0, 11),
            29261 => (4, 13),
            29399 => (3, 18),
            29430 => (0, 17),
            29484 => (5, 9),
            29485 => (3, 5),
            29493 => (0, 15),
            29494 => (0, 21),
            29510 => (6, 9),
            29513 => (11, 10),
            29515 => (0, 60),
            29532 => (0, 10),
            29537 => (36, 4),
            29550 => (5, 16),
            29551 => (5, 16),
            29660 => (0, 20),
            29667 => (5, 13),
            29699 => (0, 12),
            29700 => (0, 21),
            29707 => (10, 2),
            39184 => (0, 15),
            39190 => (7, 4),
            39210 => (2, 19),
            41506 => (0, 15),
            41507 => (0, 15),
            41595 => (0, 16),
            _ => default,
        };

        internal Trajectory Travel(Vector3 from)
        {
            var (start, length) = Frames(Action);
            if (length <= 0) throw new ArgumentOutOfRangeException(nameof(Action));
            if (Natives.Data.Movement(Action) is { } track)
                return new(from, To.Position, track.Start / FramesPerSecond, track.Length / FramesPerSecond, track.Progress);
            return new(from, To.Position, start / FramesPerSecond, length / FramesPerSecond, static t => t);
        }
    }

    // Confusion's chase; a null target hands control back. Re-issued as the target changes, so a
    // motion keeps it as a standing order rather than a one-shot move.
    public sealed record Follow(SimCharacter? Target, float Speed) : ForcedMove;
}

// Where a forced move has the character at each moment, for motions that simulate it.
internal sealed class Trajectory(Vector3 start, Vector3 end, float delay, float duration, Func<float, float> ease)
{
    // The retail knockback and the scripted push both decelerate from about twice their average
    // speed.
    public static float EaseOutQuad(float t) => 1f - (1f - t) * (1f - t);

    // The carry stands still for a moment, then settles in sharply.
    public static float EaseOutCubic(float t) => 1f - (1f - t) * (1f - t) * (1f - t);

    private const float CarryStartDelay = 0.2f;
    private const float CarrySettledSeconds = 0.9f;

    public static Trajectory Slide(Vector3 start, Vector3 end, float duration)
        => new(start, end, 0f, duration, EaseOutQuad);

    public static Trajectory Walk(Vector3 start, Vector3 end, float duration)
        => new(start, end, 0f, duration, static t => t);

    public static Trajectory Carry(Vector3 start, Vector3 end)
        => new(start, end, CarryStartDelay, CarrySettledSeconds - CarryStartDelay, EaseOutCubic);

    private float elapsed;

    public Vector3 End => end;
    public bool Done => elapsed >= delay + duration;

    public void Advance(float deltaSeconds) => elapsed += deltaSeconds;

    public Vector3 Position => At(elapsed);

    // `seconds` past the current moment.
    public Vector3 Ahead(float seconds) => At(elapsed + seconds);

    private Vector3 At(float time)
    {
        var t = duration > 0f ? Math.Clamp((time - delay) / duration, 0f, 1f) : time >= delay ? 1f : 0f;
        return Vector3.Lerp(start, end, ease(t));
    }
}
