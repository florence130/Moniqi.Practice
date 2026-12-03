using AnoMech.Core.Combat;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Tests;

public sealed class CombatMnk100ProfileTests
{
    internal static CombatStatsSnapshot Stats=>new(100,200,20,100,0,false,100,4200,500,4300,400,440,440,2200,2100,1600,420,1000,420,
        4200,400,440,1,4200,150,0,2560,new(40001,true,30000,710,146,0,2560,4,0),DateTimeOffset.UtcNow,[]);
    internal static CombatMnk100Context Context()
    {
        Assert.That(CombatMnk100Profile.TryBuild(Stats,"2026.10.06.0000.0000",[],out var context,out var reason),Is.True,reason);
        return context!;
    }
    [Test]public void ActualCurrentInputsBuildIndependent100ConstantsAndWeapon()
    {
        var c=Context();var p=c.Profile;
        Assert.That((p.Level,p.BaseMain,p.BaseSub,p.LevelDiv,p.AttackPowerCoefficient,p.WeaponJobModifier),(Is.EqualTo((100,440,420,2780,237,110))));
        Assert.That(p.MainStat,Is.EqualTo(4200));Assert.That(p.WeaponDamage,Is.EqualTo(150));Assert.That(p.Determination,Is.EqualTo(2200));
        Assert.That(c.AutoAttack.MainStat,Is.EqualTo(4200));Assert.That(c.AutoAttack.PhysicalDamage,Is.EqualTo(150));Assert.That(c.AutoAttack.DelayMilliseconds,Is.EqualTo(2560));
        Assert.That(CombatMnk100Profile.Matches(c,p),Is.True);Assert.That(c.NativeValidated,Is.False);
        NpcCombatPresets.TryGet(20,out var old);Assert.That(old!.Profile.Level,Is.EqualTo(90));Assert.That(old.Profile.AttackPowerCoefficient,Is.EqualTo(195));
        Assert.That(PracticeJobProfile.TryGet(20,100,out _),Is.False);
    }
    [TestCase("level")][TestCase("sync")][TestCase("job")][TestCase("primary")][TestCase("attack")][TestCase("entity")][TestCase("speed")]
    public void AlteredOrProjectedIdentityCannotBecomeActual100(string mode)
    {
        var s=Stats;s=mode switch{"level"=>s with{CurrentLevel=90},"sync"=>s with{IsLevelSynced=true},"job"=>s with{ClassJobId=22},
            "primary"=>s with{PrimaryStat=1},"attack"=>s with{AttackPower=999},"entity"=>s with{EntityId=0},_=>s with{SkillSpeed=400}};
        Assert.That(CombatMnk100Profile.TryBuild(s,"2026.10.06.0000.0000",[],out var context,out _),Is.False);Assert.That(context,Is.Null);
    }
    [TestCase("missing")][TestCase("broken")][TestCase("nq-bonus")][TestCase("delay")]
    public void UnknownWeaponCannotFallBackTo90Benchmark(string mode)
    {
        var s=Stats;s=s with{EquippedWeapon=mode switch{"missing"=>null,"broken"=>s.EquippedWeapon! with{Condition=0},
            "nq-bonus"=>s.EquippedWeapon! with{HighQuality=false},_=>s.EquippedWeapon! with{SheetDelayMilliseconds=0}}};
        Assert.That(CombatMnk100Profile.TryBuild(s,"2026.10.06.0000.0000",[],out _,out _),Is.False);
    }
    [Test]public void StatusVersionOrForgedNumericContextRemainsUnsupported()
    {
        Assert.That(CombatMnk100Profile.TryBuild(Stats,"wrong",[],out _,out _),Is.False);
        Assert.That(CombatMnk100Profile.TryBuild(Stats,"2026.10.06.0000.0000",[102],out _,out _),Is.False);
        var c=Context();Assert.That(CombatMnk100Profile.Matches(c,c.Profile with{AttackPowerCoefficient=195}),Is.False);
        Assert.That(CombatMnk100Profile.Matches(c with{AutoAttack=c.AutoAttack with{PhysicalDamage=120}},c.Profile),Is.False);
    }
    [Test]public void DamageBaselineHasAnIndependentHandCalculated100Example()
    {
        var p=Context().Profile;var r=DirectCombatCalculator.Calculate(new(DirectFormula.PhysicalDamage,100,p));
        // AP21.25, DET1.088, WD1.98; each original arithmetic boundary truncates.
        Assert.That(r.Supported,Is.True);Assert.That(r.Steps["attack"],Is.EqualTo(21.25m));Assert.That(r.Steps["weapon"],Is.EqualTo(1.98m));
        Assert.That(r.Amount,Is.EqualTo(4577));
    }
}
