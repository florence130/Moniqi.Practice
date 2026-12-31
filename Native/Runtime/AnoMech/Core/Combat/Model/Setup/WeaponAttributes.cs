#nullable enable

namespace AnoMech.Core.Combat;

internal static class WeaponAttributes
{
    internal static CombatAttributeSnapshot AutoAttributesAt(this CombatHitSettlementContext? hitSettlement, double snapshotTime)
        => hitSettlement?.Timeline?.At(snapshotTime).Attributes ?? hitSettlement?.PresetAutoAttributes
            ?? throw new InvalidOperationException("Missing original attributes for the weapon swing.");

    internal static CombatHitAttributes ExpectedAutoHitAttributes(this CombatHitSettlementContext? hitSettlement,
        CombatAttributeSnapshot equipment)
    {
        if (hitSettlement?.PresetAutoAttributes == null)
            return equipment.HitAttributes;
        if (!NpcCombatPresets.TryGet(equipment.JobId, out var preset) || preset == null)
            throw new InvalidOperationException("Unknown benchmark weapon owner.");
        // The preset has independently calibrated crit/DH. Keep the exported equipment
        // intact and use precisely the same hit stats as this actor's ordinary attacks.
        return equipment.HitAttributes with
        {
            CriticalHit = preset.CriticalHit,
            DirectHit = preset.DirectHit
        };
    }
}
