#nullable enable
namespace AnoMech.Core.Combat;

// Versioned source capabilities. Training, local encounters and room seats select
// the same rules. A mechanic-only seat cannot opt in by job or level alone.
internal readonly record struct Level90JobSupport(string? Tank, string? Healer, string? Dragoon,
    string? LeyLines, string? PetBarrier, string? Shake)
{
    internal static Level90JobSupport Select(string job, int level, bool selected)
    {
        if (!selected || level != 90) return default;
        return new(
            CombatDsrTankStatusRules.Supports(job, level) ? CombatDsrTankStatusRules.Profile90 : null,
            CombatDsrHealerSupportRules.Supports(job, level) ? CombatDsrHealerSupportRules.Profile90 : null,
            CombatDsrDragoonNativeRules.Supports(job, level) ? CombatDsrDragoonNativeRules.Profile90 : null,
            job == "BLM" ? CombatDsrLeyLinesRules.Profile90 : null,
            job == "SCH" ? CombatHealerBarrierRules.DsrPetStacking90 : null,
            job == "WAR" ? CombatShieldDefinitions.DsrShakeProfile : null);
    }
}
