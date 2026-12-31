using System;

namespace AnoMech.Core.Combat;

/// <summary>Independent arithmetic from xivgear f771f2b xivmath/xivconstants; level 90 only.</summary>
public static class Level90DerivedStats
{
    // Amount per normal in-combat healer tick. Scheduling and job-specific overrides are external.
    public static int HealerManaPerTick(int piety)
    {
        if (piety < 390) throw new ArgumentOutOfRangeException(nameof(piety));
        return checked(200 + (int)Math.Floor(150m * (piety - 390) / 1900m));
    }
    public static uint MaxHealth(int vitality, int jobHitPointsModifier, bool tank)
    {
        if (vitality < 390 || jobHitPointsModifier <= 0) throw new ArgumentOutOfRangeException(nameof(vitality));
        return checked((uint)(Math.Floor(3000m * jobHitPointsModifier / 100m)
            + Math.Floor((vitality - 390) * (tank ? 34.6m : 24.3m))));
    }

    // Caller selects SkillSpeed for weaponskills, SpellSpeed for spells. Not ability cooldowns.
    // Explicitly excludes haste, job gauge effects and cast-time overrides.
    public static int UnhastedTimeMilliseconds(int baseMilliseconds, int speed)
    {
        if (baseMilliseconds < 0 || speed < 400) throw new ArgumentOutOfRangeException(nameof(speed));
        var factor = 1000m - Math.Floor(130m * (speed - 400) / 1900m);
        return Math.Max(0, checked((int)Math.Floor(Math.Floor(baseMilliseconds * factor / 1000m) / 10m) * 10));
    }
}
