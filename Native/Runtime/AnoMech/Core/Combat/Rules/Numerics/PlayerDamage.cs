using System;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Core.Combat.Player;

public readonly record struct DamageRoll(uint Amount, bool Critical, bool DirectHit);

// Dawntrail direct damage and healing from the player's live attributes: potency, main stat,
// determination and weapon damage, then critical hit, direct hit, the ±5% roll and the caster's
// damage-up statuses. Tenacity and job traits do not apply to the jobs that use this yet.
public static class PlayerDamage
{
    private readonly record struct LevelMods(int Main, int Sub, int Div, int AttackCoefficient);

    private static LevelMods Mods(int level) => level switch
    {
        >= 100 => new(440, 420, 2780, 237),
        >= 90 => new(390, 400, 1900, 195),
        >= 80 => new(340, 380, 1300, 165),
        _ => new(292, 364, 900, 125),
    };

    public static DamageRoll Damage(int potency, CombatStatsSnapshot stats, int weaponModifier, double multiplier,
        double critBonus, bool forceCrit, Random rng, bool canDirectHit = true)
    {
        var m = Mods(stats.EffectiveLevel);
        var attack = Math.Floor(m.AttackCoefficient * (double)(stats.PrimaryStat - m.Main) / m.Main + 100) / 100;
        var determination = Math.Floor(1000 + 140.0 * (stats.Determination - m.Main) / m.Div) / 1000;
        var weapon = Math.Floor(m.Main * weaponModifier / 1000.0 + WeaponDamage(stats)) / 100;

        var amount = Math.Floor(potency * attack);
        amount = Math.Floor(amount * determination);
        amount = Math.Floor(amount * weapon);

        var critRate = (Math.Floor(200.0 * (stats.CriticalHit - m.Sub) / m.Div) + 50) / 1000 + critBonus;
        var critDamage = (Math.Floor(200.0 * (stats.CriticalHit - m.Sub) / m.Div) + 1400) / 1000;
        var directRate = Math.Floor(550.0 * (stats.DirectHit - m.Sub) / m.Div) / 1000;
        var critical = forceCrit || rng.NextDouble() < critRate;
        var direct = canDirectHit && rng.NextDouble() < directRate;
        if (critical) amount = Math.Floor(amount * critDamage);
        if (direct) amount = Math.Floor(amount * 1.25);
        amount = Math.Floor(amount * (0.95 + rng.NextDouble() * 0.10));
        amount = Math.Floor(amount * multiplier);
        return new((uint)Math.Clamp(amount, 1, 0xFFFFFF), critical, direct);
    }

    // The client's physical-damage attribute reads 0, so the equipped main hand's own sheet value
    // (plus its HQ bonus) is the weapon damage. UNVERIFIED under item-level sync: a synced duty
    // would cap it, which this does not do yet.
    private static int WeaponDamage(CombatStatsSnapshot stats)
        => stats.RawPhysicalDamageAttribute > 0 ? stats.RawPhysicalDamageAttribute
            : stats.EquippedWeapon is { } weapon ? weapon.SheetPhysicalDamage + weapon.HighQualityPhysicalDamageBonus : 0;

    // Role-action self healing (Second Wind) uses the attack-power curve like damage does; it can
    // crit but never direct hits. UNVERIFIED against a retail heal.
    public static DamageRoll Healing(int potency, CombatStatsSnapshot stats, int weaponModifier, Random rng)
        => Damage(potency, stats, weaponModifier, 1.0, 0.0, false, rng, canDirectHit: false);
}
