using System;
using System.Collections.Generic;
using System.Numerics;
using System.Text.Json;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

internal static class CombatAttackTarget
{
    internal static bool IsOffensive(CombatJobModelAction action, CombatJobActionMetadata metadata) =>
        action.DamagePotency > 0 || HasDamagingOverTime(action.OverTime) ||
        metadata.CanTargetHostile && !metadata.CanTargetSelf && !metadata.CanTargetParty && !metadata.CanTargetAlly;

    internal static bool HasDamagingOverTime(JsonElement effects)
    {
        if (effects.ValueKind != JsonValueKind.Array) return false;
        foreach (var effect in effects.EnumerateArray())
            if (!effect.GetProperty("healing").GetBoolean()) return true;
        return false;
    }

    internal static bool CanSubmit(CombatJobModelAction action, CombatJobActionMetadata? metadata,
        Vector3 source, float sourceRadius, Vector3 target, float targetRadius, bool moving)
    {
        if (metadata == null || !float.IsFinite(action.CastSeconds) || action.CastSeconds < 0 ||
            moving && action.CastSeconds > 0) return false;
        if (!IsOffensive(action, metadata)) return metadata.CanTargetSelf;
        var range = metadata is { Range: 0, CanTargetSelf: true, CastType: 2, EffectRange: > 0 }
            ? metadata.EffectRange + targetRadius : metadata.EffectiveRange + sourceRadius + targetRadius;
        return float.IsFinite(range) && range >= 0 && Vector3.Distance(source, target) <= range;
    }

    internal static bool Available(SimEnemy enemy) => enemy.IsAlive() && enemy.Targetable &&
        enemy.SpawnConfig.IsHostile && enemy.Proxy is { Exists: true } && enemy.Health > enemy.HealthFloor;

    // Candidates belong to the current encounter and are ordered by its target preference.
    internal static SimEnemy? FirstReachable(SimCharacter source, IReadOnlyList<SimEnemy> candidates,
        float range, SimEnemy? preferred = null)
    {
        SimEnemy? first = null;
        for (int i = 0; i < candidates.Count; i++)
        {
            var enemy = candidates[i];
            if (!Available(enemy) || !InRange(source, enemy, range)) continue;
            if (preferred == null || ReferenceEquals(enemy, preferred)) return enemy;
            first ??= enemy;
        }
        return first;
    }

    internal static SimEnemy? AimAtBoth(SimCharacter source, IReadOnlyList<SimEnemy> enemies, SimEnemy? preferred,
        CombatJobActionMetadata row, byte width, Func<SimEnemy, bool> admits)
    {
        var first = FirstReachable(source, enemies, row.EffectiveRange, preferred);
        if (first == null || enemies.Count != 2 || row.CastType is not (3 or 4 or 8 or 12 or 13) || row.EffectRange == 0) return first;
        var other = ReferenceEquals(first, enemies[0]) ? enemies[1] : enemies[0];
        if (!Available(other) || !admits(first) || !admits(other) || !InRange(source, other, row.EffectiveRange)) return first;
        bool Hits(SimEnemy primary, SimEnemy secondary) => Player.PlayerTargeting.SecondaryHit(row.CastType, row.EffectRange, width,
            false, source.Position, source.Rotation, primary.Position, secondary.Position, secondary.HitboxRadius);
        return !Hits(first, other) && Hits(other, first) ? other : first;
    }

    // A combo can continue on a different original. An unknown lifetime leaves that option open.
    internal static double? LongestObservedLifetime(IReadOnlyList<SimEnemy> candidates, DamageEventContext context, double now)
    {
        double? longest = null;
        bool unknown = false;
        foreach (var enemy in candidates)
        {
            if (!Available(enemy)) continue;
            if (enemy.EstimatedTargetableSeconds(context, now) is { } seconds) longest = Math.Max(longest ?? 0, seconds);
            else unknown = true;
        }
        return unknown ? null : longest;
    }

    internal static bool InRange(SimCharacter source, SimCharacter target, float range) =>
        Vector3.Distance(source.Position, target.Position) <= range + source.HitboxRadius + target.HitboxRadius;
}
