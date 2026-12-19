#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using AnoMech.Core.SimObjects;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private sealed record SaltBurst(Vector3 Position, Dictionary<int, CombatActorToken> Targets);
    private (string Sequence, Vector3 Centre)? saltPlacement;
    private readonly Dictionary<string, SaltBurst> saltBursts = [];
    internal Func<IEnumerable<CombatActorToken>>? FieldEnemies { get; set; }

    private bool SharedSalt => job == "DRK" && (selectedJob90 || UsesLevel100JobRules);
    private (string Origin, double Time)? lastSaltTick;

    private IEnumerable<CombatActorToken> FieldEnemiesAt(Vector3 centre, float radius)
    {
        IEnumerable<CombatActorToken> available = FieldEnemies?.Invoke() ??
            (transport is OwnedWorldCombatTransport owned ? owned.CurrentFieldEnemies() : enemies.Values);
        return available.Distinct().Where(target => transport.TryRead(target, out var enemy, out _) &&
            enemy is { Alive: true, Hostile: true, Targetable: true } &&
            Vector3.Distance(centre, enemy.Position) <= radius + enemy.HitboxRadius).Take(16);
    }

    private SaltBurst CaptureSaltBurst()
    {
        if (saltPlacement is not { } field || !confirmedInputs.Contains(field.Sequence) ||
            !IsInputCurrent(field.Sequence) || Resource("SALTED_EARTH") == 0 ||
            NativeMetadata(CombatJobNativeData.SaltHelperActionId) is not { EffectRange: > 0 } helper) return new(default, []);
        var targets = new Dictionary<int, CombatActorToken>();
        foreach (var target in FieldEnemiesAt(field.Centre, helper.EffectRange).ToArray())
        {
            var index = AssignEnemyNumber(target);
            if (index.HasValue) targets.Add(index.Value, target);
        }
        return new(field.Centre, targets);
    }

    // Salt ticks and Stellar Detonation have no falloff. The model supplies the potency
    // snapshot, while the owned world supplies the occupants at application time.
    private IEnumerable<(JsonElement Entry, CombatActorToken? Victim)> FieldApplications(
        JsonElement entries, bool remap, Vector3 centre, float radius)
    {
        if (!remap)
        {
            foreach (var entry in entries.EnumerateArray()) yield return (entry, null);
            yield break;
        }
        if (entries.GetArrayLength() == 0) yield break;
        foreach (var target in FieldEnemiesAt(centre, radius))
        {
            var template = entries[0];
            if (enemyNumbers.TryGetValue(target, out var slot))
                foreach (var entry in entries.EnumerateArray())
                    if (entry.GetProperty("target").GetInt32() == slot) { template = entry; break; }
            yield return (template, target);
        }
    }
}

public sealed partial class OwnedWorldCombatTransport
{
    internal IEnumerable<CombatActorToken> CurrentFieldEnemies()
    {
        foreach (var enemy in world.Children.OfType<SimEnemy>())
            if (enemy.IsActive && enemy.SpawnConfig.IsHostile && enemy.Targetable && !enemy.Dead &&
                TryBind(enemy, out var token) && token != null) yield return token;
    }
}
