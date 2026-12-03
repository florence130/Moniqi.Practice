using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Scenarios.Dsr;

internal static class DsrEyeDamageAdmission
{
    public static CombatDamageAdmissionDecision Quote(SimWorld world, DsrEncounter? encounter,
        IReadOnlyDictionary<string, SimEnemy> actors, SimCharacter source, SimCharacter target,
        uint action, CombatDamageCategory category)
    {
        if (encounter?.Phase != Rules.Phase.P4Eyes || target is not { IsActive: true, Dead: false, Health: > 0, Proxy.Exists: true } ||
            !world.Party.AllMembers().Any(member => ReferenceEquals(member, source))) return CombatDamageAdmissionDecision.Allowed;
        var key = ReferenceEquals(actors.GetValueOrDefault("LeftEyeP4"), target) ? "LeftEyeP4" :
            ReferenceEquals(actors.GetValueOrDefault("RightEyeP4"), target) ? "RightEyeP4" : null;
        if (key == null) return CombatDamageAdmissionDecision.Allowed;
        ushort required = key == "LeftEyeP4" ? (ushort)2749 : (ushort)2748;
        var context = world.DamageContext;
        var policy = $"DSR.P4.Soul:{context.RunEpoch:N}:{context.Generation}:{key}";
        var permit = source.ActiveStatuses.FirstOrDefault(status => status.StatusId == required && status.Stacks > 0);
        if (category == CombatDamageCategory.Pet)
            return new(CombatDamageAdmissionState.Unresolved,
                $"{key}: action{action} pet soul permission cannot inherit the owner's direct permission.",
                policy, permit, permit?.Revision ?? 0);
        if (category is CombatDamageCategory.PeriodicApplication or CombatDamageCategory.PeriodicTick)
            return new(CombatDamageAdmissionState.Unresolved,
                $"{key}: action{action} periodic soul permission snapshot-versus-tick semantics are uncalibrated.",
                policy, permit, permit?.Revision ?? 0);
        return permit == null
            ? new(CombatDamageAdmissionState.Denied, $"{key}: actual attacking party member lacks soul status{required}.", policy)
            : new(CombatDamageAdmissionState.Allowed, $"{key}: actual attacking party member carries soul status{required}.", policy, permit, permit.Revision);
    }
}
