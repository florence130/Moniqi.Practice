using AnoMech.Core.Combat;

namespace AnoMech.Tests.Core.Combat;

public class CombatAutoSettlementTests
{
    internal static CombatHitInput Input(CombatAttributeSnapshot a)
    {
        var raw=a.JobId is 23 or 31?80:90;
        var speed=(1000+decimal.Floor(130m*(a.HitAttributes.SkillSpeed-a.Numeric.BaseSub)/a.Numeric.LevelDiv))/1000;
        return new(a.Level==90?CombatHitSettlement.Level90:CombatHitSettlement.Level100,1,"auto",raw*speed,0,raw*speed,[],1,0,0,
            false,false,true,true,false,false,false,0,0,.53,a.HitAttributes,AutoAttack:new(raw,a.Weapon.DelayMilliseconds));
    }

    [TestCase(21u,1805)] [TestCase(19u,1181)] [TestCase(24u,18)] [TestCase(28u,126)]
    [TestCase(22u,1853)] [TestCase(20u,1692)] [TestCase(23u,1767)] [TestCase(25u,1)]
    [TestCase(27u,126)] [TestCase(32u,1583)] [TestCase(37u,1481)] [TestCase(33u,5)]
    [TestCase(40u,28)] [TestCase(30u,1655)] [TestCase(34u,1756)] [TestCase(39u,2108)]
    [TestCase(41u,1703)] [TestCase(31u,1532)] [TestCase(38u,2036)] [TestCase(35u,18)] [TestCase(42u,5)]
    public void All21Actual605GearMatchesIndependentFractionVectors(uint job,int expected)
    {
        var a=CombatAttributeProfile.Compose(CombatAttributeProfileTests.Request(job));var input=Input(a);
        foreach(var outcome in new[]{(false,false),(true,false),(false,true),(true,true)})
        {
            var crit=1.4m+decimal.Floor(200m*(a.HitAttributes.CriticalHit-400)/1900)/1000;
            var value=(decimal)expected;if(outcome.Item1)value=decimal.Floor(value*crit);if(outcome.Item2)value=decimal.Floor(value*1.25m);
            // Force the outcome through explicit chances, including no-DH gear, without adding guaranteed-hit conversions.
            var n=input with{CriticalRateBonus=outcome.Item1?1:0,DirectRateBonus=outcome.Item2?1:0};
            var hit=CombatAutoSettlement.Damage(CombatAutoSettlement.Level90,a.Numeric,a,n,new(outcome.Item1?0:.999m,outcome.Item2?0:.999m,1));
            Assert.That(hit.Steps["baseAmount"],Is.EqualTo(expected));Assert.That(hit.Amount,Is.EqualTo(value));
            Assert.That(hit.Steps["trait"],Is.EqualTo(1));Assert.That(hit.EffectFlags,Is.EqualTo((outcome.Item1?0x20:0)|(outcome.Item2?0x40:0)));
        }
    }

    [TestCaseSource(typeof(CombatAttributeProfileTests),nameof(CombatAttributeProfileTests.Jobs))]
    public void Owned100UsesIndependentContractAndDoesNotAdmit90(uint job)
    {
        var a=CombatAttributeProfile.Compose(CombatAttributeProfileTests.Request(job) with{Profile=CombatAttributeProfile.Unsynced100});
        var input=Input(a);var hit=CombatAutoSettlement.Damage(CombatAutoSettlement.Level100,a.Numeric,a,input,new(.999m,.999m,1));
        Assert.That(hit.Amount,Is.GreaterThan(0));Assert.That(hit.Steps["level"],Is.EqualTo(100));
        Assert.Throws<InvalidOperationException>(()=>CombatAutoSettlement.Damage(CombatAutoSettlement.Level90,a.Numeric,a,input,new(0,0,1)));
    }

    [TestCase(22u,39727u)] [TestCase(30u,39728u)] [TestCase(25u,39730u)] [TestCase(24u,39731u)]
    public void MedicineAndWeaknessUseAutoAttributeWithPartyOrdering(uint job,uint item)
    {
        var request=CombatAttributeProfileTests.Request(job) with{PartyBonusPercent=5};
        var a=CombatAttributeProfile.Compose(request);var medicine=CombatMedicineProfile.Create(request,new(item,true));
        foreach(var percent in new[]{100,75,50})
        {
            var p=CombatAttributeProfile.WithPrimaryPenalty(a,percent);
            var input=Input(a) with{TinctureRequiresAttributeProfile=true};
            var hit=CombatAutoSettlement.Damage(CombatAutoSettlement.Level90,p,a,input,new(.999m,.999m,1),medicine,percent);
            var stat=job==30?2u:1u;var basis=(long)a.BaseAndGear[stat]*percent/100*105/100;
            var bonus=job is 22 or 30?medicine.BoostedWithPrimaryPenalty(percent).MainStat-p.MainStat:0;
            Assert.That(hit.Steps["mainStat"],Is.EqualTo(basis+bonus));Assert.That(hit.Steps["medicineMainStatBonus"],Is.EqualTo(bonus));
        }
    }

    [Test] public void RejectsWrongRawPotencyDelayAttributeAndUnownedComponents()
    {
        var a=CombatAttributeProfile.Compose(CombatAttributeProfileTests.Request());var n=Input(a);
        foreach(var bad in new[]{n with{AutoAttack=null},n with{AutoAttack=new(80,a.Weapon.DelayMilliseconds)},
            n with{AutoAttack=new(90,2000)},n with{BasePotency=n.BasePotency+1},n with{Component="direct"},
            n with{PetModifier=true},n with{IndependentHitsRequired=true},n with{TinctureRequiresAttributeProfile=true}})
            Assert.Throws<InvalidOperationException>(()=>CombatAutoSettlement.Damage(CombatAutoSettlement.Level90,a.Numeric,a,bad,new(0,0,1)));
        Assert.Throws<InvalidOperationException>(()=>CombatAutoSettlement.Damage(CombatAutoSettlement.Level90,a.Numeric with{MainStat=9999},a,n,new(0,0,1)));
    }

    [Test] public void CasterLowStrengthRetainsMinimumOneUnderVariance()
    {
        var a=CombatAttributeProfile.Compose(CombatAttributeProfileTests.Request(25));
        var hit=CombatAutoSettlement.Damage(CombatAutoSettlement.Level90,a.Numeric,a,Input(a),new(.999m,.999m,.95m));
        Assert.That(hit.Amount,Is.EqualTo(1));Assert.That(hit.Steps["mainStat"],Is.EqualTo(a.Attributes[1]));
    }
}

