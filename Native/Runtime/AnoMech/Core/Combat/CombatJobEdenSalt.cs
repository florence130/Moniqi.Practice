#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace AnoMech.Core.Combat;

public sealed partial class CombatJobModelBridge
{
    private sealed record SaltBurst(Vector3 Position, Dictionary<int, CombatActorToken> Targets);
    private (string Sequence, Vector3 Centre)? saltPlacement;
    private readonly Dictionary<string, SaltBurst> saltBursts = [];
    internal Func<IEnumerable<CombatActorToken>>? EdenFieldEnemies { get; set; }

    private SaltBurst CaptureSaltBurst()
    {
        if (saltPlacement is not { } field || !confirmedInputs.Contains(field.Sequence) ||
            InputContextCurrent?.Invoke(field.Sequence) != true || Resource("SALTED_EARTH") == 0 ||
            metadata(25756) is not { EffectRange: > 0 } helper || EdenFieldEnemies == null) return new(default, []);
        var targets = new Dictionary<int, CombatActorToken>();
        foreach (var target in EdenFieldEnemies().Distinct())
        {
            if (!transport.TryRead(target, out var enemy, out _) || enemy is not { Alive: true, Hostile: true, Targetable: true } ||
                Vector3.Distance(field.Centre, enemy.Position) > helper.EffectRange + enemy.HitboxRadius) continue;
            var index = AssignEnemyNumber(target, recycleInactive: true);
            if (index.HasValue) targets.Add(index.Value, target);
        }
        return new(field.Centre, targets);
    }
}
