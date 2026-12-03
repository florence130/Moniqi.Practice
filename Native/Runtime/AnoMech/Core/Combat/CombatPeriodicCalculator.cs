using System;
using System.Collections.Generic;

namespace AnoMech.Core.Combat;

public static class CombatPeriodicCalculator
{
    public const string SourceRevision = "xivgear-f771f2bceedde6c73b851563266dba6eb65db6bf-caster-dot-baseline-v1";
    public const string HealingSourceRevision = "kuwoyuki-f4051d2c978f6f7d7f9de1876e3b014fa90d6a06-modern-det140+Allagan5x-HoT-order-candidate-v1";

    public static DirectCombatResult Calculate(CombatPeriodicDefinition definition, CombatNumericProfile? profile,
        int spellSpeed, uint profileJobId)
    {
        var steps = new Dictionary<string, decimal>();
        var revision = definition.Kind == CombatPeriodicKind.Healing ? HealingSourceRevision : SourceRevision;
        DirectCombatResult Reject(string reason) => new(false, 0, reason, revision, false, steps);
        if (!CombatPeriodicDefinitions.IsReviewed(definition)) return Reject("Periodic definition differs from the reviewed CN branch.");
        if (profileJobId is not (24 or 28) || profileJobId != definition.JobId)
            return Reject("Explicit source profile job does not match the periodic action.");
        if (profile == null || profile.Level != 90 || profile.BaseMain != 390 || profile.BaseSub != 400 || profile.LevelDiv != 1900
            || profile.GameVersion != CombatPeriodicDefinitions.GameVersion)
            return Reject("An explicit matching CN level90 numeric profile is required.");
        if (profile.TenacityApplies || profile.AttackPowerCoefficient != 195 || profile.WeaponJobModifier != 115 || profile.TraitMultiplier != 1.3m
            || profile.MainStat < profile.BaseMain || spellSpeed is < 400 or > 100000)
            return Reject("Unsupported healer coefficient, weapon/job trait, main stat or explicit spell speed.");
        // Reuse profile admission only; periodic arithmetic must insert speed before the trait floor.
        var admission = DirectCombatCalculator.Calculate(new(DirectFormula.CasterDamage, definition.TickPotency, profile));
        if (!admission.Supported) return Reject(admission.Reason);
        var weapon = decimal.Floor(390m * profile.WeaponJobModifier / 1000 + profile.WeaponDamage) / 100;
        var det = (1000 + decimal.Floor(140m * (profile.Determination - 390) / 1900)) / 1000;
        var speed = (1000 + decimal.Floor(130m * (spellSpeed - 400) / 1900)) / 1000;
        steps["potency"] = definition.TickPotency;
        steps["weapon"] = weapon; steps["determination"] = det;
        steps["speed"] = speed; steps["tenacity"] = 1; steps["trait"] = profile.TraitMultiplier;
        decimal amount;
        if (definition.Kind == CombatPeriodicKind.MagicalDamage)
        {
            var attack = (decimal.Truncate(195m * (profile.MainStat - 390) / 390) + 100) / 100;
            steps["attack"] = attack;
            steps["attackDetermination"] = decimal.Floor(attack * det * 100) / 100;
            steps["potencyWeapon"] = decimal.Floor(definition.TickPotency * weapon);
            steps["afterAttackDetermination"] = decimal.Floor(steps["potencyWeapon"] * steps["attackDetermination"]);
            steps["afterTenacity"] = decimal.Floor(steps["afterAttackDetermination"]);
            steps["afterSpeed"] = decimal.Floor(steps["afterTenacity"] * speed);
            steps["afterTrait"] = decimal.Floor(steps["afterSpeed"] * profile.TraitMultiplier);
            steps["lowPotencyBonus"] = definition.TickPotency < 100 ? 1 : 0;
            amount = steps["afterTrait"] + steps["lowPotencyBonus"];
        }
        else
        {
            if (profile.HealingPowerMultiplier != null) return Reject("Externally supplied HMP is outside this explicit level90 HoT candidate.");
            var hmp = (decimal.Truncate(569m * (profile.MainStat - 390) / 1522) + 100) / 100;
            steps["healingPower"] = hmp;
            steps["afterHealingDetermination"] = decimal.Floor(definition.TickPotency * hmp * det);
            steps["afterTenacity"] = decimal.Floor(steps["afterHealingDetermination"]);
            steps["afterSpeed"] = decimal.Floor(steps["afterTenacity"] * speed);
            steps["afterWeapon"] = decimal.Floor(steps["afterSpeed"] * weapon);
            steps["afterTrait"] = decimal.Floor(steps["afterWeapon"] * profile.TraitMultiplier);
            amount = steps["afterTrait"];
        }
        amount = Math.Max(1, amount);
        if (amount > uint.MaxValue) return Reject("Periodic result exceeds native amount range.");
        steps["amount"] = amount;
        return new(true, (uint)amount,
            "Unmodified noncritical reference tick baseline only; no RNG, buff, target mitigation, phase or native-calibration claim.",
            revision, false, steps);
    }
}
