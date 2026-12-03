using AnoMech.Core.Combat;

namespace AnoMech.Tests;

public sealed class CombatHitSettlementTests
{
    private static CombatNumericProfile Profile => new("2026.10.06.0000.0000", "independent arithmetic vector", 90, 390, 400, 1900,
        2593, 120, 115, 195, 1883, 400, false, 1);
    private static CombatHitInput Input => new(CombatHitSettlement.Level90, 1, "direct", 400, 0, 400, [], 1, 0, 0,
        false, false, true, true, false, false, false, 0, 1, 1.6, new(2082, 1506, 1883, 400, 400));

    [TestCase(.99, .99, 8744u, 0)]
    [TestCase(.00, .99, 13789u, 0x20)]
    [TestCase(.99, .00, 10930u, 0x40)]
    [TestCase(.00, .00, 17236u, 0x60)]
    public void DirectDamageHasFourDiscreteOutcomes(double crit, double direct, uint expected, byte flags)
    {
        var result = CombatHitSettlement.Direct(Profile, DirectFormula.PhysicalDamage, Input, new((decimal)crit, (decimal)direct, 1));
        Assert.That(result.Amount, Is.EqualTo(expected)); Assert.That(result.EffectFlags, Is.EqualTo(flags));
        Assert.That(result.Steps["criticalMultiplier"], Is.EqualTo(1.577m));
    }

    [Test] public void GuaranteedDirectUsesItsOwnDeterminationAndExternalRateConversion()
    {
        var guaranteed = Input with { ForceCritical = true, ForceDirect = true };
        var plain = CombatHitSettlement.Direct(Profile, DirectFormula.PhysicalDamage, guaranteed, new(.99m, .99m, 1));
        Assert.That(plain.Amount, Is.EqualTo(18493)); Assert.That(plain.Steps["baseAmount"], Is.EqualTo(9382));
        var buffed = CombatHitSettlement.Direct(Profile, DirectFormula.PhysicalDamage, guaranteed with { CriticalRateBonus = .1m, DirectRateBonus = .2m }, new(.99m, .99m, 1));
        Assert.That(buffed.Steps["criticalRateConversion"], Is.EqualTo(1.057m));
        Assert.That(buffed.Steps["directRateConversion"], Is.EqualTo(1.05m)); Assert.That(buffed.Amount, Is.EqualTo(20524));
    }

    [Test] public void LifeSurgeDoesNotConvertItsGuaranteeIntoAnExtraHundredPercentRateBuff()
    {
        var result = CombatHitSettlement.Direct(Profile, DirectFormula.PhysicalDamage, Input with { ForceCritical = true }, new(.99m, .99m, 1));
        Assert.That(result.Amount, Is.EqualTo(13789)); Assert.That(result.Steps["criticalRateConversion"], Is.EqualTo(1));
    }

    [Test] public void AdditiveComboPotencyIsAppliedBeforeIntegerFloorsAndMultipliers()
    {
        var result = CombatHitSettlement.Direct(Profile, DirectFormula.PhysicalDamage,
            Input with { BasePotency = 150, AdditivePotency = 250, Factors = [new("self", 1.2m), new("party", 1.06m)], Falloff = .5m }, new(.99m, .99m, 1));
        Assert.That(result.Amount, Is.EqualTo(5560)); Assert.That(result.Steps["baseAmount"], Is.EqualTo(8744));
        Assert.That(result.Steps["factor:0:self"], Is.EqualTo(1.2m));
        Assert.That(result.Steps["factor:1:party"], Is.EqualTo(1.06m));
        Assert.That(result.Steps["finalAmount"], Is.EqualTo(result.Amount));
    }

    [TestCase(DirectFormula.PhysicalDamage)] [TestCase(DirectFormula.CasterDamage)]
    public void NoBuffNoRandomOutcomeMatchesExistingUnmodifiedBaseline(DirectFormula formula)
    {
        var result = CombatHitSettlement.Direct(Profile, formula, Input, new(.99m, .99m, 1));
        Assert.That(result.Amount, Is.EqualTo(DirectCombatCalculator.Calculate(new(formula, 400, Profile)).Amount));
    }

    [Test] public void ProbabilityBoundaryAndVarianceHaveExplicitIndependentDraws()
    {
        var below = CombatHitSettlement.Direct(Profile, DirectFormula.PhysicalDamage, Input, new(.226999m, .319999m, .95m));
        var at = CombatHitSettlement.Direct(Profile, DirectFormula.PhysicalDamage, Input, new(.227m, .320m, 1.05m));
        Assert.That(below.EffectFlags, Is.EqualTo(0x60)); Assert.That(at.EffectFlags, Is.Zero);
        Assert.That(below.Amount, Is.EqualTo(16374)); Assert.That(at.Amount, Is.EqualTo(9181));
    }

    [Test] public void IndependentLevel100ContractDoesNotAcceptLevel90OrUnknownProfile()
    {
        var p = Profile with { Level = 100, BaseMain = 440, BaseSub = 420, LevelDiv = 2780, AttackPowerCoefficient = 237, Tenacity = 420 };
        Assert.Throws<InvalidOperationException>(() => CombatHitSettlement.ValidateProfile(CombatHitSettlement.Level90, p));
        Assert.Throws<InvalidOperationException>(() => CombatHitSettlement.ValidateProfile("unowned100", p));
        Assert.DoesNotThrow(() => CombatHitSettlement.ValidateProfile(CombatHitSettlement.Level100, p));
        foreach (var level in new[] { 70, 80 }) Assert.Throws<InvalidOperationException>(() => CombatHitSettlement.ValidateProfile(CombatHitSettlement.Level90, Profile with { Level = level }));
    }

    [Test] public void AmbiguousComponentsAndInvalidSnapshotsCannotBeSettledAsOneDirectHit()
    {
        foreach (var value in new[] { Input with { PetModifier = true }, Input with { IndependentHitsRequired = true }, Input with { Component = "periodic" },
            Input with { Component = "auto" }, Input with { TinctureRequiresAttributeProfile = true }, Input with { EffectivePotency = 401 },
            Input with { CanCritical = false, ForceCritical = true }, Input with { CanDirect = false, ForceDirect = true }, Input with { ApplicationTime = .1 },
            Input with { ApplicationTime = double.NaN }, Input with { Attributes = Input.Attributes with { Determination = 1884 } }, Input with { Factors = [new("invalid", -1)] } })
            Assert.Throws<InvalidOperationException>(() => CombatHitSettlement.Direct(Profile, DirectFormula.PhysicalDamage, value, new(.9m, .9m, 1)));
        Assert.Throws<InvalidOperationException>(() => CombatHitSettlement.Direct(Profile, DirectFormula.PhysicalDamage, Input, new(1, .9m, 1)));
    }
}
