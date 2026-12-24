using System;

namespace AnoMech.Core.Combat;

/// <summary>Shared level-80 arithmetic for the i475 TEA contract.</summary>
public static class Level80DerivedStats
{
    public static uint MaxHealth(int vitality, int jobHitPointsModifier, bool tank)
    {
        if (vitality < 340 || jobHitPointsModifier <= 0) throw new ArgumentOutOfRangeException(nameof(vitality));
        return checked((uint)(Math.Floor(2000m * jobHitPointsModifier / 100m)
            + Math.Floor((vitality - 340) * (tank ? 26.6m : 18.8m))));
    }

    public static int HealerManaPerTick(int piety)
    {
        if (piety < 340) throw new ArgumentOutOfRangeException(nameof(piety));
        return checked(200 + (int)Math.Floor(150m * (piety - 340) / 1300m));
    }
}
