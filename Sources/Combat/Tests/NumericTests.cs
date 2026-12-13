using AnoMech.Core.Combat;

internal static class NumericTests
{
    public static void Run(Action<bool, string> check)
    {
        var p = new CombatNumericProfile("synthetic-reference", "hand-derived rational arithmetic, not player data",
            90, 100, 100, 1000, 1000, 100, 100, 100, 100, 100, false, 1.3m);
        DirectCombatResult Calculate(DirectFormula f, int potency = 100, CombatNumericProfile? profile = null) =>
            DirectCombatCalculator.Calculate(new(f, potency, profile ?? p));
        var physical = Calculate(DirectFormula.PhysicalDamage);
        check(physical.Supported && physical.Amount == 1430, "reference physical: 100 potency x 10 AP x 1.1 WD x 1.3 trait = 1430");
        check(Calculate(DirectFormula.CasterDamage).Amount == 1430, "reference caster baseline uses potency-weapon first");
        check(!physical.NativeValidated && physical.Reason.Contains("not calibrated"), "reference output cannot imply native validation");
        var fractional = p with { MainStat = 331, Determination = 333, WeaponDamage = 103, TraitMultiplier = 1m };
        // AP=3.31, DET=1.032, WD=1.13. Physical: floor(334*1.032)=344, floor(344*1.13)=388.
        // Caster: floor(3.31*1.032*100)/100=3.41; floor(101*1.13)=114; floor(114*3.41)=388.
        check(Calculate(DirectFormula.PhysicalDamage, 101, fractional).Amount == 388, "physical floor-order reference vector");
        check(Calculate(DirectFormula.CasterDamage, 101, fractional).Amount == 388, "caster floor-order reference vector");
        check(Calculate(DirectFormula.PhysicalDamage, 104, fractional).Amount == 401 &&
            Calculate(DirectFormula.CasterDamage, 104, fractional).Amount == 398, "physical/caster floor order remains distinct at boundary");
        var healing = p with { Level = 70, BaseMain = 292, BaseSub = 364, LevelDiv = 900,
            Determination = 292, Tenacity = 364, WeaponDamage = 100, WeaponJobModifier = 115,
            HealingPowerMultiplier = 2m, TraitMultiplier = 1m };
        check(Calculate(DirectFormula.HistoricalDirectHealing, 400, healing).Amount == 1064, "historical healing uses explicit HMP: 400 x 1.33 x 2 = 1064");
        check(!Calculate(DirectFormula.HistoricalDirectHealing).Supported, "current-level healing never substitutes damage AP for missing HMP");
        check(!DirectCombatCalculator.Calculate(new(DirectFormula.PhysicalDamage, 100, null)).Supported, "missing profile unsupported");
        check(!Calculate(DirectFormula.PhysicalDamage, 100, p with { Source = "" }).Supported, "missing provenance unsupported");
        check(!Calculate(DirectFormula.PhysicalDamage, 100, p with { LevelDiv = 0 }).Supported, "zero divisor rejected");
        check(!DirectCombatCalculator.Calculate(new(DirectFormula.PhysicalDamage, 100, p, Critical: true)).Supported, "critical outcome not guessed");
        check(!DirectCombatCalculator.Calculate(new(DirectFormula.PhysicalDamage, 100, p, DirectHit: true)).Supported, "direct outcome not guessed");
        check(!DirectCombatCalculator.Calculate(new(DirectFormula.PhysicalDamage, 100, p, Variance: 1.05m)).Supported, "variance not silently ignored");
        check(!DirectCombatCalculator.Calculate(new(DirectFormula.PhysicalDamage, 100, p, HasUnresolvedModifiers: true)).Supported, "unresolved combo or buff cannot become unconditional damage");
        var currentHealing = p with { Level = 90, BaseMain = 390, BaseSub = 400, LevelDiv = 1900,
            MainStat = 1912, Determination = 390, Tenacity = 400, WeaponDamage = 100,
            WeaponJobModifier = 115, TraitMultiplier = 1.3m };
        var candidate = Level90HealingCandidate.Calculate(400, currentHealing);
        // 1912-390=1522; HMP=6.69; floor(2676*1.44)=3853; floor(3853*1.3)=5008.
        check(candidate.Supported && candidate.Baseline == 5008 && candidate.Minimum == 4857 && candidate.Maximum == 5158,
            "90-level candidate hand vector preserves HMP/weapon/trait floors and ordinary heal interval");
        check(!candidate.NativeValidated, "90-level candidate remains uncalibrated despite computable result");
        check(!Level90HealingCandidate.Calculate(400, currentHealing with { Level = 100 }).Supported,
            "90-level candidate cannot silently scale to level 100");
    }
}
