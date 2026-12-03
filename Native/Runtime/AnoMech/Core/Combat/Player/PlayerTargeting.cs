using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using AnoMech.Core.SimObjects;
using LAction = Lumina.Excel.Sheets.Action;

namespace AnoMech.Core.Combat.Player;

// Who an action hits and from where. Positions are scenario-local; rotations are absolute with
// 0 facing +Z (south) and π/2 facing +X (east).
public static class PlayerTargeting
{
    private const ushort TrueNorth = 1250;

    // The primary target first, then every other enemy inside the action's sheet shape, each
    // counted by its hitbox edge.
    public static List<SimEnemy> Hostile(LAction row, SimCharacter caster, SimEnemy primary, IEnumerable<SimEnemy> enemies)
    {
        var hits = new List<SimEnemy> { primary };
        if (row.EffectRange > 0 && row.CastType is not (0 or 1))
            hits.AddRange(enemies.Where(enemy => !ReferenceEquals(enemy, primary) && SecondaryHit(row.CastType, row.EffectRange,
                row.XAxisModifier, row.Range == 0, caster.Position, caster.Rotation, primary.Position, enemy.Position, enemy.HitboxRadius)));
        return hits;
    }

    internal static bool SecondaryHit(byte castType, byte effectRange, byte width, bool selfCentred,
        Vector3 caster, float rotation, Vector3 primary, Vector3 candidate, float reach)
    {
        var origin = Flat(caster);
        var point = Flat(candidate);
        if (castType is 2 or 5 or 7)
            return Vector2.Distance(selfCentred ? origin : Flat(primary), point) <= effectRange + reach;
        var toward = Flat(primary) - origin;
        var forward = toward.LengthSquared() > 1e-6f ? Vector2.Normalize(toward) : Facing(rotation);
        return castType switch
        {
            3 or 13 => InCone(origin, forward, point, effectRange + reach, MathF.PI / 4),
            4 or 8 or 12 => InRect(origin, forward, point, effectRange + reach, Math.Max((int)width, 1) / 2f + reach),
            _ => false
        };
    }

    public static IEnumerable<SimCharacter> PartyAround(SimWorld world, SimCharacter caster, float radius)
        => world.Party.AllMembers().Where(m => !m.Dead && m.IsActive && Vector2.Distance(Flat(m.Position), Flat(caster.Position)) <= radius);

    // Where the caster and target stood when the request left. Retail judges a positional there:
    // reaching the right side while the request is in flight or the animation plays still misses.
    public readonly record struct Pose(Vector3 Caster, Vector3 Target, float TargetRotation, bool TrueNorth);

    public static Pose PoseOf(SimCharacter caster, SimCharacter target)
        => new(caster.Position, target.Position, target.Rotation, caster.HasStatus(TrueNorth));

    // Whether the caster stood where the positional asks, relative to the target's facing.
    public static bool PositionalHit(Positional wanted, Pose pose)
    {
        if (wanted == Positional.None) return false;
        if (pose.TrueNorth) return true;
        var toCaster = Flat(pose.Caster) - Flat(pose.Target);
        if (toCaster.LengthSquared() < 1e-6f) return false;
        var cos = Vector2.Dot(Vector2.Normalize(toCaster), Facing(pose.TargetRotation));
        // Rear is the back 90°, flank the two side 90° quadrants.
        return wanted == Positional.Rear ? cos <= -MathF.Sqrt(0.5f) : MathF.Abs(cos) < MathF.Sqrt(0.5f);
    }

    private static bool InCone(Vector2 origin, Vector2 forward, Vector2 point, float range, float halfAngle)
    {
        var d = point - origin;
        if (d.Length() > range) return false;
        return d.LengthSquared() < 1e-6f || Vector2.Dot(Vector2.Normalize(d), forward) >= MathF.Cos(halfAngle);
    }

    private static bool InRect(Vector2 origin, Vector2 forward, Vector2 point, float length, float halfWidth)
    {
        var d = point - origin;
        var along = Vector2.Dot(d, forward);
        var across = MathF.Abs(d.X * forward.Y - d.Y * forward.X);
        return along >= 0 && along <= length && across <= halfWidth;
    }

    private static Vector2 Flat(Vector3 v) => new(v.X, v.Z);
    private static Vector2 Facing(float rotation) => new(MathF.Sin(rotation), MathF.Cos(rotation));
}
