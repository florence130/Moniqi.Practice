using AnoMech.Core.Combat;
using AnoMech.Tests.Core.Combat;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    [TestCase(21u,"WAR","UPHEAVAL",90,true,400)]
    [TestCase(21u,"WAR","UPHEAVAL",90,false,420)]
    [TestCase(21u,"WAR","UPHEAVAL",100,true,420)]
    [TestCase(37u,"GNB","BLASTING_ZONE",90,true,720)]
    [TestCase(37u,"GNB","BLASTING_ZONE",90,false,800)]
    [TestCase(37u,"GNB","BLASTING_ZONE",100,true,800)]
    [TestCase(22u,"DRG","SECOND_WIND",90,true,500)]
    [TestCase(22u,"DRG","SECOND_WIND",90,false,600)]
    [TestCase(22u,"DRG","SECOND_WIND",100,true,800)]
    [TestCase(22u,"DRG","SECOND_WIND",100,false,600)]
    public void CnPotencyContractReachesNativeSettlementWithoutChangingUnselectedPaths(uint job,string key,string action,int level,bool selected,int expected)
    {
        fake.BattleCharas.Player.ClassJob=(byte)job;
        transport.TryBind(game.Player!,out var token);
        var request=CombatAttributeProfileTests.Request(job);
        if(level==100)request=request with{Profile=CombatAttributeProfile.Unsynced100};
        var attributes=CombatAttributeProfile.Compose(request);
        var stats=attributes.HitAttributes;
        var healing=action=="SECOND_WIND";
        var cn=selected?$"cn-2026.10.06-potencies{level}-v1":null;
        var model=new CombatJobModelBridge(engine.Dispatch,transport,id=>new(id,100,1),results.Add,"cn-potency",key,token!,attributes.Numeric,DirectFormula.PhysicalDamage,
            new{criticalHit=stats.CriticalHit,directHit=stats.DirectHit,determination=stats.Determination,skillSpeed=stats.SkillSpeed,spellSpeed=stats.SpellSpeed},localPlayer:true,
            hitSettlement:new(level==90?CombatHitSettlement.Level90:CombatHitSettlement.Level100,stats,()=>new(.999m,.999m,1),
                HealingProfileId:level==90?CombatHealingSettlement.Level90:CombatHealingSettlement.Level100,HealingRoll:()=>new(.999m,1),CnPotencyProfileId:cn));
        bridges.Add(model);
        Assert.That(model.Press(action,"sample",[healing?token!:target],healing:healing,deferNative:true,nativeSequence:299),Is.True);
        model.Advance(1);model.CompleteInput("sample");model.Advance(2);
        Assert.That(model.Faulted,Is.False,model.Failure);
        var hit=results.Single(r=>r.FormulaRevision==(healing?CombatHealingSettlement.Revision:CombatHitSettlement.Revision));
        Assert.That(hit.CalculationSteps!["effectivePotency"],Is.EqualTo(expected));
        Assert.That(hit.NominalAmount,Is.GreaterThan(0));
        if(selected)Assert.That(hit.Calibration,Does.Contain(cn));
        else Assert.That(hit.Calibration,Does.Not.Contain("potencies"));
    }
}
