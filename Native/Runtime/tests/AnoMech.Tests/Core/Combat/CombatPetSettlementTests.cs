using AnoMech.Core.Combat;

namespace AnoMech.Tests.Core.Combat;

public class CombatPetSettlementTests
{
    internal static CombatHitInput Input(CombatAttributeSnapshot a,int potency=420,uint action=17904)
        => new(a.Level==90?CombatHitSettlement.Level90:CombatHitSettlement.Level100,1,"pet",potency,0,potency,[],1,0,0,
            false,false,true,true,true,false,false,0,6.8,6.8,a.HitAttributes,
            Pet:new(a.JobId==31?"automaton-queen":"living-shadow",action));
    private static string Contract(int level)=>level==90?CombatPetSettlement.Level90:CombatPetSettlement.Level100;

    [TestCase(75)]
    [TestCase(50)]
    public void ResurrectionPenaltyPreservesPetDamageAtReducedMainStat(int percent)
    {
        var a = CombatAttributeProfile.Compose(CombatAttributeProfileTests.Request(32));
        var skill = Input(a);
        var normal = CombatPetSettlement.Damage(Contract(90), a.Numeric, a, skill, new(0,0,1));
        var weak = CombatPetSettlement.Damage(Contract(90), CombatAttributeProfile.WithPrimaryPenalty(a,percent),
            a, skill, new(0,0,1), primaryPercent:percent);
        Assert.That(weak.Amount, Is.GreaterThan(0).And.LessThan(normal.Amount));
        Assert.That(weak.Steps["primaryAttributePercent"], Is.EqualTo(percent));
    }

    [TestCase(31u,90,120,16504u,2892)] [TestCase(31u,90,240,16504u,5786)]
    [TestCase(31u,90,340,16503u,8198)] [TestCase(31u,90,680,16503u,16399)]
    [TestCase(31u,90,390,25787u,9404)] [TestCase(31u,90,780,25787u,18810)]
    [TestCase(32u,90,420,17904u,8800)] [TestCase(32u,90,570,25881u,11944)]
    [TestCase(31u,100,120,16504u,3132)] [TestCase(31u,100,240,16504u,6265)]
    [TestCase(31u,100,340,16503u,8877)] [TestCase(31u,100,680,16503u,17755)]
    [TestCase(31u,100,390,25787u,10182)] [TestCase(31u,100,780,25787u,20366)]
    [TestCase(32u,100,420,17904u,9418)] [TestCase(32u,100,570,25881u,12783)] [TestCase(32u,100,620,36933u,13903)]
    public void IndependentIntegerVectorsAndFourOutcomes(uint job,int level,int potency,uint action,int expected)
    {
        var request=CombatAttributeProfileTests.Request(job) with{Profile=level==90?CombatAttributeProfile.Dsr90:CombatAttributeProfile.Unsynced100};
        var a=CombatAttributeProfile.Compose(request);var input=Input(a,potency,action);
        foreach(var outcome in new[]{(false,false),(true,false),(false,true),(true,true)})
        {
            var critical=1.4m+decimal.Floor(200m*(a.HitAttributes.CriticalHit-a.Numeric.BaseSub)/a.Numeric.LevelDiv)/1000;
            var amount=(decimal)expected;
            if(outcome.Item1)amount=decimal.Floor(amount*critical);if(outcome.Item2)amount=decimal.Floor(amount*1.25m);
            amount=decimal.Floor(amount*.973m);amount=decimal.Floor(amount*1.06m);amount=decimal.Floor(amount*.75m);
            var n=input with{CriticalRateBonus=outcome.Item1?1:0,DirectRateBonus=outcome.Item2?1:0,Factors=[new("party",1.06m)],Falloff=.75m};
            var hit=CombatPetSettlement.Damage(Contract(level),a.Numeric,a,n,new(outcome.Item1?0:.999m,outcome.Item2?0:.999m,.973m));
            Assert.That(hit.Steps["baseAmount"],Is.EqualTo(expected));Assert.That(hit.Amount,Is.EqualTo(amount));
            Assert.That(hit.EffectFlags,Is.EqualTo((outcome.Item1?0x20:0)|(outcome.Item2?0x40:0)));
            Assert.That(hit.Steps["weaponJobModifier"],Is.EqualTo(100));
        }
    }

    [TestCase(31u,39728u,90)] [TestCase(32u,39727u,90)] [TestCase(31u,39728u,100)] [TestCase(32u,39727u,100)]
    public void RaceAndPartyAreExcludedWhileOriginalMedicineDeltaIsInherited(uint job,uint medicineItem,int level)
    {
        uint? without=null;
        foreach(var party in new[]{0,5})foreach(var tribe in new[]{1u,16u})
        {
            var request=CombatAttributeProfileTests.Request(job) with{Profile=level==90?CombatAttributeProfile.Dsr90:CombatAttributeProfile.Unsynced100,PartyBonusPercent=party,TribeId=tribe};
            var a=CombatAttributeProfile.Compose(request);var n=Input(a,job==31?120:420,job==31?16504u:17904u);
            var baseHit=CombatPetSettlement.Damage(Contract(level),a.Numeric,a,n,new(.999m,.999m,1));
            without??=baseHit.Amount;Assert.That(baseHit.Amount,Is.EqualTo(without));
            var medicine=CombatMedicineProfile.Create(request,new(medicineItem,true));
            var hit=CombatPetSettlement.Damage(Contract(level),a.Numeric,a,n with{TinctureRequiresAttributeProfile=true},new(.999m,.999m,1),medicine);
            var bonus=medicine.Boosted.Numeric.MainStat-a.Numeric.MainStat;
            Assert.That(hit.Steps["mainStat"]-baseHit.Steps["mainStat"],Is.EqualTo(bonus));
            Assert.That(hit.Steps["medicineMainStatBonus"],Is.EqualTo(bonus));Assert.That(hit.Amount,Is.GreaterThan(baseHit.Amount));
        }
    }

    [Test] public void UnsupportedSnapshotsAndMismatchedComponentsCannotFallThroughToPlayerMath()
    {
        var a=CombatAttributeProfile.Compose(CombatAttributeProfileTests.Request(32));var n=Input(a);
        foreach(var bad in new[]{n with{Pet=null},n with{Pet=new("automaton-queen",17904)},n with{Pet=new("living-shadow",7)},
            n with{Pet=new("living-shadow",36933)},n with{PetModifier=false},n with{Component="direct"},n with{BasePotency=419,EffectivePotency=419},
            n with{Factors=[new("DARKSIDE",1.1m)]},n with{ForceCritical=true},n with{TinctureRequiresAttributeProfile=true}})
            Assert.Throws<InvalidOperationException>(()=>CombatPetSettlement.Damage(Contract(90),a.Numeric,a,bad,new(0,0,1)));
        Assert.Throws<InvalidOperationException>(()=>CombatPetSettlement.Damage(Contract(100),a.Numeric,a,n,new(0,0,1)));
        Assert.Throws<InvalidOperationException>(()=>CombatPetSettlement.Damage(Contract(90),a.Numeric,a,n,new(0,0,1),primaryPercent:75));
        Assert.Throws<InvalidOperationException>(()=>CombatHitSettlement.Direct(a.Numeric,DirectFormula.PhysicalDamage,n,new(0,0,1)));
        Assert.Throws<InvalidOperationException>(()=>CombatPetSettlement.ValidateAction(n.Pet!,"BLOODSPILLER",17904,32));
    }
}
