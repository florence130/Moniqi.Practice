using System;
using System.Collections.Generic;

namespace AnoMech.Core.Combat;

public enum DirectFormula { PhysicalDamage, CasterDamage, HistoricalDirectHealing }
public sealed record CombatNumericProfile(
    string GameVersion, string Source, int Level, int BaseMain, int BaseSub, int LevelDiv,
    int MainStat, int WeaponDamage, int WeaponJobModifier, int AttackPowerCoefficient,
    int Determination, int Tenacity, bool TenacityApplies, decimal TraitMultiplier,
    decimal? HealingPowerMultiplier = null);
public sealed record DirectCombatRequest(DirectFormula Formula, int Potency, CombatNumericProfile? Profile,
    bool Critical = false, bool DirectHit = false, decimal Variance = 1m,
    bool HasUnresolvedModifiers = false);
public sealed record DirectCombatResult(bool Supported, uint Amount, string Reason,
    string FormulaRevision, bool NativeValidated, IReadOnlyDictionary<string, decimal> Steps);

public static class DirectCombatCalculator
{
    public const string Revision = "reference-baseline-v1";

    public static DirectCombatResult Calculate(DirectCombatRequest request)
    {
        var steps = new Dictionary<string, decimal>();
        DirectCombatResult Reject(string reason) => new(false, 0, reason, Revision, false, steps);
        var p = request.Profile;
        if (p == null) return Reject("Missing synchronized numeric profile");
        if (string.IsNullOrWhiteSpace(p.GameVersion) || string.IsNullOrWhiteSpace(p.Source)) return Reject("Missing profile provenance");
        if (!Enum.IsDefined(typeof(DirectFormula), request.Formula)) return Reject("Unsupported formula");
        if (request.HasUnresolvedModifiers || request.Critical || request.DirectHit || request.Variance != 1m)
            return Reject("Only unmodified noncritical, nondirect baseline is supported");
        if (request.Potency <= 0 || request.Potency > 100000 || p.Level < 1 || p.Level > 100 ||
            p.BaseMain <= 0 || p.BaseSub <= 0 || p.LevelDiv <= 0 || p.MainStat <= 0 ||
            p.MainStat > 100000 || p.WeaponDamage <= 0 || p.WeaponDamage > 10000 ||
            p.WeaponJobModifier <= 0 || p.WeaponJobModifier > 1000 ||
            p.AttackPowerCoefficient <= 0 || p.AttackPowerCoefficient > 1000 ||
            p.Determination < p.BaseMain || p.Determination > 100000 ||
            p.Tenacity < p.BaseSub || p.Tenacity > 100000 || p.TraitMultiplier <= 0 || p.TraitMultiplier > 10)
            return Reject("Incomplete or invalid profile/potency");
        decimal Floor(decimal value) => decimal.Floor(value);
        var weapon = Floor(p.BaseMain * (decimal)p.WeaponJobModifier / 1000 + p.WeaponDamage) / 100;
        var determination = (1000 + Floor(140m * (p.Determination - p.BaseMain) / p.LevelDiv)) / 1000;
        var tenacity = p.TenacityApplies ? (1000 + Floor(112m * (p.Tenacity - p.BaseSub) / p.LevelDiv)) / 1000 : 1m;
        var attack = Math.Max(0, (decimal.Truncate(p.AttackPowerCoefficient * (decimal)(p.MainStat - p.BaseMain) / p.BaseMain) + 100) / 100);
        steps["weapon"] = weapon; steps["determination"] = determination;
        steps["tenacity"] = tenacity; steps["attack"] = attack;
        decimal amount;
        if (request.Formula == DirectFormula.HistoricalDirectHealing)
        {
            // Historical research cannot establish a current CN healing profile.
            if (p.Level != 70 || p.HealingPowerMultiplier is not > 0 or > 1000)
                return Reject("Historical healing requires level 70 and explicit healing-power multiplier; current CN healing is unverified");
            steps["healingPower"] = p.HealingPowerMultiplier.Value;
            // The historical formula uses historical DET/TEN coefficients, not Dawntrail's.
            determination = (1000 + Floor(130m * (p.Determination - p.BaseMain) / p.LevelDiv)) / 1000;
            tenacity = p.TenacityApplies ? (1000 + Floor(100m * (p.Tenacity - p.BaseSub) / p.LevelDiv)) / 1000 : 1m;
            steps["determination"] = determination; steps["tenacity"] = tenacity;
            amount = Floor(request.Potency * weapon * p.HealingPowerMultiplier.Value * determination * tenacity);
        }
        else if (request.Formula == DirectFormula.CasterDamage)
        {
            steps["attackDetermination"] = Floor(attack * determination * 100) / 100;
            steps["potencyWeapon"] = Floor(request.Potency * weapon);
            amount = Floor(Floor(steps["potencyWeapon"] * steps["attackDetermination"]) * tenacity);
        }
        else
        {
            steps["potencyAttack"] = Floor(request.Potency * attack);
            steps["afterDetermination"] = Floor(steps["potencyAttack"] * determination);
            amount = Floor(Floor(steps["afterDetermination"] * tenacity) * weapon);
        }
        steps["beforeTrait"] = amount;
        amount = Floor(amount * p.TraitMultiplier);
        if (request.Formula != DirectFormula.HistoricalDirectHealing && request.Potency < 100) amount++;
        amount = Math.Max(1, amount);
        if (amount > uint.MaxValue) return Reject("Result exceeds native amount range");
        steps["amount"] = amount;
        return new(true, (uint)amount, "Reference baseline only; not calibrated for native HP settlement", Revision, false, steps);
    }
}
