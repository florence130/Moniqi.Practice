using AnoMech.Core.Combat;

namespace AnoMech.Tests.Core.Combat;

public class CombatBunshinSettlementTests
{
    private static string Contract(int level)=>level==90?CombatBunshinSettlement.Level90:CombatBunshinSettlement.Level100;
    private static CombatHitInput Input(CombatAttributeSnapshot a,uint action=17413)=>
        new(a.Level==90?CombatHitSettlement.Level90:CombatHitSettlement.Level100,1,"pet",160,0,160,[],1,0,0,
            false,false,true,true,true,false,false,0,.089,.49,a.HitAttributes,Pet:new("bunshin",action));

    [TestCase(90,3257)] [TestCase(100,3511)]
    public void BunshinIndependentIntegerVectorsAndFourOutcomes(int level,int baseline)
    {
        var a=CombatAttributeProfile.Compose(CombatAttributeProfileTests.Request(30) with{Profile=level==90?CombatAttributeProfile.Dsr90:CombatAttributeProfile.Unsynced100});
        foreach(var action in new uint[]{17413,17414,17415,17417,17418,25878,25879})
        foreach(var outcome in new[]{(false,false),(true,false),(false,true),(true,true)})
        {
            var expected=(decimal)baseline;
            if(outcome.Item1)expected=decimal.Floor(expected*(1.4m+decimal.Floor(200m*(a.HitAttributes.CriticalHit-a.Numeric.BaseSub)/a.Numeric.LevelDiv)/1000));
            if(outcome.Item2)expected=decimal.Floor(expected*1.25m);
            expected=decimal.Floor(decimal.Floor(expected*.973m)*1.06m);
            var hit=CombatBunshinSettlement.Damage(Contract(level),a.Numeric,a,Input(a,action) with{Factors=[new("party",1.06m)]},new(outcome.Item1?0:.999m,outcome.Item2?0:.999m,.973m));
            Assert.That(hit.Steps["baseAmount"],Is.EqualTo(baseline));Assert.That(hit.Amount,Is.EqualTo(expected));
            Assert.That(hit.EffectFlags,Is.EqualTo((outcome.Item1?0x20:0)|(outcome.Item2?0x40:0)));
            Assert.That(hit.Steps["petKind"],Is.EqualTo(3));Assert.That(hit.Steps["weaponJobModifier"],Is.EqualTo(100));
        }
    }

    [TestCase(90)] [TestCase(100)]
    public void BunshinRetainsRaceExcludesPartyAndUsesExplicitMedicineDelta(int level)
    {
        foreach(var tribe in new[]{1u,16u})
        {
            uint? baseline=null;
            foreach(var party in new[]{0,5})
            {
                var request=CombatAttributeProfileTests.Request(30) with{Profile=level==90?CombatAttributeProfile.Dsr90:CombatAttributeProfile.Unsynced100,TribeId=tribe,PartyBonusPercent=party};
                var a=CombatAttributeProfile.Compose(request);var n=Input(a);
                var hit=CombatBunshinSettlement.Damage(Contract(level),a.Numeric,a,n,new(.999m,.999m,1));
                baseline??=hit.Amount;Assert.That(hit.Amount,Is.EqualTo(baseline));
                Assert.That(hit.Steps["petBaseMainStat"],Is.EqualTo(a.Numeric.BaseMain+(tribe==1?-1:0)));
                Assert.That(hit.Steps["mainStat"],Is.EqualTo(a.Numeric.BaseMain+2175+(tribe==1?-1:0)));
                var medicine=CombatMedicineProfile.Create(request,new(39728,true));
                var boosted=CombatBunshinSettlement.Damage(Contract(level),a.Numeric,a,n with{TinctureRequiresAttributeProfile=true},new(.999m,.999m,1),medicine);
                Assert.That(boosted.Steps["mainStat"]-hit.Steps["mainStat"],Is.EqualTo(medicine.Boosted.Numeric.MainStat-a.Numeric.MainStat));
                Assert.That(boosted.Amount,Is.GreaterThan(hit.Amount));
            }
        }
    }

    [Test] public void BunshinRejectsOtherPetsWrongProfilesAndParentOnlyModifiers()
    {
        var a=CombatAttributeProfile.Compose(CombatAttributeProfileTests.Request(30));var n=Input(a);
        foreach(var bad in new[]{n with{Pet=null},n with{Pet=new("living-shadow",17413)},n with{Pet=new("bunshin",17416)},
            n with{BasePotency=300,EffectivePotency=300},n with{AdditivePotency=160,EffectivePotency=320},n with{Component="direct"},
            n with{PetModifier=false},n with{Falloff=.5m},n with{Factors=[new("BUNSHIN",2)]},n with{Factors=[new("KAZEMATOI",1.2m)]},
            n with{ForceCritical=true},n with{ForceDirect=true},n with{CanCritical=false},n with{TinctureRequiresAttributeProfile=true}})
            Assert.Throws<InvalidOperationException>(()=>CombatBunshinSettlement.Damage(Contract(90),a.Numeric,a,bad,new(0,0,1)));
        Assert.Throws<InvalidOperationException>(()=>CombatBunshinSettlement.Damage(Contract(100),a.Numeric,a,n,new(0,0,1)));
        Assert.Throws<InvalidOperationException>(()=>CombatBunshinSettlement.Damage(Contract(90),a.Numeric,a,n,new(0,0,1),primaryPercent:75));
        Assert.Throws<InvalidOperationException>(()=>CombatHitSettlement.Direct(a.Numeric,DirectFormula.PhysicalDamage,n,new(0,0,1)));
        Assert.Throws<InvalidOperationException>(()=>CombatPetSettlement.Damage(CombatPetSettlement.Level90,a.Numeric,a,n,new(0,0,1)));
    }
}
