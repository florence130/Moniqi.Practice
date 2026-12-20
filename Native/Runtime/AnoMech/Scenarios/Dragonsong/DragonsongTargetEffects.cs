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

    internal static void ConfirmWheel(SimWorld world, SimCharacter caster, SimCharacter recipient, SimStatus status)
    {
        if (Of(world) is not { Phase: "P3" } fight ||
            caster is not SimEnemy { BNpcBaseId: DragonsongConstants.BNpcBaseId.Nidhogg } boss ||
            fight.PhaseActors != null && !DragonsongPhaseActors.Owns(world, boss)) return;
        fight.ConfirmDamageDown(world, caster, recipient, status);
    }

    internal static void ConfirmFlameBlast(SimWorld world, SimCharacter caster, SimCharacter recipient, SimStatus status)
    {
        if (Of(world) is not { Phase: "P6" } fight ||
            caster is not SimEnemy { BNpcBaseId: DragonsongConstants.BNpcBaseId.ScarletPrice }) return;
        fight.ConfirmDamageDown(world, caster, recipient, status);
    }

    private void ConfirmDamageDown(SimWorld world, SimCharacter caster, SimCharacter recipient, SimStatus status)
    {
        if (recipient is not ISimPartyMember || status.StatusId != DragonsongConstants.StatusId.DamageDown ||
            status.SourceObject != caster.GameObjectId || status.RemainingTime != 180f) return;
        // Consecutive hits from the same actor refresh the same native slot and damage window.
        var existing = encounterTargetGrants.SingleOrDefault(g => ReferenceEquals(g.Status, status));
        if (existing != null) existing.ConfirmDamageDownRefresh(recipient);
        else encounterTargetGrants.Add(new(world, recipient, status));
    }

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
        if (encounterTargetGrants.Count == 0) return [];
        return encounterTargetGrants.Where(g => ReferenceEquals(g.Target, target)).ToArray();
    }
}
