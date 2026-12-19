using System;
using System.Collections.Generic;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;

namespace AnoMech.Scenarios.Dragonsong;

public sealed partial class DragonsongFight
{
    private sealed record P1SteelGrant(SimWorld World, ActionActorSnapshot Knight, DamageEventContext Context,
        SimStatus Invincibility, long Revision)
    {
        internal SimStatus? Amplification { get; set; }
        internal long AmplificationRevision { get; set; }
    }
    private readonly Dictionary<SimCharacter, P1SteelGrant> p1Steel = [];

    internal Func<bool>? GrantP1Steel(SimWorld world, SimEnemy knight)
    {
        if (phase != "P1" || !ReferenceEquals(Of(world), this) || p1Steel.ContainsKey(knight) || knight.HasStatus(325) ||
            knight.BNpcBaseId is not (DragonsongConstants.BNpcBaseId.SerAdelphel or DragonsongConstants.BNpcBaseId.SerGrinnaux) ||
            ActionActorSnapshot.Capture(knight) is not { } owner || knight.AddStatus(325, 9999f) is not { } status)
            return null;
        var grant = new P1SteelGrant(world, owner, world.DamageContext, status, status.Revision);
        p1Steel.Add(knight, grant);
        knight.HealthFloor = knight.Health;
        return () => P1SteelCurrent(grant);
    }

    private bool P1SteelCurrent(P1SteelGrant grant)
        => phase == "P1" && ReferenceEquals(Of(grant.World), this) && grant.World.DamageContext == grant.Context &&
            grant.Knight.IsCurrent && grant.Invincibility.IsActive && grant.Invincibility.Revision == grant.Revision;

    internal bool ApplyP1SteelRecovery(SimWorld world, SimEnemy knight)
    {
        if (!p1Steel.TryGetValue(knight, out var grant) || !ReferenceEquals(grant.World, world) ||
            !P1SteelCurrent(grant) || grant.Amplification != null || knight.HasStatus(3129)) return false;
        knight.ApplyHealing(knight.MaxHealth);
        knight.HealthFloor = knight.MaxHealth;
        if (knight.AddStatus(3129, 9999f) is not { } amplification) return false;
        grant.Amplification = amplification;
        grant.AmplificationRevision = amplification.Revision;
        return true;
    }

    private bool P1SteelBoosted(SimCharacter caster)
        => p1Steel.TryGetValue(caster, out var grant) && P1SteelCurrent(grant) &&
            grant.Amplification is { IsActive: true } amplification && amplification.Revision == grant.AmplificationRevision;

    internal static CombatDamageAdmissionDecision QuoteOutgoingDamage(SimWorld world, SimCharacter source,
        SimCharacter target, CombatDamageCategory category, uint? settlingAction = null)
    {
        if (settlingAction.HasValue && Of(world) is { OpeningPrecast: true } opening &&
            (opening.pullAt == null || world.Events.Elapsed < opening.pullAt.Value))
            return new(CombatDamageAdmissionState.Denied, "Opening countdown is active.", "DSR.OpeningPrecast");
        if (Of(world)?.RoomDamagePermission(world, source, target, category) is { } permission) return permission;
        if (Of(world) is { Phase: "P1" } fight && fight.p1Steel.TryGetValue(target, out var grant) &&
            grant.Context == world.DamageContext && grant.Knight.IsCurrent)
            return new(grant.Invincibility.IsActive && grant.Invincibility.Revision == grant.Revision
                    ? CombatDamageAdmissionState.Denied : CombatDamageAdmissionState.Unresolved,
                "The original knight completed Steel and owns encounter invincibility.",
                "DSR.P1.Steel", grant.Invincibility, grant.Revision);
        return P4Eyes.DragonsongEyeSouls.Quote(world, source, target, category);
    }
}
