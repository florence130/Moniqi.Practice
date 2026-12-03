using AnoMech.Core.Combat;

namespace AnoMech.Tests;

public sealed class CombatPeriodicSettlementTests
{
    private static CombatNumericProfile Profile => new("2026.10.06.0000.0000","independent periodic vector",90,390,400,1900,
        2593,120,115,195,1883,400,false,1);
    private static CombatHitInput Input => new(CombatHitSettlement.Level90,1,"periodic",53.15m,0,53.15m,[],1,0,0,
        false,false,true,true,false,false,false,0,1,4,new(2082,1506,1883,1325,1325),Periodic:new(50,"sks"));

    [TestCase(DirectFormula.PhysicalDamage,1161u)]
    [TestCase(DirectFormula.CasterDamage,1162u)]
    public void RawPotencyAndSpeedAreFlooredAtTheirOwnFormulaStages(DirectFormula formula,uint expected)
    {
        var hit=CombatPeriodicSettlement.Damage(CombatPeriodicSettlement.Level90,Profile,formula,Input,new(.99m,.99m,1));
        Assert.That(hit.Amount,Is.EqualTo(expected));Assert.That(hit.Steps["effectivePotency"],Is.EqualTo(50));
        Assert.That(hit.Steps["speed"],Is.EqualTo(1.063m));Assert.That(hit.Steps["periodic"],Is.EqualTo(1));
        var legacy=CombatHitSettlement.Direct(Profile,formula,Input with{Component="direct"},new(.99m,.99m,1));
        Assert.That(hit.Amount,Is.Not.EqualTo(legacy.Amount));
    }

    [Test] public void PeriodicVariancePrecedesCriticalAndDirectFloors()
    {
        var hit=CombatPeriodicSettlement.Damage(CombatPeriodicSettlement.Level90,Profile,DirectFormula.PhysicalDamage,Input,new(0,0,.951m));
        Assert.That(hit.Amount,Is.EqualTo(2176));Assert.That(hit.EffectFlags,Is.EqualTo(0x60));
        var ordinary=CombatPeriodicSettlement.Damage(CombatPeriodicSettlement.Level90,Profile,DirectFormula.PhysicalDamage,Input,new(.99m,.99m,.951m));
        Assert.That(ordinary.Amount,Is.EqualTo(1104));
    }

    [Test] public void HealingSpeedPrecedesWeaponAndVariancePrecedesCritWithoutDirectHit()
    {
        var input=Input with{BasePotency=159.45m,EffectivePotency=159.45m,CanDirect=false,Periodic=new(150,"sps")};
        var p=Profile with{TraitMultiplier=1.3m};
        var hit=CombatPeriodicSettlement.Healing(CombatPeriodicSettlement.Level90,CombatHealingSettlement.Level90,p,input,new(0,.97m));
        Assert.That(hit.Steps["baseAmount"],Is.EqualTo(3478));Assert.That(hit.Amount,Is.EqualTo(5319));
        Assert.That(hit.Critical,Is.True);Assert.That(hit.Direct,Is.False);
        Assert.That(hit.Steps["sourceCriticalRetained"],Is.Zero);
    }

    [Test] public void UnscaledExplicitPeriodicBranchIgnoresBothSpeedStats()
    {
        var input=Input with{BasePotency=50,EffectivePotency=50,Periodic=new(50,"unscaled")};
        var hit=CombatPeriodicSettlement.Damage(CombatPeriodicSettlement.Level90,Profile,DirectFormula.PhysicalDamage,input,new(.99m,.99m,1));
        Assert.That(hit.Amount,Is.EqualTo(1093));Assert.That(hit.Steps["speed"],Is.EqualTo(1));
    }

    [Test] public void Independent100ContractAndRawSnapshotAdmissionDoNotChangeLegacyLevels()
    {
        var p=Profile with{Level=100,BaseMain=440,BaseSub=420,LevelDiv=2780,AttackPowerCoefficient=237,Tenacity=420};
        var input=Input with{Profile=CombatHitSettlement.Level100,BasePotency=52.1m,EffectivePotency=52.1m};
        Assert.DoesNotThrow(()=>CombatPeriodicSettlement.Damage(CombatPeriodicSettlement.Level100,p,DirectFormula.PhysicalDamage,input,new(.99m,.99m,1)));
        Assert.Throws<InvalidOperationException>(()=>CombatPeriodicSettlement.Damage(CombatPeriodicSettlement.Level90,p,DirectFormula.PhysicalDamage,input,new(0,0,1)));
        foreach(var wrong in new[]{Input with{Periodic=null},Input with{Periodic=new(51,"sks")},Input with{Periodic=new(50,"unknown")},
            Input with{Component="direct"},Input with{PetModifier=true},Input with{IndependentHitsRequired=true}})
            Assert.Throws<InvalidOperationException>(()=>CombatPeriodicSettlement.Damage(CombatPeriodicSettlement.Level90,Profile,DirectFormula.PhysicalDamage,wrong,new(0,0,1)));
        foreach(var level in new[]{70,80})Assert.Throws<InvalidOperationException>(()=>CombatPeriodicSettlement.ValidateProfile(CombatPeriodicSettlement.Level90,CombatHitSettlement.Level90,Profile with{Level=level}));
    }
}
