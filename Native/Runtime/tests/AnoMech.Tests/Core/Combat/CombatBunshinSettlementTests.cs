using AnoMech.Core.Combat;
using AnoMech.Scenarios;
using AnoMech.Scenarios.Fru.Encounter;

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

    [TestCase(90,1627)] [TestCase(100,1755)]
    public void BunshinAreaUsesFullEightyPotencyForEveryTarget(int level,int expected)
    {
        var a=CombatAttributeProfile.Compose(CombatAttributeProfileTests.Request(30) with{Profile=level==90?CombatAttributeProfile.Dsr90:CombatAttributeProfile.Unsynced100});
        foreach(var action in new uint[]{17419,17420})
        {
            var input=Input(a,action) with{BasePotency=80,EffectivePotency=80};
            CombatHitResult Hit(CombatHitInput n)=>CombatBunshinSettlement.Damage(Contract(level),a.Numeric,a,n,new(.999m,.999m,1));
            foreach(var target in Enumerable.Range(1,16))
                Assert.That(Hit(input with{Target=target}).Amount,Is.EqualTo(expected));
            Assert.Throws<InvalidOperationException>(()=>Hit(Input(a,action)));
            Assert.Throws<InvalidOperationException>(()=>Hit(input with{Falloff=.5m}));
            Assert.Throws<InvalidOperationException>(()=>Hit(input with{Pet=new("bunshin",17413)}));
        }
    }

    [TestCase(17413u,160,8310)] [TestCase(17419u,80,4156)] [TestCase(17420u,80,4156)]
    public void BunshinRecordedNinjaExcludesPartyAndKeepsMedicine(uint action,int potency,int expected)
    {
        var stats=CombatGear100.Find(30,100)!;
        var job=CombatSyncedJob.Preset100(CombatJobCatalog.Find(stats.Job)!, player: true);
        var hits=job.Settlement(new Rng(1079).Fork,managed:true);
        var input=new CombatHitInput(hits.ProfileId,1,"pet",potency,0,potency,[],1,0,0,false,false,true,true,true,false,false,
            0,.089,.49,hits.Attributes,Pet:new("bunshin",action));
        CombatHitResult Hit(CombatAutoAttackProfile? weapon,bool medicine=false)=>CombatBunshinSettlement.RecordedDamage(
            Contract(100),job.Numeric,weapon,input with{TinctureRequiresAttributeProfile=medicine},new(.999m,.999m,1),hits.Medicine,100);
        var plain=Hit(job.Weapon);
        Assert.That(plain.Amount,Is.EqualTo(expected));
        Assert.That(plain.Steps["mainStat"],Is.EqualTo(4883));
        Assert.That(plain.Steps["partyMainStatExcluded"],Is.EqualTo(246));
        var boosted=Hit(job.Weapon,true);
        Assert.That(boosted.Steps["medicineMainStatBonus"],Is.EqualTo(hits.Medicine!.BoostedNumeric.MainStat-job.Numeric.MainStat));
        Assert.That(boosted.Amount,Is.GreaterThan(plain.Amount));
        Assert.Throws<InvalidOperationException>(()=>Hit(null));
        Assert.Throws<InvalidOperationException>(()=>Hit(job.Weapon! with{PhysicalDamage=120}));
    }

    [Test] public void BunshinManagedManualSelectionPreservesStandaloneAndOtherStreams()
    {
        Assert.That(NpcCombatPresets.TryGet(30,out var preset),Is.True);
        uint[] roster=[30,19,32,24,28,22,38,35];
        var grouped=CombatConfiguredPartyAttributes.ComposeNpc(preset!,roster);
        var gear=CombatActualDsrProfile.Create(CombatAttributeProfile.Compose(CombatAttributeProfileTests.Request(30)));
        var stats=CombatGear100.Find(30,100)!;
        foreach(var job in new[]{CombatSyncedJob.Preset90(preset!,[30],true),CombatSyncedJob.Preset90(grouped,roster,true),
            CombatSyncedJob.Equipped90(gear,preset!.Action.Formula),CombatSyncedJob.Preset100(CombatJobCatalog.Find(stats.Job)!, player: true)})
        {
            var standalone=job.Settlement(new Rng(1079).Fork);
            var channels=new List<string>();
            var managed=job.Settlement(name=>{channels.Add(name);return new Rng(1079).Fork(name);},managed:true);
            Assert.That(standalone.BunshinProfileId,Is.Null);
            Assert.That(standalone.BunshinRoll,Is.Null);
            Assert.That(managed.BunshinProfileId,Is.EqualTo(Contract(job.Numeric.Level)));
            Assert.That(managed.BunshinRoll,Is.Not.Null);
            Assert.That(channels.Count(name=>name=="bunshin"),Is.EqualTo(1));
            managed.BunshinRoll?.Invoke();
            Assert.That(managed.Roll(),Is.EqualTo(standalone.Roll()));
            Assert.That(managed.AutoRoll!(),Is.EqualTo(standalone.AutoRoll!()));
            Assert.That(managed.DreamRoll!(),Is.EqualTo(standalone.DreamRoll!()));
        }
        foreach(var npc in new[]{CombatSyncedJob.Preset90(grouped,roster,false),CombatSyncedJob.Preset100(CombatJobCatalog.Find(stats.Job)!, player: false)})
        {
            var hits=npc.Settlement(new Rng(1079).Fork,managed:true);
            Assert.That(hits.BunshinRoll,Is.Null);
            Assert.That(hits.BunshinProfileId,Is.Null);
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
