using AnoMech.Core.Combat;

namespace AnoMech.Tests.Core.Combat;

public sealed class CombatPeriodicCalculatorTests
{
    private static CombatNumericProfile Profile => new(CombatPeriodicDefinitions.GameVersion,"Explicit arithmetic fixture, not native capture",
        90,390,400,1900,1912,100,115,195,390,400,false,1.3m);
    private static CombatPeriodicDefinition Definition(uint action, uint job)
    {
        Assert.That(CombatPeriodicDefinitions.TryGet(action,job,90,out var definition,out var reason),Is.True,reason);
        return definition!;
    }

    [Test]
    public void CasterDotInsertsSpeedBeforeTraitAndLowPotencyBonusInsteadOfMultiplyingDirectDamage()
    {
        var d = Definition(16540,28);
        var result = CombatPeriodicCalculator.Calculate(d,Profile,450,28);
        Assert.That(result.Supported,Is.True,result.Reason);
        Assert.That(result.NativeValidated,Is.False);
        Assert.That(result.FormulaRevision,Is.EqualTo(CombatPeriodicCalculator.SourceRevision));
        Assert.That(result.Steps["attack"],Is.EqualTo(8.61m));
        Assert.That(result.Steps["potencyWeapon"],Is.EqualTo(100));
        Assert.That(result.Steps["afterAttackDetermination"],Is.EqualTo(861));
        Assert.That(result.Steps["speed"],Is.EqualTo(1.003m));
        Assert.That(result.Steps["afterSpeed"],Is.EqualTo(863));
        Assert.That(result.Steps["afterTrait"],Is.EqualTo(1121));
        Assert.That(result.Steps["lowPotencyBonus"],Is.EqualTo(1));
        Assert.That(result.Amount,Is.EqualTo(1122));
        var direct = DirectCombatCalculator.Calculate(new(DirectFormula.CasterDamage,70,Profile));
        Assert.That(decimal.Floor(direct.Amount*result.Steps["speed"]),Is.EqualTo(1123));
        Assert.That(result.Amount,Is.Not.EqualTo(decimal.Floor(direct.Amount*result.Steps["speed"])));
    }

    [Test]
    public void DiaCalculatesOnlyItsTickWithoutApplyingInitialPotencyOrFullDurationAgain()
    {
        var d=Definition(16532,24);
        var result=CombatPeriodicCalculator.Calculate(d,Profile,450,24);
        Assert.That(d.InitialPotency,Is.EqualTo(65));
        Assert.That(result.Amount,Is.EqualTo(1043));
        Assert.That(result.Steps["potency"],Is.EqualTo(65));
        Assert.That(result.NativeValidated,Is.False);
    }

    [Test]
    public void RegenCandidateUsesHealingPowerThenSpeedWeaponTraitWithNoInitialHealOrDirectHitModel()
    {
        var d=Definition(137,24);
        var result=CombatPeriodicCalculator.Calculate(d,Profile,450,24);
        Assert.That(result.Supported,Is.True,result.Reason);
        Assert.That(result.FormulaRevision,Is.EqualTo(CombatPeriodicCalculator.HealingSourceRevision));
        Assert.That(result.Steps["healingPower"],Is.EqualTo(6.69m));
        Assert.That(result.Steps["afterHealingDetermination"],Is.EqualTo(1672));
        Assert.That(result.Steps["afterSpeed"],Is.EqualTo(1677));
        Assert.That(result.Steps["afterWeapon"],Is.EqualTo(2414));
        Assert.That(result.Amount,Is.EqualTo(3138));
        Assert.That(d.InitialPotency,Is.Zero);
        Assert.That(result.NativeValidated,Is.False);
    }

    [TestCase(399)] [TestCase(-1)] [TestCase(100001)]
    public void MissingOrOutOfBoundSpellSpeedCannotSilentlyUseBaseline(int speed) =>
        Assert.That(CombatPeriodicCalculator.Calculate(Definition(16540,28),Profile,speed,28).Supported,Is.False);

    [Test]
    public void ActualJobLevelBuildAndTraitMustMatchInsteadOfBorrowingAnotherHealerOrTankProfile()
    {
        var d=Definition(16540,28);
        Assert.That(CombatPeriodicCalculator.Calculate(d,Profile,400,24).Supported,Is.False);
        Assert.That(CombatPeriodicCalculator.Calculate(d,Profile,400,0).Supported,Is.False);
        Assert.That(CombatPeriodicCalculator.Calculate(d,Profile with { Level=100 },400,28).Supported,Is.False);
        Assert.That(CombatPeriodicCalculator.Calculate(d,Profile with { GameVersion="unknown" },400,28).Supported,Is.False);
        Assert.That(CombatPeriodicCalculator.Calculate(d,Profile with { Source="" },400,28).Supported,Is.False);
        Assert.That(CombatPeriodicCalculator.Calculate(d,Profile with { TraitMultiplier=1 },400,28).Supported,Is.False);
        Assert.That(CombatPeriodicCalculator.Calculate(d,Profile with { AttackPowerCoefficient=156,TenacityApplies=true },400,28).Supported,Is.False);
        Assert.That(CombatPeriodicCalculator.Calculate(d,Profile with { WeaponDamage=0 },400,28).Supported,Is.False);
        Assert.That(CombatPeriodicCalculator.Calculate(d,null,400,28).Supported,Is.False);
        Assert.That(CombatPeriodicCalculator.Calculate(d with { TickPotency=999 },Profile,400,28).Supported,Is.False);
    }

    [Test]
    public void SpeedTierAndProfileSnapshotsProduceIndependentPureResults()
    {
        var d=Definition(16540,28);
        var old=CombatPeriodicCalculator.Calculate(d,Profile,400,28);
        var stronger=CombatPeriodicCalculator.Calculate(d,Profile with { MainStat=2769,Determination=1754,WeaponDamage=122 },1007,28);
        var oldAgain=CombatPeriodicCalculator.Calculate(d,Profile,400,28);
        Assert.That(stronger.Supported,Is.True);
        Assert.That(stronger.Amount,Is.GreaterThan(old.Amount));
        Assert.That(oldAgain.Amount,Is.EqualTo(old.Amount));
        Assert.That(oldAgain.Steps["speed"],Is.EqualTo(1));
        Assert.That(CombatPeriodicCalculator.Calculate(Definition(137,24),Profile with { HealingPowerMultiplier=2 },400,24).Supported,Is.False);
    }
}
