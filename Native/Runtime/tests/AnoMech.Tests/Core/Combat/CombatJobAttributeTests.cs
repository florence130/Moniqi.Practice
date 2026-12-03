using AnoMech.Core.Combat;
using AttributeTests=AnoMech.Tests.Core.Combat.CombatAttributeProfileTests;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    public static IEnumerable<uint> AttributeJobs=>CombatJobCatalog.Jobs.Select(j=>j.JobId);
    private CombatJobModelBridge AttributeBridge(uint job,ObserveTransport observed,out CombatMedicineProfile medicine,CombatAttributeTimeline? timeline=null)
    {
        var identity=CombatJobCatalog.Find(job)!;fake.BattleCharas.Player.ClassJob=(byte)job;transport.TryBind(game.Player!,out var token);
        var request=AttributeTests.Request(job) with{PartyBonusPercent=5};
        var primary=CombatAttributeRules.Embedded.Jobs.Single(j=>j.JobId==job).PrimaryStat;
        medicine=CombatMedicineProfile.Create(request,new(primary switch{1=>39727u,2=>39728u,4=>39730u,5=>39731u,_=>throw new InvalidOperationException()},true));
        var baseline=timeline?.Frames[0].Attributes??medicine.Baseline;var stats=baseline.HitAttributes;
        var model=new CombatJobModelBridge(engine.Dispatch,observed,id=>new(id,100,1),results.Add,"attributes-"+identity.Key,identity.Key,token!,baseline.Numeric,
            primary is 4 or 5?DirectFormula.CasterDamage:DirectFormula.PhysicalDamage,
            new{criticalHit=stats.CriticalHit,directHit=stats.DirectHit,determination=stats.Determination,skillSpeed=stats.SkillSpeed,spellSpeed=stats.SpellSpeed},
            localPlayer:true,hitSettlement:new(CombatHitSettlement.Level90,stats,()=>new(.999m,.999m,1),timeline==null?medicine:null,timeline));
        bridges.Add(model);return model;
    }

    [TestCaseSource(nameof(AttributeJobs))]
    public void AllJobsUseComposedAttributesThroughConfirmedNativeSettlement(uint job)
    {
        var observed=new ObserveTransport(transport);var model=AttributeBridge(job,observed,out var medicine);
        var key=CombatJobCatalog.Find(job)!.Key;
        var action=engine.Dispatch(new{op="catalog"}).GetProperty("jobs").EnumerateArray().Single(j=>j.GetProperty("job").GetString()==key).GetProperty("probeAction").GetString()!;
        var before=enemy.Health;
        Assert.That(model.Press(action,"attributes",[target],deferNative:true,nativeSequence:98),Is.True);
        model.Advance(5);Assert.That(enemy.Health,Is.EqualTo(before));Assert.That(model.CompleteInput("attributes"),Is.True);model.Advance(1);
        Assert.That(model.Faulted,Is.False,model.Failure);
        var receipt=results.Single(r=>r.FormulaRevision==CombatHitSettlement.Revision);
        Assert.That(receipt.CalculationSteps!["mainStat"],Is.EqualTo(medicine.Baseline.Numeric.MainStat));
        Assert.That(receipt.CalculationSteps["medicineMainStatBonus"],Is.Zero);
        Assert.That(before-enemy.Health,Is.EqualTo(receipt.NominalAmount));Assert.That(model.SettledDirectHits,Is.EqualTo(1));
    }

    [Test]
    public void ExpiredMedicineStillAppliesToEarlierSourceSnapshotButNotNextHit()
    {
        var model=AttributeBridge(22,new ObserveTransport(transport),out var medicine);
        // Seed the source-only consumable; this does not claim a native item-input owner.
        var potion=engine.Dispatch(new{op="press",id="attributes-DRG",action="TINCTURE",sequence="source-medicine"});
        Assert.That(potion.GetProperty("accepted").GetBoolean(),Is.True);
        model.Advance(29.9);Assert.That(model.Press("TRUE_THRUST","before-expiry",[target],deferNative:true,nativeSequence:99),Is.True);
        model.Advance(2);Assert.That(model.Resource("TINCTURE"),Is.Zero);Assert.That(model.CompleteInput("before-expiry"),Is.True);
        Assert.That(model.Faulted,Is.False,model.Failure);
        var first=results.Single(r=>r.FormulaRevision==CombatHitSettlement.Revision);
        Assert.That(first.CalculationSteps!["medicineMainStatBonus"],Is.EqualTo(262));
        Assert.That(first.CalculationSteps["snapshotTime"],Is.LessThan(30));Assert.That(first.CalculationSteps["applicationTime"],Is.GreaterThan(30));
        model.Advance(1);Assert.That(model.Press("TRUE_THRUST","after-expiry",[target],deferNative:true,nativeSequence:100),Is.True);
        model.Advance(2);Assert.That(model.CompleteInput("after-expiry"),Is.True);
        var second=results.Last(r=>r.FormulaRevision==CombatHitSettlement.Revision);
        Assert.That(second.CalculationSteps!["medicineMainStatBonus"],Is.Zero);Assert.That(model.SettledDirectHits,Is.EqualTo(2));
    }

    [TestCaseSource(nameof(AttributeJobs))]
    public void ActualDsrConstantContextUsesConfirmedSourceHitAndNativeAmount(uint job)
    {
        var context=CombatActualDsrProfile.Create(CombatAttributeProfile.Compose(AttributeTests.Request(job) with{PartyBonusPercent=5}));
        var model=AttributeBridge(job,new ObserveTransport(transport),out _,new CombatAttributeTimeline(context.Attributes));
        var action=engine.Dispatch(new{op="catalog"}).GetProperty("jobs").EnumerateArray()
            .Single(j=>j.GetProperty("job").GetString()==CombatJobCatalog.Find(job)!.Key).GetProperty("probeAction").GetString()!;
        var before=enemy.Health;
        Assert.That(model.Press(action,"actual-runtime-context",[target],deferNative:true,nativeSequence:104),Is.True);
        model.Advance(5);Assert.That(enemy.Health,Is.EqualTo(before));
        Assert.That(model.CompleteInput("actual-runtime-context"),Is.True);model.Advance(1);
        Assert.That(model.Faulted,Is.False,model.Failure);
        var hit=results.Single(r=>r.FormulaRevision==CombatHitSettlement.Revision);
        Assert.Multiple(()=>
        {
            Assert.That(hit.CalculationSteps!["mainStat"],Is.EqualTo(context.Attributes.Numeric.MainStat));
            Assert.That(hit.CalculationSteps["medicineMainStatBonus"],Is.Zero);
            Assert.That(before-enemy.Health,Is.EqualTo(hit.NominalAmount));
            Assert.That(model.SettledDirectHits,Is.EqualTo(1));
        });
    }

    [TestCaseSource(nameof(AttributeJobs))]
    public void FoodExpiryChangesAllJobFutureHitsWithoutReplacingJobState(uint job)
    {
        var food=CombatAttributeRules.Embedded.Consumables.First(c=>c.Kind=="food"&&c.Parameters.Any(p=>p.Stat==27&&p.MaxHQ>=60));
        var request=AttributeTests.Request(job) with{Food=new(food.ItemId,true)};
        var timeline=new CombatAttributeTimeline(request,[new(.1,null)]);
        var model=AttributeBridge(job,new ObserveTransport(transport),out _,timeline);
        var key=CombatJobCatalog.Find(job)!.Key;
        var action=engine.Dispatch(new{op="catalog"}).GetProperty("jobs").EnumerateArray().Single(j=>j.GetProperty("job").GetString()==key).GetProperty("probeAction").GetString()!;
        model.Advance(1);Assert.That(model.Press(action,"after-food",[target],deferNative:true,nativeSequence:102),Is.True);
        model.Advance(5);Assert.That(model.CompleteInput("after-food"),Is.True);model.Advance(1);
        Assert.That(model.Faulted,Is.False,model.Failure);
        var receipt=results.Single(r=>r.FormulaRevision==CombatHitSettlement.Revision);
        var crit=timeline.At(1).Attributes.HitAttributes.CriticalHit;
        Assert.That(receipt.CalculationSteps!["criticalChance"],Is.EqualTo(.05m+decimal.Floor(200m*(crit-400)/1900)/1000));
        Assert.That(model.SettledDirectHits,Is.EqualTo(1));
    }

    [Test]
    public void DelayedHitKeepsItsFoodSnapshotAfterCurrentAttributesChange()
    {
        var food=CombatAttributeRules.Embedded.Consumables.First(c=>c.Kind=="food"&&c.Parameters.Any(p=>p.Stat==27&&p.MaxHQ>=60));
        var timeline=new CombatAttributeTimeline(AttributeTests.Request() with{Food=new(food.ItemId,true)},[new(.1,null)]);
        var model=AttributeBridge(22,new ObserveTransport(transport),out _,timeline);
        Assert.That(model.Press("TRUE_THRUST","before-food",[target],deferNative:true,nativeSequence:103),Is.True);
        model.Advance(3);Assert.That(model.CompleteInput("before-food"),Is.True);
        var receipt=results.Single(r=>r.FormulaRevision==CombatHitSettlement.Revision);var crit=timeline.At(0).Attributes.HitAttributes.CriticalHit;
        Assert.That(receipt.CalculationSteps!["criticalChance"],Is.EqualTo(.05m+decimal.Floor(200m*(crit-400)/1900)/1000));
        Assert.That(timeline.At(3).Attributes.HitAttributes.CriticalHit,Is.LessThan(crit));
        Assert.That(receipt.CalculationSteps["applicationTime"],Is.GreaterThan(.1m));
    }
}
