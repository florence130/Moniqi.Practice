using System;

namespace AnoMech.Core.Combat;

public static class Level100HealingReference
{
    public const string Revision = "level100-direct-healing-207-508-reference-v1";

    public static HealingCandidateResult Calculate(int potency, CombatNumericProfile? profile)
    {
        HealingCandidateResult Reject(string reason) => new(false, 0, 0, 0, 0, reason);
        if (profile == null) return Reject("Missing synchronized profile");
        var p = profile;
        if (p.Level != 100 || p.BaseMain != 440 || p.BaseSub != 420 || p.LevelDiv != 2780)
            return Reject("This reference requires level 100 constants 440/420/2780");
        if (p.HealingPowerMultiplier != null)
            return Reject("An explicit historical HMP cannot be mixed with the level 100 reference");
        var check = DirectCombatCalculator.Calculate(new(DirectFormula.CasterDamage, potency, p));
        if (!check.Supported) return Reject(check.Reason);
        if (p.MainStat < p.BaseMain) return Reject("Below-base HMP requires separate validation");
        var hmp = (decimal.Floor(207m * (p.MainStat - 440) / 508) + 100) / 100;
        var det = (1000 + decimal.Floor(140m * (p.Determination - 440) / 2780)) / 1000;
        var tenacity = p.TenacityApplies
            ? (1000 + decimal.Floor(112m * (p.Tenacity - 420) / 2780)) / 1000 : 1m;
        var weapon = decimal.Floor(440m * p.WeaponJobModifier / 1000 + p.WeaponDamage) / 100;
        var afterMain = decimal.Floor(potency * hmp * det);
        var afterTenacity = decimal.Floor(afterMain * tenacity);
        var baseline = decimal.Floor(decimal.Floor(afterTenacity * weapon) * p.TraitMultiplier);
        if (baseline <= 0 || baseline * 1.03m > uint.MaxValue) return Reject("Amount outside native range");
        return new(true, (uint)baseline, (uint)decimal.Floor(baseline * .97m),
            (uint)decimal.Floor(baseline * 1.03m), hmp,
            "Level 100 noncritical direct healing reference; CN native and physical-job calibration pending");
    }
}
