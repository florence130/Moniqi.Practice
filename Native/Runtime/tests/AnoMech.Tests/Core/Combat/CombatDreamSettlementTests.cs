using AnoMech.Core.Combat;

namespace AnoMech.Tests;

public sealed class CombatDreamSettlementTests
{
    private static CombatNumericProfile Profile=>new("2026.10.06.0000.0000","independent NIN hit vector",90,390,400,1900,2593,120,110,195,1883,400,false,1);
    private static CombatHitInput Input=>new(CombatHitSettlement.Level90,1,"direct",180,0,180,[],1,0,0,false,false,true,true,false,true,false,0,0,.713,new(2082,1506,1883,400,400));

    [Test] public void DreamFloorsEachHitBeforeItsSeparateOutcome()
    {
        var rolls=new Queue<CombatHitRolls>([new(.99m,.99m,1),new(0,.99m,1),new(0,0,1)]);
        var hits=CombatDreamSettlement.Calculate(Profile,Input,()=>rolls.Dequeue(),null,100);
        // Independently computed rational reference: 180 potency, DEX2593, DET1883, WD120, job110.
        Assert.That(hits.Select(h=>h.Amount),Is.EqualTo(new uint[]{3884,6125,7656}));Assert.That(rolls,Is.Empty);
        Assert.That(hits.Select(h=>h.Steps["applicationTime"]),Is.EqualTo(new[]{.713m,.847m,.98m}));
        Assert.That(hits.All(h=>h.Steps["baseAmount"]==3884),Is.True);
    }

    [Test] public void DreamCannotAcceptAggregatePetOrAlteredTimingInputs()
    {
        foreach(var input in new[]{Input with{IndependentHitsRequired=false},Input with{Factors=[new("barrage",3)]},
            Input with{PetModifier=true},Input with{BasePotency=540,EffectivePotency=540},Input with{Falloff=.5m},
            Input with{Component="periodic"},Input with{AdditivePotency=1},Input with{ApplicationTime=.98}})
            Assert.Throws<InvalidOperationException>(()=>CombatDreamSettlement.Calculate(Profile,input,()=>new(.99m,.99m,1),null,100));
    }

    [Test] public void DreamContractRequiresMatchingNinjaAndLevel()
    {
        Assert.DoesNotThrow(()=>CombatDreamSettlement.ValidateProfile(CombatDreamSettlement.Level90,CombatHitSettlement.Level90,Profile,"NIN"));
        Assert.Throws<InvalidOperationException>(()=>CombatDreamSettlement.ValidateProfile(CombatDreamSettlement.Level100,CombatHitSettlement.Level90,Profile,"NIN"));
        Assert.Throws<InvalidOperationException>(()=>CombatDreamSettlement.ValidateProfile(CombatDreamSettlement.Level90,CombatHitSettlement.Level90,Profile,"BRD"));
    }
}
