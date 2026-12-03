using AnoMech.Core.Combat;

namespace AnoMech.Tests;

public sealed class CombatHealerBarrierTests
{
    private CombatHealerBarrierRules rules=null!;
    private CombatHealerBarrierEffects effects=null!;
    private CombatShieldActor source,target,other;
    private readonly Guid world=Guid.NewGuid();
    private static CombatShieldContext Empty=>new(true,Array.Empty<CombatShieldKey>(),"Explicit empty shield census fixture");
    [SetUp] public void Setup()
    {
        rules=CombatHealerBarrierRules.LoadEmbedded();effects=new(rules);effects.Reset(world,1);
        source=new(world,1,Guid.NewGuid(),1);target=new(world,1,Guid.NewGuid(),2);other=new(world,1,Guid.NewGuid(),3);
    }
    [TestCase(28u,185u,80,1250u)]
    [TestCase(28u,185u,90,1800u)]
    [TestCase(28u,186u,80,1150u)]
    [TestCase(28u,186u,90,1600u)]
    [TestCase(28u,37013u,100,1800u)]
    [TestCase(28u,37015u,100,1800u)]
    [TestCase(28u,37016u,100,1800u)]
    [TestCase(40u,24291u,80,1250u)]
    [TestCase(40u,24291u,90,1800u)]
    [TestCase(40u,24292u,80,2300u)]
    [TestCase(40u,24292u,90,3200u)]
    [TestCase(40u,37034u,100,3600u)]
    public void RatiosFollowTheInstalledConditionalLevelDescription(uint job,uint action,int level,uint expected)
    {
        var result=rules.Calculate(rules.Profile,job,action,level,1000,false,false)!;
        Assert.That(result.TotalHealing,Is.EqualTo(1000));Assert.That(result.Barriers.Single().Amount,Is.EqualTo(expected));
    }
    [TestCase(28u,185u,1918u)] [TestCase(40u,24291u,2608u)]
    public void CriticalSingleTargetShieldsAddASeparateBarrierWithoutCritMultiplyingAgain(uint job,uint action,uint extra)
    {
        var result=rules.Calculate(rules.Profile,job,action,90,1000,true,false)!;
        Assert.That(result.Barriers,Has.Count.EqualTo(2));Assert.That(result.Barriers.Select(b=>b.Amount),Is.All.EqualTo(1800));
        Assert.That(result.Barriers.Any(b=>b.Status==extra),Is.True);
    }
    [TestCase(185u,false,2800u)] [TestCase(185u,true,4600u)]
    [TestCase(186u,true,2600u)] [TestCase(37015u,true,4600u)] [TestCase(37016u,true,2800u)]
    public void EmergencyTacticsConvertsTheWouldBeBarriersIntoTheSingleHealingAmount(uint action,bool critical,uint expected)
    {
        var result=rules.Calculate(rules.Profile,28,action,100,1000,critical,true)!;
        Assert.That(result.TotalHealing,Is.EqualTo(expected));Assert.That(result.Barriers,Is.Empty);
    }
    [Test] public void UnsupportedVersionsJobsLevelsAndOverflowDoNotProduceGuessedEffects()
    {
        Assert.That(rules.Calculate("unreviewed",28,185,90,1000,false,false),Is.Null);
        Assert.That(rules.Calculate(rules.Profile,36,185,90,1000,false,false),Is.Null);
        Assert.That(rules.Calculate(rules.Profile,28,37015,90,1000,false,false),Is.Null);
        Assert.That(rules.Calculate(rules.Profile,40,24291,90,1000,false,true),Is.Null);
        Assert.That(rules.Calculate(rules.Profile,28,185,90,uint.MaxValue,true,true),Is.Null);
    }
    [Test]public void LegacyEightRulesAreRetainedAlongsideTheAdditiveCurrentProfile()
    {
        var legacy=CombatHealerBarrierRules.LoadLegacy();Assert.That(legacy.Count,Is.EqualTo(8));Assert.That(rules.Count,Is.EqualTo(9));
        foreach(var (job,action) in new[]{(28u,185u),(28u,186u),(28u,37013u),(28u,37015u),(28u,37016u),(40u,24291u),(40u,24292u),(40u,37034u)})
        foreach(var level in new[]{70,80,90,100})foreach(var crit in new[]{false,true})
        {
            var old=legacy.Calculate(legacy.Profile,job,action,level,1234,crit,false);var current=rules.Calculate(rules.Profile,job,action,level,1234,crit,false);
            Assert.That(current==null,Is.EqualTo(old==null));if(old==null)continue;
            Assert.That(current!.TotalHealing,Is.EqualTo(old.TotalHealing));Assert.That(current.Barriers,Is.EqualTo(old.Barriers));
        }
        Assert.That(legacy.Calculate(legacy.Profile,40,24310,90,1000,false,false),Is.Null);
        Assert.That(rules.Calculate(rules.Profile,40,24310,90,1000,false,false)!.Barriers.Single().Amount,Is.EqualTo(1000));
    }
    private CombatHealerBarrierPlan Prepare(CombatShieldActor recipient,Guid execution,bool critical=false,bool emergency=false)=>
        effects.Prepare(execution,source,recipient,28,185,90,1000,critical,emergency,0,Empty)!;
    private static CombatResolutionResult Confirm(CombatHealerBarrierPlan plan,uint effective=0)=>new(plan.Execution,"applied","Synthetic confirmed-healing fixture",
        plan.Amount.TotalHealing,effective,1000,1000+effective,123,true,ActionId:plan.Amount.Action,SourceEntityId:plan.Source.EntityId,TargetEntityId:plan.Target.EntityId);
    [Test] public void TwoRecipientsHaveIndependentBarriersAndExplicitAbsorptionWithoutLosingOverheal()
    {
        var execution=Guid.NewGuid();var first=Prepare(target,execution,true);var second=Prepare(other,execution);
        Assert.That(effects.CommitAfterHealing(first,Confirm(first),1).State,Is.EqualTo("registered"));
        Assert.That(effects.CommitAfterHealing(second,Confirm(second,500),1).State,Is.EqualTo("registered"));
        Assert.That(effects.Snapshot(target).Sum(b=>b.RemainingHp),Is.EqualTo(3600));
        var keys=effects.Snapshot(target).Select(b=>b.Key).OrderByDescending(k=>k.StatusId).ToArray();
        var quote=effects.PrepareAbsorption(target,2000,2,new(true,keys,"Complete synthetic target census"),keys,"Explicit synthetic absorption order")!;
        var consumed=effects.Consume(Guid.NewGuid(),quote);
        Assert.That(consumed.Absorbed,Is.EqualTo(2000));Assert.That(effects.Snapshot(target).Sum(b=>b.RemainingHp),Is.EqualTo(1600));
        Assert.That(effects.Snapshot(other).Single().RemainingHp,Is.EqualTo(1800));
    }
    [Test] public void ConfirmedHealingAndRegistrationAreExactlyOnceAndCannotBeRebound()
    {
        var plan=Prepare(target,Guid.NewGuid(),true);var result=effects.CommitAfterHealing(plan,Confirm(plan),1);
        Assert.That(effects.CommitAfterHealing(plan,Confirm(plan),1),Is.EqualTo(result));
        Assert.That(effects.Snapshot(target),Has.Count.EqualTo(2));
        Assert.That(effects.Prepare(plan.Execution,source,target,28,185,90,2000,false,false,1,Empty),Is.Null);
    }
    [Test] public void PartialNativeHealingIsRetainedWithoutRegisteringOrRetryingShields()
    {
        var plan=Prepare(target,Guid.NewGuid());
        var result=effects.CommitAfterHealing(plan,Confirm(plan) with {State="partial"},1);
        Assert.That(result.State,Is.EqualTo("uncertain"));Assert.That(effects.Snapshot(target),Is.Empty);
        Assert.That(effects.CommitAfterHealing(plan,Confirm(plan),1),Is.EqualTo(result));
    }
    [Test] public void ForeignActorGenerationUnknownCensusAndResetCannotLeakEffects()
    {
        Assert.That(effects.Prepare(Guid.NewGuid(),source with {Generation=0},target,28,185,90,1000,false,false,0,Empty),Is.Null);
        Assert.That(effects.Prepare(Guid.NewGuid(),source,target,28,185,90,1000,false,false,0,Empty with {Complete=false}),Is.Null);
        var plan=Prepare(target,Guid.NewGuid());effects.Reset(world,1);
        Assert.That(effects.CommitAfterHealing(plan,Confirm(plan),1).State,Is.EqualTo("rejected"));Assert.That(effects.Snapshot(target),Is.Empty);
    }
    [Test] public void ExistingOtherCasterBarrierIsPreservedUntilAnOverwritePolicyIsReviewed()
    {
        var plan=Prepare(target,Guid.NewGuid());effects.CommitAfterHealing(plan,Confirm(plan),1);
        var keys=effects.Snapshot(target).Select(b=>b.Key).ToArray();
        Assert.That(effects.Prepare(Guid.NewGuid(),source with {InstanceId=Guid.NewGuid()},target,40,24291,90,2000,false,false,2,
            new(true,keys,"Known existing Scholar barrier")),Is.Null);
        Assert.That(effects.Snapshot(target).Single().RemainingHp,Is.EqualTo(1800));
    }
    [Test] public void EmergencyTacticsUsesOneConfirmedHealAndLeavesAnExistingBarrierIntact()
    {
        var first=Prepare(target,Guid.NewGuid());effects.CommitAfterHealing(first,Confirm(first),1);
        var keys=effects.Snapshot(target).Select(b=>b.Key).ToArray();
        var converted=effects.Prepare(Guid.NewGuid(),source,target,28,185,90,1000,true,true,2,new(true,keys,"Existing owned barrier"))!;
        Assert.That(converted.Amount.TotalHealing,Is.EqualTo(4600));
        Assert.That(effects.CommitAfterHealing(converted,Confirm(converted,500),3).State,Is.EqualTo("registered"));
        Assert.That(effects.Snapshot(target).Single().RemainingHp,Is.EqualTo(1800));
    }
    [Test] public void AnotherSuccessfulApplicationInvalidatesAnOlderTargetCensus()
    {
        var earlier=Prepare(target,Guid.NewGuid());var newer=Prepare(target,Guid.NewGuid(),true);
        effects.CommitAfterHealing(newer,Confirm(newer),1);
        Assert.That(effects.CommitAfterHealing(earlier,Confirm(earlier),2).State,Is.EqualTo("rejected"));
        Assert.That(effects.Snapshot(target).Sum(b=>b.RemainingHp),Is.EqualTo(3600));
    }
    [Test] public void CriticalBarrierRegistrationIsAtomicWhenCapacityCannotHoldBothStatuses()
    {
        var ledger=new CombatShieldLedger(1);ledger.Reset(world,1);
        var key=new CombatShieldKey(target,source.InstanceId,297);
        var registrations=new[]{new CombatShieldRegistration(key,1800,30,CombatShieldReplacement.RejectExisting,"fixture"),
            new CombatShieldRegistration(key with {StatusId=1918},1800,30,CombatShieldReplacement.RejectExisting,"fixture")};
        Assert.That(ledger.RegisterBatch(registrations,0),Is.False);Assert.That(ledger.Snapshot(target),Is.Empty);
    }
}
