#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace AnoMech.Core.Combat;

public sealed record CombatHealingRolls(decimal Critical, decimal Variance)
{
    public static CombatHealingRolls Draw(Func<double> next) => new((decimal)next(), .97m + .06m * (decimal)next());
}

public static class CombatHealingSettlement
{
    public const string Level80 = "cn-2026.10.06-healing80-v1";
    public const string Level90 = "cn-2026.10.06-healing90-v1";
    public const string Level100 = "cn-2026.10.06-healing100-v1";
    public const string Revision = "cn-direct-healing-reference-v1";

    // Source recovery, healing barriers and visible heals use the same rounding boundaries.
    private static (decimal Healing, decimal Determination, decimal Tenacity, decimal Weapon, decimal Amount) Baseline(
        CombatNumericProfile p, decimal potency, decimal speed)
    {
        decimal F(decimal n) => decimal.Floor(n);
        var healing = p.Level switch
        {
            80 => (F(100m * (p.MainStat - 340) / 304) + 100) / 100,
            90 => (decimal.Truncate(569m * (p.MainStat - 390) / 1522) + 100) / 100,
            100 => (F(207m * (p.MainStat - 440) / 508) + 100) / 100,
            _ => throw new InvalidOperationException("Unsupported healing level.")
        };
        var determination = (1000 + F(140m * (p.Determination - p.BaseMain) / p.LevelDiv)) / 1000;
        var tenacity = p.TenacityApplies ? (1000 + F(112m * (p.Tenacity - p.BaseSub) / p.LevelDiv)) / 1000 : 1;
        var weapon = F(p.BaseMain * (decimal)p.WeaponJobModifier / 1000 + p.WeaponDamage) / 100;
        var amount = F(F(F(F(F(potency * healing * determination) * tenacity) * speed) * weapon) * p.TraitMultiplier);
        return (healing, determination, tenacity, weapon, amount);
    }

    internal static HealingCandidateResult Source80(int potency, CombatNumericProfile p)
    {
        if (p.Level != 80 || p.BaseMain != 340 || p.BaseSub != 380 || p.LevelDiv != 1300 ||
            p.MainStat < p.BaseMain || p.HealingPowerMultiplier != null)
            return new(false, 0, 0, 0, 0, "Expected a level 80 source with constants 340/380/1300.");
        var check = DirectCombatCalculator.Calculate(new(DirectFormula.CasterDamage, potency, p));
        if (!check.Supported) return new(false, 0, 0, 0, 0, check.Reason);
        var basis = Baseline(p, potency, 1);
        if (basis.Amount <= 0 || basis.Amount * 1.03m > uint.MaxValue)
            return new(false, 0, 0, 0, 0, "Amount outside native range.");
        return new(true, (uint)basis.Amount, (uint)decimal.Floor(basis.Amount * .97m),
            (uint)decimal.Floor(basis.Amount * 1.03m), basis.Healing,
            "Level 80 HMP reference with current determination and tenacity. Native calibration pending.");
    }

    public static void ValidateProfile(string id, string numericId, CombatNumericProfile p)
    {
        if (id != (p.Level == 80 ? Level80 : p.Level == 90 ? Level90 : p.Level == 100 ? Level100 : "") ||
            numericId != (p.Level == 80 ? CombatHitSettlement.Level80 : p.Level == 90 ? CombatHitSettlement.Level90 : CombatHitSettlement.Level100))
            throw new InvalidOperationException("Healing requires an independent matching level/version contract.");
        CombatHitSettlement.ValidateProfile(numericId, p);
        if (p.HealingPowerMultiplier != null || p.MainStat < p.BaseMain)
            throw new InvalidOperationException("Historical HMP and below-base healing attributes require separate contracts.");
    }

    public static CombatHitResult Direct(string id, CombatNumericProfile p, CombatHitInput input, CombatHealingRolls rolls,
        bool? sourceCritical = null, CombatMedicineProfile? medicine = null, int primaryPercent = 100)
        => Calculate(id,p,input,rolls,sourceCritical,medicine,primaryPercent,1,false);

    internal static CombatHitResult Calculate(string id, CombatNumericProfile p, CombatHitInput input, CombatHealingRolls rolls,
        bool? sourceCritical, CombatMedicineProfile? medicine, int primaryPercent, decimal speed, bool periodic)
    {
        ValidateProfile(id, input.Profile, p); CombatHitSettlement.ValidateAttributes(input.Attributes, p);
        if (input.Component != (periodic ? "periodic" : "direct") || input.PetModifier || input.IndependentHitsRequired || input.CanDirect || input.ForceDirect ||
            primaryPercent is not (100 or 75 or 50) || input.Target is < 1 or > 16 ||
            input.BasePotency is < 0 or > 100000 || input.EffectivePotency is <= 0 or > 100000 ||
            input.EffectivePotency != input.BasePotency + input.AdditivePotency || input.Falloff is < 0 or > 1 ||
            input.CriticalRateBonus is < 0 or > 1 || input.DirectRateBonus is < 0 or > 1 ||
            input.Factors.Count > 64 || input.Factors.Any(f => string.IsNullOrWhiteSpace(f.Source) || f.Factor is < 0 or > 100) ||
            !double.IsFinite(input.SourceTime) || !double.IsFinite(input.SnapshotTime) || !double.IsFinite(input.ApplicationTime) ||
            input.ApplicationTime + 1e-9 < input.SnapshotTime || input.ApplicationTime + 1e-9 < input.SourceTime ||
            input.ForceCritical && !input.CanCritical || sourceCritical == true && !input.CanCritical || sourceCritical == false && input.ForceCritical ||
            rolls.Critical is < 0 or >= 1 || rolls.Variance is < .97m or > 1.03m)
            throw new InvalidOperationException("Invalid direct non-pet healing snapshot or random draw.");
        medicine?.Validate(p, input.Attributes, primaryPercent);
        var medicineBonus = 0;
        if (input.TinctureRequiresAttributeProfile)
        {
            if (medicine == null) throw new InvalidOperationException("Healing tincture requires an explicit snapshotted attribute adjustment.");
            var boosted = medicine.BoostedWithPrimaryPenalty(primaryPercent);
            medicineBonus = boosted.MainStat - p.MainStat; p = boosted;
        }
        decimal F(decimal n) => decimal.Floor(n);
        var (healing, determination, tenacity, weapon, amount) = Baseline(p, input.EffectivePotency, speed);
        var baseline = amount;
        var criticalPart = F(200m * (input.Attributes.CriticalHit - p.BaseSub) / p.LevelDiv) / 1000;
        var criticalMultiplier = 1.4m + criticalPart;
        var criticalChance = Math.Clamp(.05m + criticalPart + input.CriticalRateBonus, 0, 1);
        var critical = sourceCritical ?? (input.CanCritical && (input.ForceCritical || rolls.Critical < criticalChance));
        if (periodic) amount = F(amount * rolls.Variance);
        if (critical) amount = F(amount * criticalMultiplier);
        if (!periodic) amount = F(amount * rolls.Variance);
        foreach (var factor in input.Factors) amount = F(amount * factor.Factor);
        amount = F(amount * input.Falloff);
        if (amount > 0xFFFFFF) throw new InvalidOperationException("Healing amount exceeds native packet capacity.");
        var steps = new Dictionary<string, decimal>
        {
            ["effectivePotency"] = input.EffectivePotency, ["healing"] = healing, ["weapon"] = weapon,
            ["determination"] = determination, ["tenacity"] = tenacity, ["trait"] = p.TraitMultiplier,
            ["mainStat"] = p.MainStat, ["medicineMainStatBonus"] = medicineBonus, ["primaryAttributePercent"] = primaryPercent,
            ["level"] = p.Level, ["weaponDamage"] = p.WeaponDamage, ["weaponJobModifier"] = p.WeaponJobModifier,
            ["determinationStat"] = p.Determination, ["tenacityStat"] = p.Tenacity,
            ["criticalHit"] = input.Attributes.CriticalHit, ["directHit"] = input.Attributes.DirectHit,
            ["skillSpeed"] = input.Attributes.SkillSpeed, ["spellSpeed"] = input.Attributes.SpellSpeed,
            ["baseAmount"] = baseline, ["criticalChance"] = criticalChance, ["criticalMultiplier"] = criticalMultiplier,
            ["critical"] = critical ? 1 : 0, ["direct"] = 0, ["variance"] = rolls.Variance,
            ["sourceCriticalRetained"] = sourceCritical.HasValue ? 1 : 0, ["falloff"] = input.Falloff,
            ["sourceTime"] = (decimal)input.SourceTime, ["snapshotTime"] = (decimal)input.SnapshotTime, ["applicationTime"] = (decimal)input.ApplicationTime
        };
        if(periodic){steps["periodic"]=1;steps["speed"]=speed;steps["speedStat"]=input.Periodic!.SpeedStat=="sks"?1:input.Periodic.SpeedStat=="sps"?2:0;}
        for (var i = 0; i < input.Factors.Count; i++) steps[$"factor:{i}:{input.Factors[i].Source}"] = input.Factors[i].Factor;
        steps["finalAmount"] = amount;
        return new((uint)amount, critical, false, steps);
    }
}
