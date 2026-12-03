using AnoMech.Core.Combat;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Tests.Core.Combat;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    private CombatJobModelBridge BunshinBridge(ObserveTransport observed,Func<CombatHitRolls> roll,int level=90,bool selected=true,CombatAttributeTimeline? timeline=null)
    {
        fake.BattleCharas.Player.ClassJob=30;transport.TryBind(game.Player!,out var player);
        var a=timeline?.At(0).Attributes??CombatAttributeProfile.Compose(CombatAttributeProfileTests.Request(30) with{Profile=level==90?CombatAttributeProfile.Dsr90:CombatAttributeProfile.Unsynced100});
        var s=a.HitAttributes;
        var model=new CombatJobModelBridge(engine.Dispatch,new BarrageTransport(observed,transport),id=>new(id,100,1),results.Add,"bunshin-numbers","NIN",player!,a.Numeric,DirectFormula.PhysicalDamage,
            new{criticalHit=s.CriticalHit,directHit=s.DirectHit,determination=s.Determination,skillSpeed=s.SkillSpeed,spellSpeed=s.SpellSpeed},nativeData:CombatJobNativeData.LoadEmbedded(),localPlayer:true,
            hitSettlement:new(level==90?CombatHitSettlement.Level90:CombatHitSettlement.Level100,s,()=>new(.999m,.999m,1),Timeline:timeline??new(a),
                BunshinProfileId:selected?level==90?CombatBunshinSettlement.Level90:CombatBunshinSettlement.Level100:null,BunshinRoll:selected?roll:null));
        bridges.Add(model);model.SetFriendlyParty([player!]);
        for(var i=0;i<10;i++){Assert.That(model.Press("SPINNING_EDGE","setup"+i,[target],nativeSequence:(ushort)(100+i)),Is.True);model.Advance(3);}
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(model.Resource("NINKI"),Is.EqualTo(50));
        Assert.That(model.Press("BUNSHIN","buff",[player!],healing:true,nativeSequence:180),Is.True);model.Advance(1);
        results.Clear();observed.Emitted.Clear();observed.Indices.Clear();return model;
    }
    private void FireBunshin(CombatJobModelBridge model,bool deferred=false)=>
        Assert.That(model.Press("SPINNING_EDGE","echo",[target],deferNative:deferred,nativeSequence:181),Is.True);
    private CombatResolutionResult[] BunshinHits()=>results.Where(r=>r.FormulaRevision==CombatBunshinSettlement.Revision&&r.State=="applied").ToArray();

    [TestCase(90)] [TestCase(100)]
    public void BunshinNativeHpAndNinkiFollowIndependentShadowConfirmation(int level)
    {
        var observed=new ObserveTransport(transport);var rolls=0;
        var model=BunshinBridge(observed,()=>{rolls++;return new(0,0,1);},level);
        var before=enemy.Health;FireBunshin(model);Assert.That(model.Resource("NINKI"),Is.EqualTo(5));
        model.Advance(.4);Assert.That(BunshinHits(),Is.Empty);Assert.That(rolls,Is.Zero);Assert.That(model.Resource("NINKI"),Is.EqualTo(5));
        var owner=results.Single(r=>r.State=="applied");Assert.That(owner.CalculationSteps!["critical"],Is.Zero);
        model.Advance(.091);Assert.That(model.Faulted,Is.False,model.Failure);
        var hit=BunshinHits().Single();Assert.That(rolls,Is.EqualTo(1));Assert.That(model.Resource("NINKI"),Is.EqualTo(10));
        Assert.That(model.Resource("BUNSHIN"),Is.EqualTo(4));Assert.That(hit.CalculationSteps!["critical"],Is.EqualTo(1));
        Assert.That(hit.CalculationSteps["direct"],Is.EqualTo(1));Assert.That(hit.ActionId,Is.EqualTo(17413));
        Assert.That(hit.GlobalSequence,Is.Not.EqualTo(owner.GlobalSequence));Assert.That(hit.NativeEmitterEntityId,Is.EqualTo(hit.SourceEntityId));
        Assert.That(hit.CalculationSteps["snapshotTime"],Is.EqualTo(31.089m).Within(.00000001m));
        Assert.That(hit.CalculationSteps["applicationTime"],Is.EqualTo(31.49m).Within(.00000001m));
        Assert.That(before-enemy.Health,Is.EqualTo(owner.AppliedDelta+hit.AppliedDelta));Assert.That(model.SettledPetHits,Is.EqualTo(1));
        Assert.That(observed.Emitted.Select(e=>e.SourceSequence),Is.EqualTo(new ushort[]{181,0}));
        model.CompleteInput("echo");FireBunshin(model);model.Advance(1);
        Assert.That(BunshinHits(),Has.Length.EqualTo(1));Assert.That(rolls,Is.EqualTo(1));Assert.That(model.Resource("NINKI"),Is.EqualTo(10));
    }

    [TestCase(false)] [TestCase(true)]
    public void BunshinNativeDeferredReleaseOrCancellationCannotGrantEarly(bool cancel)
    {
        var observed=new ObserveTransport(transport);var rolls=0;var model=BunshinBridge(observed,()=>{rolls++;return new(0,0,1);});
        FireBunshin(model,true);var before=enemy.Health;model.Advance(2);
        Assert.That(rolls,Is.Zero);Assert.That(enemy.Health,Is.EqualTo(before));Assert.That(model.Resource("NINKI"),Is.EqualTo(5));
        if(cancel)model.CancelInput("echo");else model.CompleteInput("echo");
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(BunshinHits().Length,Is.EqualTo(cancel?0:1));
        Assert.That(model.Resource("NINKI"),Is.EqualTo(cancel?5:10));
    }

    [TestCase("dead")] [TestCase("restored")] [TestCase("untargetable")] [TestCase("range")] [TestCase("denied")]
    public void BunshinNativeInvalidOrDeniedTargetDoesNotRollOrGrant(string reason)
    {
        var observed=new ObserveTransport(transport);var rolls=0;var model=BunshinBridge(observed,()=>{rolls++;return new(0,0,1);});
        FireBunshin(model);model.Advance(.4);
        if(reason is "dead" or "restored")enemy.ApplyDamage(enemy.Health,1);
        if(reason=="restored"){enemy.ClearRunState();enemy.SetTargetable(true);}
        if(reason=="untargetable")enemy.SetTargetable(false);
        if(reason=="range")fake.BattleCharas.ActorAt(enemy.Proxy!.Slot)!.Position+=new System.Numerics.Vector3(500,0,0);
        if(reason=="denied")transport.DamageAdmissionPolicy=(_,_,_,_)=>new(CombatDamageAdmissionState.Denied,"test","denied");
        var before=enemy.Health;model.Advance(1);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(rolls,Is.Zero);Assert.That(BunshinHits(),Is.Empty);
        Assert.That(enemy.Health,Is.EqualTo(before));Assert.That(model.Resource("NINKI"),Is.EqualTo(5));
    }

    [TestCase(false)] [TestCase(true)]
    public void BunshinNativeUncertainEmissionOrConfirmationNeverGrantsOrReplays(bool emit)
    {
        var observed=new ObserveTransport(transport);var rolls=0;var model=BunshinBridge(observed,()=>{rolls++;return new(0,0,1);});
        FireBunshin(model);model.Advance(.4);
        if(emit)observed.AfterEmit=()=>throw new InvalidOperationException("Injected Bunshin emission uncertainty");else observed.FailConfirm=true;
        model.Advance(.1);
        Assert.That(model.Faulted,Is.True);Assert.That(BunshinHits(),Is.Empty);Assert.That(rolls,Is.EqualTo(1));
        Assert.That(model.Resource("NINKI"),Is.EqualTo(5));Assert.That(results.Single(r=>r.State=="partial").ResponseEmissionStarted,Is.True);
        Assert.Throws<InvalidOperationException>(()=>model.CompleteInput("echo"));Assert.That(observed.Emitted,Has.Count.EqualTo(2));
    }

    [Test] public void BunshinNativeLethalHitStillConfirmsItsSingleNinkiGrant()
    {
        var observed=new ObserveTransport(transport);var model=BunshinBridge(observed,()=>new(.999m,.999m,1));FireBunshin(model);model.Advance(.4);
        fake.BattleCharas.ActorAt(enemy.Proxy!.Slot)!.Health=17;model.Advance(.1);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(BunshinHits().Single().AppliedDelta,Is.EqualTo(17));
        Assert.That(enemy.Health,Is.Zero);Assert.That(model.Resource("NINKI"),Is.EqualTo(10));
    }

    [TestCase("admission")] [TestCase("target")] [TestCase("source")]
    public void BunshinNativeChangedStateDuringEmissionCannotApplyHpOrGrant(string change)
    {
        var observed=new ObserveTransport(transport);var model=BunshinBridge(observed,()=>new(.999m,.999m,1));
        FireBunshin(model);model.Advance(.4);var before=enemy.Health;
        observed.AfterEmit=()=>{
            if(change=="admission")transport.DamageAdmissionPolicy=(_,_,_,_)=>new(CombatDamageAdmissionState.Denied,"test","changed after emit");
            if(change=="target")enemy.SetTargetable(false);
            if(change=="source")fake.BattleCharas.Player.Health=0;
        };
        model.Advance(.1);Assert.That(model.Faulted,Is.True);Assert.That(BunshinHits(),Is.Empty);
        Assert.That(enemy.Health,Is.EqualTo(before));Assert.That(model.Resource("NINKI"),Is.EqualTo(5));
        Assert.That(results.Single(r=>r.State=="partial").ResponseEmissionStarted,Is.True);
    }

    [Test] public void BunshinNativeUsesLaterAttributeFrameAndRetainsItAcrossFoodExpiry()
    {
        var food=CombatAttributeRules.Embedded.Consumables.First(c=>c.Kind=="food"&&c.Parameters.Any(p=>p.Stat==44&&p.MaxHQ>=60));
        var frames=new CombatAttributeTimeline(CombatAttributeProfileTests.Request(30),[new(31.05,new(food.ItemId,true)),new(31.1,null)]);
        var observed=new ObserveTransport(transport);var model=BunshinBridge(observed,()=>new(.999m,.999m,1),timeline:frames);
        FireBunshin(model);model.Advance(1);Assert.That(model.Faulted,Is.False,model.Failure);
        var pet=BunshinHits().Single();var owner=results.Single(r=>r.State=="applied"&&r.ActionId==2240);
        Assert.That(pet.CalculationSteps!["determinationStat"],Is.EqualTo(frames.At(31.089).Attributes.Numeric.Determination));
        Assert.That(pet.CalculationSteps["determinationStat"],Is.GreaterThan(owner.CalculationSteps!["determinationStat"]));
        Assert.That(frames.At(31.49).Attributes.Numeric.Determination,Is.EqualTo(owner.CalculationSteps["determinationStat"]));
    }

    [Test] public void BunshinNativeOwnerDeathAndRevivalRetiresPendingShadow()
    {
        var observed=new ObserveTransport(transport);var model=BunshinBridge(observed,()=>throw new InvalidOperationException("Retired shadow roll"));
        FireBunshin(model);model.Advance(.4);var before=enemy.Health;
        var hp=fake.BattleCharas.Player.Health;fake.BattleCharas.Player.Health=0;model.Advance(.01);fake.BattleCharas.Player.Health=hp;model.Advance(1,false);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(BunshinHits(),Is.Empty);Assert.That(enemy.Health,Is.EqualTo(before));
    }

    [TestCase(90)] [TestCase(100)]
    public void BunshinUnselectedNativePathKeepsCombinedDeferredReference(int level)
    {
        var observed=new ObserveTransport(transport);var model=BunshinBridge(observed,()=>throw new InvalidOperationException("Unselected RNG"),level,false);
        FireBunshin(model);Assert.That(model.Resource("NINKI"),Is.EqualTo(10));model.Advance(1);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(BunshinHits(),Is.Empty);
        Assert.That(observed.Emitted,Has.Count.EqualTo(1));Assert.That(model.DeferredNumericComponents["pet"],Is.EqualTo(1));
    }

    [Test] public void BunshinNativeSnapshotsPartyEffectsAfterOwnerCastAndBeforeApplication()
    {
        var observed=new ObserveTransport(transport);var model=BunshinBridge(observed,()=>new(.999m,.999m,1));
        model.SetPartyEffects([new(1878,1,31.05,31.1,null)]);FireBunshin(model);model.Advance(1);
        Assert.That(model.Faulted,Is.False,model.Failure);var pet=BunshinHits().Single();
        Assert.That(pet.NominalAmount,Is.EqualTo(decimal.Floor(pet.CalculationSteps!["baseAmount"]*1.06m)));
        var owner=results.Single(r=>r.State=="applied"&&r.ActionId==2240);
        Assert.That(owner.NominalAmount,Is.EqualTo(owner.CalculationSteps!["baseAmount"]));
    }
}
