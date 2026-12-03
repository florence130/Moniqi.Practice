using System;

namespace AnoMech.Core.Combat;

public sealed record HealingCandidateResult(bool Supported, uint Baseline, uint Minimum, uint Maximum,
    decimal HealingMultiplier, string Reason, bool NativeValidated = false);

public static class Level90HealingCandidate
{
    public const string SourceRevision = "kuwoyuki-f4051d2c978f6f7d7f9de1876e3b014fa90d6a06-modern-det140";

    public static HealingCandidateResult Calculate(int potency, CombatNumericProfile? profile)
    {
        HealingCandidateResult Reject(string reason) => new(false, 0, 0, 0, 0, reason);
        if (profile == null) return Reject("Missing synchronized profile");
        var p = profile;
        if (p.Level != 90 || p.BaseMain != 390 || p.BaseSub != 400 || p.LevelDiv != 1900)
            return Reject("This candidate is restricted to level 90 constants 390/400/1900");
        if (p.TenacityApplies || p.HealingPowerMultiplier != null)
            return Reject("Only ordinary non-tank healing with candidate HMP is covered");
        var check = DirectCombatCalculator.Calculate(new(DirectFormula.CasterDamage, potency, p));
        if (!check.Supported) return Reject(check.Reason);
        if (p.MainStat < p.BaseMain) return Reject("Below-base HMP requires separate validation");
        var hmp = (decimal.Truncate(569m * (p.MainStat - 390) / 1522) + 100) / 100;
        var det = (1000 + decimal.Floor(140m * (p.Determination - 390) / 1900)) / 1000;
        var wd = decimal.Floor(390m * p.WeaponJobModifier / 1000 + p.WeaponDamage) / 100;
        var beforeWeapon = decimal.Floor(potency * hmp * det);
        var baseline = decimal.Floor(decimal.Floor(beforeWeapon * wd) * p.TraitMultiplier);
        if (baseline <= 0 || baseline * 1.03m > uint.MaxValue) return Reject("Amount outside native range");
        return new(true, (uint)baseline, (uint)decimal.Floor(baseline * .97m),
            (uint)decimal.Floor(baseline * 1.03m), hmp,
            "Candidate comparison only: ordinary noncritical direct heal; CN calibration pending");
    }
}
