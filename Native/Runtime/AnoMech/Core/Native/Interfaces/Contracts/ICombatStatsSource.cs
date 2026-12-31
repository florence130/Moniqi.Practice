#nullable enable
using System;

namespace AnoMech.Core.Native.Interfaces;

public interface ICombatStatsSource
{
    bool TryRead(out CombatStatsSnapshot? snapshot, out string reason);
    bool TryReadGlobalNumber(int oneBasedIndex, out uint value, out string reason);
}

public sealed record CombatStatsSnapshot(
    uint EntityId, ulong ContentId, byte ClassJobId,
    short CurrentLevel, short SyncedLevel, bool IsLevelSynced, byte EffectiveLevel,
    int Strength, int Dexterity, int Vitality, int Intelligence, int Mind, int Piety,
    int Determination, int CriticalHit, int DirectHit, int Tenacity, int SkillSpeed, int SpellSpeed,
    int AttackPower, int AttackMagicPotency, int HealingMagicPotency,
    byte PrimaryStatId, int PrimaryStat,
    int RawPhysicalDamageAttribute, int RawMagicDamageAttribute, int RawDelayAttribute,
    EquippedWeaponStats? EquippedWeapon, DateTimeOffset CapturedAt, string[] Unsupported,
    int? PhysicalDefense = null, int? MagicalDefense = null, string DefenseSource = "");

// These are the equipped item's sheet values, not a claim of effective duty-synced weapon damage.
public sealed record EquippedWeaponStats(uint ItemId, bool HighQuality, ushort Condition,
    uint ItemLevel, ushort SheetPhysicalDamage, ushort SheetMagicDamage, ushort SheetDelayMilliseconds,
    int HighQualityPhysicalDamageBonus, int HighQualityMagicDamageBonus);
