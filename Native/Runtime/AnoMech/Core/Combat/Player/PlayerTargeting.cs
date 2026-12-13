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
