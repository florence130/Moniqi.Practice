using AnoMech.Core.Combat;

namespace AnoMech.Tests.Core.Combat;

public class CombatSmnPetSettlementTests
{
    private static CombatAttributeRequest Request(int level=90)=>CombatAttributeProfileTests.Request(27) with
        {Profile=level==90?CombatAttributeProfile.Dsr90:CombatAttributeProfile.Unsynced100};
    private static string Contract(int level)=>level==90?CombatSmnPetSettlement.Level90:CombatSmnPetSettlement.Level100;
    private static CombatHitInput Input(CombatAttributeSnapshot a,int potency=150,uint action=7428)
        =>CombatPetSettlementTests.Input(a,potency,action) with{Pet=new("summoner",action)};

    [TestCase(75)]
    [TestCase(50)]
    public void ResurrectionPenaltyPreservesPetDamageAtReducedMainStat(int percent)
    {
        var a = CombatAttributeProfile.Compose(Request());
        var skill = Input(a);
        var normal = CombatSmnPetSettlement.Damage(Contract(90), a.Numeric, a, skill, new(0,0,1));
        var weak = CombatSmnPetSettlement.Damage(Contract(90), CombatAttributeProfile.WithPrimaryPenalty(a,percent),
            a, skill, new(0,0,1), primaryPercent:percent);
        Assert.That(weak.Amount, Is.GreaterThan(0).And.LessThan(normal.Amount));
        Assert.That(weak.Steps["primaryAttributePercent"], Is.EqualTo(percent));
    }

    [TestCase(90,150,7428u,3428)] [TestCase(90,150,16519u,3428)]
    [TestCase(90,750,25852u,17169)] [TestCase(90,750,25853u,17169)] [TestCase(90,750,25854u,17169)]
    [TestCase(90,1300,7449u,29772)] [TestCase(90,1300,16518u,29772)]
    [TestCase(100,150,7428u,3699)] [TestCase(100,150,16519u,3699)] [TestCase(100,160,36993u,3940)]
    [TestCase(100,800,25852u,19732)] [TestCase(100,800,25853u,19732)] [TestCase(100,800,25854u,19732)]
    [TestCase(100,1300,7449u,32067)] [TestCase(100,1300,16518u,32067)] [TestCase(100,1500,36999u,37000)]
    public void IndependentCasterIntegerVectorsAndFourOutcomes(int level,int potency,uint action,int expected)
    {
        var a=CombatAttributeProfile.Compose(Request(level));var input=Input(a,potency,action);
        foreach(var (critical,direct) in new[]{(false,false),(true,false),(false,true),(true,true)})
        {
            var n=input with{Factors=[new("Searing Light",1.05m)],Falloff=action is 7428 or 16519 or 36993?1:.5m,
                CriticalRateBonus=critical?1:0,DirectRateBonus=direct?1:0};
            var hit=CombatSmnPetSettlement.Damage(Contract(level),a.Numeric,a,n,new(critical?0:.999m,direct?0:.999m,.973m));
            decimal amount=expected;
            if(critical)amount=decimal.Floor(amount*(1.4m+decimal.Floor(200m*(a.HitAttributes.CriticalHit-a.Numeric.BaseSub)/a.Numeric.LevelDiv)/1000));
            if(direct)amount=decimal.Floor(amount*1.25m);
            amount=decimal.Floor(amount*.973m);amount=decimal.Floor(amount*1.05m);amount=decimal.Floor(amount*n.Falloff);
            Assert.Multiple(()=>
            {
                Assert.That(hit.Steps["baseAmount"],Is.EqualTo(expected));Assert.That(hit.Amount,Is.EqualTo(amount));
                Assert.That(hit.EffectFlags,Is.EqualTo((critical?0x20:0)|(direct?0x40:0)));
                Assert.That(hit.Steps["petKind"],Is.EqualTo(4));Assert.That(hit.Steps["petMainStatScalar"],Is.EqualTo(.88m));
                Assert.That(hit.Steps["weaponJobModifier"],Is.EqualTo(100));
            });
        }
    }

    [TestCase(7428u, 150)]
    [TestCase(7449u, 1300)]
    [TestCase(16519u, 150)]
    [TestCase(16518u, 1300)]
    public void DsrDemiUsesUnmedicatedStatsWhenMedicineIsOnlyConfigured(uint action, int potency)
    {
        var attributes = CombatAttributeProfile.Compose(Request());
        var medicine = CombatMedicineProfile.FromSnapshot(attributes);
        var frame = new CombatAttributeTimeline(attributes, medicine).At(4);
        var input = Input(attributes, potency, action);
        var rolls = new CombatHitRolls(.999m, .999m, 1);
        var expected = CombatPetSettlement.Damage(Contract(90), attributes.Numeric, attributes, input, rolls);
        var result = CombatPetSettlement.Damage(Contract(90), frame.Attributes.Numeric, frame.Attributes, input, rolls, frame.Medicine);
        Assert.That(result.Amount, Is.EqualTo(expected.Amount));
        Assert.That(result.Steps, Is.EquivalentTo(expected.Steps));
        Assert.Throws<InvalidOperationException>(() => CombatPetSettlement.Damage(Contract(90), attributes.Numeric,
            attributes, input with { TinctureRequiresAttributeProfile = true }, rolls, medicine));
    }

    [TestCase(90)] [TestCase(100)]
    public void SameGearAcrossAllTribesAndPartyBonusesHasSamePetDamage(int level)
    {
        uint? expected=null;
        foreach(var party in new[]{0,5})foreach(var tribe in Enumerable.Range(1,16))
        {
            var a=CombatAttributeProfile.Compose(Request(level) with{PartyBonusPercent=party,TribeId=(uint)tribe});
            var hit=CombatSmnPetSettlement.Damage(Contract(level),a.Numeric,a,Input(a),new(.999m,.999m,1));
            expected??=hit.Amount;Assert.That(hit.Amount,Is.EqualTo(expected));
            Assert.That(hit.Steps["petMainStatBeforeScalar"],Is.EqualTo(level==90?2565:2615));
            Assert.That(hit.Steps["mainStat"],Is.EqualTo(level==90?2257:2301));
            Assert.That(hit.Steps["partyMainStatExcluded"],Is.EqualTo(a.PartyBonuses.GetValueOrDefault(4u)));
        }
    }

    [Test] public void UnknownOrIneligibleInputsCannotBecomePlayerRelativePetDamage()
    {
        var a=CombatAttributeProfile.Compose(Request());var input=Input(a);
        foreach(var bad in new[]{input with{Pet=null},input with{Pet=new("living-shadow",7428)},input with{Pet=new("summoner",36993)},
            input with{BasePotency=160,EffectivePotency=160},input with{Component="direct"},input with{PetModifier=false},
            input with{ForceCritical=true},input with{ForceDirect=true},input with{IndependentHitsRequired=true},
            input with{Factors=[new("PET",.8m)]},input with{TinctureRequiresAttributeProfile=true}})
            Assert.Throws<InvalidOperationException>(()=>CombatSmnPetSettlement.Damage(Contract(90),a.Numeric,a,bad,new(0,0,1)));
        Assert.Throws<InvalidOperationException>(()=>CombatSmnPetSettlement.Damage(Contract(100),a.Numeric,a,input,new(0,0,1)));
        Assert.Throws<InvalidOperationException>(()=>CombatSmnPetSettlement.Damage(Contract(90),a.Numeric,a,input,new(0,0,1),primaryPercent:75));
        Assert.Throws<InvalidOperationException>(()=>CombatPetSettlement.Damage(CombatPetSettlement.Level90,a.Numeric,a,input,new(0,0,1)));
        Assert.Throws<InvalidOperationException>(()=>CombatHitSettlement.Direct(a.Numeric,DirectFormula.CasterDamage,input,new(0,0,1)));
        Assert.Throws<InvalidOperationException>(()=>CombatSmnPetSettlement.Damage(Contract(90),a.Numeric,a,Input(a,750,25852) with{Falloff=.4m},new(0,0,1)));
    }

    [Test] public void SourceActionIdentityMustMatchBeforeSelection()
    {
        CombatSmnPetSettlement.ValidateAction(new("summoner",7428),"WYRMWAVE",7428,27);
        Assert.Throws<InvalidOperationException>(()=>CombatSmnPetSettlement.ValidateAction(new("summoner",7428),"SCARLET_FLAME",7428,27));
        Assert.Throws<InvalidOperationException>(()=>CombatSmnPetSettlement.ValidateAction(new("summoner",7428),"WYRMWAVE",7428,32));
    }
}
