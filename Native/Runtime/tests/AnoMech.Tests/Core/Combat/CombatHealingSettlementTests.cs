using AnoMech.Core.Combat;

namespace AnoMech.Tests;

public sealed class CombatHealingSettlementTests
{
    private static CombatNumericProfile Profile => new("2026.10.06.0000.0000", "independent healing vector", 90, 390, 400, 1900,
        2593, 120, 115, 195, 1883, 400, false, 1);
    private static CombatHitInput Input => new(CombatHitSettlement.Level90, 1, "direct", 400, 0, 400, [], 1, 0, 0,
        false, false, true, false, false, false, false, 0, 1, 1.6, new(2082, 1506, 1883, 400, 400));

    [Test] public void DirectHealingUsesDiscreteCriticalWithoutDirectHitOrGuaranteedRateConversion()
    {
        var ordinary = CombatHealingSettlement.Direct(CombatHealingSettlement.Level90, Profile, Input, new(.999m, 1));
        var critical = CombatHealingSettlement.Direct(CombatHealingSettlement.Level90, Profile, Input, new(0, 1));
        Assert.That(ordinary.Amount, Is.EqualTo(6720)); Assert.That(ordinary.EffectFlags, Is.Zero);
        Assert.That(critical.Amount, Is.EqualTo(10597)); Assert.That(critical.EffectFlags, Is.EqualTo(0x20));
        var guaranteed = CombatHealingSettlement.Direct(CombatHealingSettlement.Level90, Profile,
            Input with { ForceCritical = true, CriticalRateBonus = .2m, DirectRateBonus = .2m }, new(.999m, 1));
        Assert.That(guaranteed.Amount, Is.EqualTo(critical.Amount)); Assert.That(guaranteed.Direct, Is.False);
    }

    [Test] public void Level100ReferenceReproducesPublishedScholarExperiment()
    {
        var p = Profile with { Level = 100, BaseMain = 440, BaseSub = 420, LevelDiv = 2780, MainStat = 6513,
            WeaponDamage = 158, AttackPowerCoefficient = 237, Determination = 2713, Tenacity = 420, TraitMultiplier = 1.3m };
        var input = Input with { Profile = CombatHitSettlement.Level100, BasePotency = 450, EffectivePotency = 450,
            Attributes = new(420,420,2713,420,420) };
        var baseline = CombatHealingSettlement.Direct(CombatHealingSettlement.Level100, p, input, new(.999m, 1));
        Assert.That(baseline.Amount, Is.EqualTo(34889));
        Assert.That(CombatHealingSettlement.Direct(CombatHealingSettlement.Level100,p,input,new(.999m,.97m)).Amount,Is.EqualTo(33842));
        Assert.That(CombatHealingSettlement.Direct(CombatHealingSettlement.Level100,p,input,new(.999m,1.03m)).Amount,Is.EqualTo(35935));
        Assert.Throws<InvalidOperationException>(()=>CombatHealingSettlement.Direct(CombatHealingSettlement.Level90,p,input,new(0,1)));
    }

    [Test] public void SourceShieldCriticalIsRetainedInsteadOfRerolled()
    {
        var critical=CombatHealingSettlement.Direct(CombatHealingSettlement.Level90,Profile,Input,new(.999m,1),true);
        var ordinary=CombatHealingSettlement.Direct(CombatHealingSettlement.Level90,Profile,Input,new(0,1),false);
        Assert.That(critical.Critical,Is.True);Assert.That(ordinary.Critical,Is.False);
        Assert.That(critical.Steps["sourceCriticalRetained"],Is.EqualTo(1));
        Assert.Throws<InvalidOperationException>(()=>CombatHealingSettlement.Direct(CombatHealingSettlement.Level90,Profile,Input with{ForceCritical=true},new(0,1),false));
    }

    [Test] public void TankTenacityRoundsBeforeWeaponScaling()
    {
        var tank=Profile with{TenacityApplies=true,Tenacity=1200,AttackPowerCoefficient=156};
        var result=CombatHealingSettlement.Direct(CombatHealingSettlement.Level90,tank,Input with{BasePotency=100,EffectivePotency=100},new(.999m,1));
        Assert.That(result.Steps["tenacity"],Is.EqualTo(1.047m));Assert.That(result.Amount,Is.EqualTo(1758));
        Assert.That(CombatSourceHealingCalculator.Calculate(100,tank).Baseline,Is.EqualTo(1757),"The legacy rounding path is preserved.");
    }

    [Test] public void AddersAreAppliedBeforeRoundingAndBuffsAfterCriticalAndVariance()
    {
        var input=Input with{BasePotency=250,AdditivePotency=150,Factors=[new("outgoing",1.2m),new("received",1.1m)]};
        var result=CombatHealingSettlement.Direct(CombatHealingSettlement.Level90,Profile,input,new(0,1.03m));
        Assert.That(result.Amount,Is.EqualTo(decimal.Floor(decimal.Floor(decimal.Floor(10597m*1.03m)*1.2m)*1.1m)));
        Assert.That(result.Steps["factor:0:outgoing"], Is.EqualTo(1.2m));
        Assert.That(result.Steps["factor:1:received"], Is.EqualTo(1.1m));
        Assert.That(result.Steps["finalAmount"], Is.EqualTo(result.Amount));
    }

    [Test] public void InvalidOrDifferentComponentCannotBorrowTheDirectHealingFormula()
    {
        foreach(var input in new[]{Input with{CanDirect=true},Input with{ForceDirect=true},Input with{PetModifier=true},Input with{Component="periodic"},
            Input with{IndependentHitsRequired=true},Input with{TinctureRequiresAttributeProfile=true},Input with{EffectivePotency=401},Input with{ApplicationTime=0}})
            Assert.Throws<InvalidOperationException>(()=>CombatHealingSettlement.Direct(CombatHealingSettlement.Level90,Profile,input,new(0,1)));
        Assert.Throws<InvalidOperationException>(()=>CombatHealingSettlement.Direct(CombatHealingSettlement.Level90,Profile,Input,new(0,.95m)));
        Assert.Throws<InvalidOperationException>(()=>CombatHealingSettlement.Direct(CombatHealingSettlement.Level90,Profile,Input,new(0,1.05m)));
    }
}
