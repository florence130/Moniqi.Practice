using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Dragonsong;

public sealed partial class DragonsongFight
{
    private readonly List<CombatEncounterTargetGrant> encounterTargetGrants = [];
    private string? encounterTargetFailure;

    internal void ConfirmEncounterTargetEffect(SimWorld world, SimEnemy target, SimStatus status)
    {
        if (!ReferenceEquals(Of(world), this) || Progression is not { IsCurrent: true } || !DragonsongPhaseActors.Owns(world, target)
            || target.BNpcBaseId != DragonsongConstants.BNpcBaseId.KingThordan || status.StatusId != 2733
            || encounterTargetGrants.Any(g => ReferenceEquals(g.Status, status)))
            throw new InvalidOperationException("Discomposed requires the original current full-phase target and unique status grant.");
        encounterTargetGrants.Add(new(world, target, status));
    }

    internal void FailEncounterTargetEffect(string reason) => encounterTargetFailure = reason;

    internal IReadOnlyList<CombatEncounterTargetGrant> EncounterTargetEffects(SimCharacter target)
    {
        if (encounterTargetFailure != null) throw new InvalidOperationException("Encounter target effects are unresolved: " + encounterTargetFailure);
        return encounterTargetGrants.Where(g => ReferenceEquals(g.Target, target)).ToArray();
    }
}
