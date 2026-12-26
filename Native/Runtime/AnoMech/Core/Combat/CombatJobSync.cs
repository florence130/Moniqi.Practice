namespace AnoMech.Core.Combat;

// Explicit opt-in. Unselected sessions retain their standalone resolution rules.
internal enum CombatJobSync
{
    Standalone,
    Level90Item605V1,
    Level100Item735V1,
    Level90Item635V1,
    Level80Item475V1,
    // Fixed practice loadout, independent of the duty finder sync field.
    Level100Raid790V1
}

// A selected model must bind exactly one level contract. Standalone worlds never
// infer ownership from the local character's level.
internal static class CombatJobContracts
{
    internal static int SynchronizedLevel(this CombatJobSync contract) => contract switch
    {
        CombatJobSync.Level80Item475V1 => 80,
        CombatJobSync.Level90Item605V1 or CombatJobSync.Level90Item635V1 => 90,
        CombatJobSync.Level100Item735V1 or CombatJobSync.Level100Raid790V1 => 100,
        _ => 0
    };

    internal static bool IsSynchronized(this CombatJobSync contract) => contract.SynchronizedLevel() != 0;

    internal static bool IsLevel90(this CombatJobSync contract) =>
        contract is CombatJobSync.Level90Item605V1 or CombatJobSync.Level90Item635V1;

    internal static bool IsLevel80(this CombatJobSync contract) =>
        contract == CombatJobSync.Level80Item475V1;

    internal static bool IsLevel100(this CombatJobSync contract) =>
        contract is CombatJobSync.Level100Item735V1 or CombatJobSync.Level100Raid790V1;

    internal static CombatAttributeDuty Equipment90(this CombatJobSync contract) => contract switch
    {
        CombatJobSync.Level90Item605V1 => CombatAttributeRules.Embedded.Duty,
        CombatJobSync.Level90Item635V1 => Duty635,
        _ => throw new System.ArgumentOutOfRangeException(nameof(contract))
    };

    internal static CombatAttributeDuty Equipment80(this CombatJobSync contract) =>
        contract == CombatJobSync.Level80Item475V1
            ? Duty80
            : throw new System.ArgumentOutOfRangeException(nameof(contract));

    internal static CombatAttributeDuty Equipment(this CombatJobSync contract) => contract switch
    {
        CombatJobSync.Level80Item475V1 => Duty80,
        CombatJobSync.Level90Item605V1 or CombatJobSync.Level90Item635V1 => contract.Equipment90(),
        _ => throw new System.ArgumentOutOfRangeException(nameof(contract))
    };

    // CN ContentFinderCondition 908 and ItemLevel 635. Both duties share the same action rules.
    private static readonly CombatAttributeDuty Duty635 = new(908, 90, 635, 126, 126);
    // CN TEA (ContentFinderCondition 694, TerritoryType 887) is Lv.80/i475.
    private static readonly CombatAttributeDuty Duty80 = new(694, 80, 475, 100, 100);

    internal static CombatJobSync ForEquipment90(CombatAttributeSnapshot frame)
    {
        var contract = frame.Profile switch
        {
            CombatAttributeProfile.Dsr90 => CombatJobSync.Level90Item605V1,
            CombatAttributeProfile.Level90Item635 => CombatJobSync.Level90Item635V1,
            _ => throw new System.InvalidOperationException("Missing synchronized level 90 equipment profile.")
        };
        var duty = contract.Equipment90();
        if (frame.Level != duty.Level || frame.Numeric.Level != duty.Level || frame.ItemLevel != duty.ItemLevel ||
            frame.Weapon.PhysicalDamage > duty.PhysicalWeaponCap || frame.Weapon.MagicalDamage > duty.MagicalWeaponCap ||
            frame.GameVersion != CombatAttributeRules.Embedded.GameVersion)
            throw new System.InvalidOperationException("Equipment and level 90 contract disagree.");
        return contract;
    }

    internal static CombatJobSync ForEquipment80(CombatAttributeSnapshot frame)
    {
        if (frame.Profile != CombatAttributeProfile.Level80Item475 ||
            frame.Level != Duty80.Level || frame.Numeric.Level != Duty80.Level ||
            frame.ItemLevel != Duty80.ItemLevel ||
            frame.Weapon.PhysicalDamage > Duty80.PhysicalWeaponCap ||
            frame.Weapon.MagicalDamage > Duty80.MagicalWeaponCap ||
            frame.GameVersion != CombatAttributeRules.Embedded.GameVersion)
            throw new System.InvalidOperationException("Equipment and level 80 contract disagree.");
        return CombatJobSync.Level80Item475V1;
    }

    internal static CombatJobSync ForEquipment(CombatAttributeSnapshot frame) => frame.Level switch
    {
        80 => ForEquipment80(frame),
        90 => ForEquipment90(frame),
        _ => throw new System.InvalidOperationException("Missing synchronized equipment profile.")
    };

    internal static CombatJobNativeData Rules(this CombatJobSync contract, CombatJobNativeData data)
    {
        if (contract.IsLevel100())
            return data.JobInputProfile == CombatJobNativeData.Level100Inputs ? data : data.WithLevel100Rules();
        if ((contract.IsLevel90() || contract.IsLevel80()) && data.JobInputProfile == CombatJobNativeData.Level100Inputs)
            throw new System.InvalidOperationException("Lv.100 actions cannot be bound to a level-synced combatant.");
        return data;
    }

    internal static CombatJobSync ForLevel(int level) => level switch
    {
        80 => CombatJobSync.Level80Item475V1,
        90 => CombatJobSync.Level90Item605V1,
        100 => CombatJobSync.Level100Item735V1,
        _ => throw new System.ArgumentOutOfRangeException(nameof(level), level, "No selected combat contract.")
    };
}

public sealed partial class OwnedWorldCombatTransport
{
    internal CombatJobSync JobSync { get; init; }
    internal bool UsesLevel80Rules => JobSync.IsLevel80();
    internal bool UsesLevel100Rules => JobSync.IsLevel100();
    internal bool UsesLevel90Rules => JobSync.IsLevel90();
}
