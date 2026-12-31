#nullable enable
using System.Linq;

namespace AnoMech.Core.Combat;

internal static class CombatModelValidation
{
    internal static void Validate(CombatModelSource actor, CombatModelProfiles rules, ICombatResolutionTransport transport)
    {
        ValidateSupport(actor, rules, transport);
        ValidateDefense(actor, rules, transport);
        ValidateTargetEffects(actor, rules, transport);
        if (rules.AutoApplication != null && (actor.Weapon == null || rules.AutoApplication != CombatModelProfiles.AutoFor(actor.Numeric.Level)))
            throw new InvalidOperationException("Auto application requires an independent matching level contract and weapon profile.");
    }

    private static void ValidateSupport(CombatModelSource actor, CombatModelProfiles rules, ICombatResolutionTransport transport)
    {
        if (rules.PetBarrier != null && (rules.PetBarrier != CombatHealerBarrierRules.DsrPetStacking90 ||
            actor.Job != "SCH" || actor.Numeric.Level != 90 || actor.Native == null ||
            transport is not ICombatHealerBarrierTransport))
            throw new InvalidOperationException("Selected pet stacking requires the independent owned SCH90 barrier contract.");
        if (rules.HealerSupport != null)
        {
            CombatDsrHealerSupportRules.Validate(rules.HealerSupport, actor.Job, actor.Numeric.Level);
            if (actor.Settlement?.ProfileId != CombatHitSettlement.Level90 || actor.Native == null ||
                transport is not ICombatDsrHealerSupportTransport || transport is not ICombatJobStateTransport)
                throw new InvalidOperationException("DSR WHM support requires selected numerical90 and owned source/recipient native transport.");
        }
    }

    private static void ValidateDefense(CombatModelSource actor, CombatModelProfiles rules, ICombatResolutionTransport transport)
    {
        if (rules.TankStatus != null)
        {
            CombatDsrTankStatusRules.Validate(rules.TankStatus, actor.Job, actor.Numeric.Level);
            if (actor.Native == null || transport is not ICombatJobStateTransport)
                throw new InvalidOperationException("Selected DSR90 tank status projection requires owned native job-state transport and metadata.");
        }
        if (rules.Shake != null && (rules.Shake != CombatShieldDefinitions.DsrShakeProfile || actor.Job != "WAR" || actor.Numeric.Level != 90 ||
            actor.Settlement?.ProfileId != CombatHitSettlement.Level90 || actor.Native == null ||
            transport is not ICombatDsrShakeTransport || transport is not ICombatHealingPayloadTransport))
            throw new InvalidOperationException("Shake requires selected owned numerical WAR90 healing and shield transport.");
        if (rules.Sheltron != null && (rules.Sheltron != CombatJobModelBridge.HolySheltron100 || actor.Job != "PLD" || actor.Numeric.Level != 100 ||
            actor.Settlement?.PeriodicProfileId != CombatPeriodicSettlement.Level100 || actor.Settlement.HealingProfileId != CombatHealingSettlement.Level100 ||
            transport is not ICombatHealingPayloadTransport))
            throw new InvalidOperationException("Holy Sheltron requires owned level 100 periodic healing.");
        if (rules.PartyDefense != null &&
            (!CombatEncounterPartyDefense.Supports(rules.PartyDefense, CombatJobCatalog.Jobs.Single(j => j.Key == actor.Job).JobId, actor.Numeric.Level) ||
            transport is not ICombatPartyEffectTransport || transport is not ICombatEncounterPartyDefenseTransport))
            throw new InvalidOperationException("Encounter party defense requires a supported source profile and party-effect transport.");
        if (rules.EnemyMitigation != null && (rules.EnemyMitigation != CombatEnemyAreaMitigation.ProfileFor(actor.Job, actor.Numeric.Level) ||
            transport is not ICombatEnemyAreaMitigationTransport))
            throw new InvalidOperationException("Enemy-area mitigation requires a matching tank contract.");
        if (rules.Resistance != null && (rules.Resistance != CombatRoleResistance.ProfileFor(actor.Numeric.Level) ||
            CombatRoleResistance.For(actor.Job, actor.Numeric.Level) == null || transport is not ICombatRoleResistanceTransport))
            throw new InvalidOperationException("Role resistance requires its matching source and level contract.");
    }

    private static void ValidateTargetEffects(CombatModelSource actor, CombatModelProfiles rules, ICombatResolutionTransport transport)
    {
        if (rules.TargetEffects != null && (rules.TargetEffects != CombatEncounterTargetGrant.Profile90 || actor.Numeric.Level != 90 ||
            actor.Settlement?.ProfileId != CombatHitSettlement.Level90 || transport is not ICombatEncounterTargetEffectTransport ||
            rules.WorldOrigin == null || !double.IsFinite(rules.WorldOrigin.Value) || rules.WorldOrigin.Value < 0) ||
            rules.TargetEffects == null && rules.WorldOrigin != null)
            throw new InvalidOperationException("Encounter target effects require an independent numeric90 contract and an explicit world/model origin.");
    }

    internal static void ValidateRotation(CombatModelSource actor, CombatModelProfiles rules, ICombatResolutionTransport transport)
    {
        if (rules.Bard != null && (rules.Bard != CombatBardSongPolicy.Level100 || actor.Job != "BRD" || actor.Numeric.Level != 100 ||
            actor.Settlement?.BarrageProfileId != CombatBarrageSettlement.Level100 || actor.Native == null || transport is not ICombatJobStateTransport))
            throw new InvalidOperationException("The selected bard rotation requires its level 100 job, barrage and status contracts.");
        if (rules.Rotation != null && (actor.Numeric.Level != 100 ||
            rules.Rotation != CombatJobActionPolicy.Level100Rotation(actor.Job)))
            throw new InvalidOperationException("The selected rotation requires its matching level 100 job.");
    }
}
