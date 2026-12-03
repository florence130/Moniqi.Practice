using AnoMech.Core.Combat;

namespace AnoMech.Tests;

public sealed class CombatBarrageSettlementTests
{
    private static CombatNumericProfile Profile=>new("2026.10.06.0000.0000","independent arrow vector",90,390,400,1900,2593,120,115,195,1883,400,false,1);
    private static CombatHitInput Input=>new(CombatHitSettlement.Level90,1,"direct",260,0,260,[new("barrage",3)],1,0,0,false,false,true,true,false,true,false,0,1,2.47,new(2082,1506,1883,400,400));
    [Test] public void EachArrowHasItsOwnKnownFormulaIntegerFloorsAndOutcome()
    {
        var rolls=new Queue<CombatHitRolls>([new(.99m,.99m,1),new(0,.99m,1),new(0,0,1)]);
        var hits=CombatBarrageSettlement.Calculate(Profile,Input,()=>rolls.Dequeue(),null,100);
        Assert.That(hits.Select(h=>h.Amount),Is.EqualTo(new uint[]{5682,8960,11200}));Assert.That(rolls,Is.Empty);
        Assert.That(hits.Select(h=>h.Steps["applicationTime"]),Is.EqualTo(new[]{2.47m,2.604m,2.737m}));
        Assert.That(hits.All(h=>h.Steps["baseAmount"]==5682),Is.True);
    }
    [Test] public void CompositeMarkerCannotHideOtherUnsupportedComponents()
    {
        foreach(var input in new[]{Input with{IndependentHitsRequired=false},Input with{Factors=[]},Input with{Factors=[new("barrage",3),new("barrage",3)]},
            Input with{PetModifier=true},Input with{BasePotency=300,EffectivePotency=300},Input with{Falloff=.5m},Input with{Component="periodic"},Input with{AdditivePotency=1}})
            Assert.Throws<InvalidOperationException>(()=>CombatBarrageSettlement.Calculate(Profile,input,()=>new(.99m,.99m,1),null,100));
    }
    [Test] public void ContractRequiresMatchingNumericLevelAndBardOwner()
    {
        Assert.DoesNotThrow(()=>CombatBarrageSettlement.ValidateProfile(CombatBarrageSettlement.Level90,CombatHitSettlement.Level90,Profile,"BRD"));
        Assert.Throws<InvalidOperationException>(()=>CombatBarrageSettlement.ValidateProfile(CombatBarrageSettlement.Level100,CombatHitSettlement.Level90,Profile,"BRD"));
        Assert.Throws<InvalidOperationException>(()=>CombatBarrageSettlement.ValidateProfile(CombatBarrageSettlement.Level90,CombatHitSettlement.Level90,Profile,"MCH"));
    }
}
