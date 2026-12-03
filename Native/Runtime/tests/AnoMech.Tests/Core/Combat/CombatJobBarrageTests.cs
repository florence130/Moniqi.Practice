using AnoMech.Core.Combat;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Tests.Core.Combat;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    private sealed class BarrageTransport(ObserveTransport observed,OwnedWorldCombatTransport owned):ICombatResolutionTransport,ICombatDamageAdmissionTransport,ICombatSourceLifeObserver,ICombatJobStateTransport
    {
        public bool IsFrameworkThread=>observed.IsFrameworkThread;
        public bool Ready=>observed.Ready;
        public void SynchronizeJobState(CombatActorToken source,string job,System.Text.Json.JsonElement state,CombatJobNativeData data,IReadOnlyDictionary<int,CombatActorToken> enemies,IReadOnlyDictionary<string,IReadOnlyList<CombatActorToken>> friends)=>owned.SynchronizeJobState(source,job,state,data,enemies,friends);
        public void ClearJobState(CombatActorToken source)=>owned.ClearJobState(source);
        public bool TryRead(CombatActorToken token,out CombatActorState? actor,out string reason)=>observed.TryRead(token,out actor,out reason);
        public uint Emit(CombatActorToken source,ActionEffectData action)=>observed.Emit(source,action);
        public uint ApplyDamage(CombatActorToken target,uint amount,uint action)=>observed.ApplyDamage(target,amount,action);
        public uint ApplyDamage(CombatActorToken source,CombatActorToken target,uint amount,uint action,Guid id)=>observed.ApplyDamage(source,target,amount,action,id);
        public uint ApplyHealing(CombatActorToken target,uint amount)=>observed.ApplyHealing(target,amount);
        public void Confirm(CombatActorToken target,uint sequence,byte index,uint health)=>observed.Confirm(target,sequence,index,health);
        public CombatDamageAdmissionQuote QuoteDamage(CombatActorToken source,CombatActorToken target,uint action,CombatDamageCategory category)=>owned.QuoteDamage(source,target,action,category);
        public bool DamageQuoteCurrent(CombatDamageAdmissionQuote quote)=>owned.DamageQuoteCurrent(quote);
        public uint ApplyAdmittedDamage(CombatDamageAdmissionQuote quote,uint amount,Guid id)=>owned.ApplyAdmittedDamage(quote,amount,id);
        public string? ReadSourceLifeBlock(CombatActorToken actor)=>owned.ReadSourceLifeBlock(actor);
        public void RetainSourceLifeBlock(CombatActorToken actor,string reason)=>owned.RetainSourceLifeBlock(actor,reason);
        public void RegisterSourceLifeObserver(CombatActorToken actor,object owner,Action retire)=>owned.RegisterSourceLifeObserver(actor,owner,retire);
        public void UnregisterSourceLifeObserver(CombatActorToken actor,object owner)=>owned.UnregisterSourceLifeObserver(actor,owner);
    }

    private CombatJobModelBridge BarrageBridge(ObserveTransport observed,Func<CombatHitRolls> roll,int level=90,bool enabled=true,CombatAttributeTimeline? timeline=null,bool deferBuff=false)
    {
        fake.BattleCharas.Player.ClassJob=23;transport.TryBind(game.Player!,out var player);
        var a=timeline?.At(0).Attributes??CombatAttributeProfile.Compose(CombatAttributeProfileTests.Request(23) with{Profile=level==90?CombatAttributeProfile.Dsr90:CombatAttributeProfile.Unsynced100});
        var s=a.HitAttributes;
        var model=new CombatJobModelBridge(engine.Dispatch,new BarrageTransport(observed,transport),id=>new(id,100,1),results.Add,"barrage-numbers","BRD",player!,a.Numeric,DirectFormula.PhysicalDamage,
            new{criticalHit=s.CriticalHit,directHit=s.DirectHit,determination=s.Determination,skillSpeed=s.SkillSpeed,spellSpeed=s.SpellSpeed},nativeData:CombatJobNativeData.LoadEmbedded(),localPlayer:true,
            hitSettlement:new(level==90?CombatHitSettlement.Level90:CombatHitSettlement.Level100,s,()=>new(.999m,.999m,1),Timeline:timeline??new(a),
                BarrageProfileId:enabled?level==90?CombatBarrageSettlement.Level90:CombatBarrageSettlement.Level100:null,BarrageRoll:enabled?roll:null));
        bridges.Add(model);model.SetFriendlyParty([player!]);
        Assert.That(model.Press("BARRAGE","buff",[player!],healing:true,deferNative:deferBuff,nativeSequence:180),Is.True);model.Advance(1);
        results.Clear();observed.Emitted.Clear();observed.Indices.Clear();return model;
    }
    private static void FireBarrage(CombatJobModelBridge model,CombatActorToken enemy,bool deferred=false)
        =>Assert.That(model.Press("REFULGENT_ARROW","arrows",[enemy],deferNative:deferred,nativeSequence:181),Is.True);
    private CombatResolutionResult[] BarrageHits()=>results.Where(r=>r.FormulaRevision==CombatBarrageSettlement.Revision&&r.State=="applied").ToArray();

    [Test] public void Barrage90ProjectsItsCurrentStatusOnlyAfterConfirmedNativeRelease()
    {
        var model=BarrageBridge(new ObserveTransport(transport),()=>new(.999m,.999m,1),deferBuff:true);
        Assert.That(game.Player!.FindStatus(128,game.Player.GameObjectId),Is.Null);
        Assert.That(model.CompleteInput("buff"),Is.True);
        Assert.That(game.Player.FindStatus(128,game.Player.GameObjectId),Is.Not.Null);
        Assert.That(game.Player.FindStatus(1407,game.Player.GameObjectId),Is.Null);
        FireBarrage(model,target);
        Assert.That(game.Player.FindStatus(128,game.Player.GameObjectId),Is.Null,"The first weaponskill consumes the projected grant.");
        model.Advance(2);Assert.That(BarrageHits(),Has.Length.EqualTo(3));
    }

    [TestCase(false)] [TestCase(true)]
    public void Barrage90ProjectedStatusExpiresOrClearsWithItsModel(bool dispose)
    {
        var model=BarrageBridge(new ObserveTransport(transport),()=>new(.999m,.999m,1),deferBuff:true);
        Assert.That(model.CompleteInput("buff"),Is.True);
        Assert.That(game.Player!.FindStatus(128,game.Player.GameObjectId),Is.Not.Null);
        if(dispose)model.Dispose();else model.Advance(10);
        Assert.That(game.Player.FindStatus(128,game.Player.GameObjectId),Is.Null);
    }

    [TestCase(90)] [TestCase(100)]
    public void UnselectedBarrageDoesNotResolveAmbiguousLegacyStatuses(int level)
    {
        var model=BarrageBridge(new ObserveTransport(transport),()=>new(.999m,.999m,1),level,false,deferBuff:true);
        Assert.That(model.CompleteInput("buff"),Is.True);
        Assert.That(game.Player!.FindStatus(128,game.Player.GameObjectId),Is.Null);
        var original=CombatJobNativeData.LoadEmbedded();
        Assert.That(original.Status("BRD","BARRAGE"),Is.Null);
        Assert.That(original.Status("BRD","HAWKS_EYE"),Is.Null);
    }

    [TestCase(90)] [TestCase(100)]
    public void BarrageHasThreeIndependentHpApplicationsButOnlyOneActionResponse(int level)
    {
        var observed=new ObserveTransport(transport);var count=0;
        var model=BarrageBridge(observed,()=>++count switch{1=>new(.999m,.999m,1),2=>new(0,.999m,1),_=>new(0,0,1)},level);
        var before=enemy.Health;FireBarrage(model,target);model.Advance(1.47);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(BarrageHits(),Has.Length.EqualTo(1));
        Assert.That(count,Is.EqualTo(3));Assert.That(observed.Emitted,Has.Count.EqualTo(1));
        var response=observed.Emitted.Single();Assert.That(response.SourceSequence,Is.EqualTo(181));
        Assert.That(response.Targets!.Single().Effects!.Where(e=>e.Type==3).Select(e=>e.Param0),Is.EqualTo(new byte[]{0,0x20,0x60}));
        model.Advance(.134);Assert.That(BarrageHits(),Has.Length.EqualTo(2));model.Advance(.134);
        Assert.That(model.Faulted,Is.False,model.Failure);var hits=BarrageHits();Assert.That(hits,Has.Length.EqualTo(3));
        Assert.That(before-enemy.Health,Is.EqualTo(hits.Sum(h=>h.AppliedDelta)));Assert.That(hits.Select(h=>h.ExecutionId).Distinct().Count(),Is.EqualTo(3));
        Assert.That(hits.Select(h=>h.GlobalSequence).Distinct().Count(),Is.EqualTo(1));Assert.That(hits.Select(h=>h.ParentExecutionId).Distinct().Count(),Is.EqualTo(1));
        Assert.That(hits.Select(h=>h.CalculationSteps!["snapshotTime"]).Distinct().Count(),Is.EqualTo(1));
        Assert.That(hits.Select(h=>h.CalculationSteps!["hitIndex"]),Is.EqualTo(new decimal[]{0,1,2}));
        Assert.That(model.SettledDirectHits,Is.EqualTo(3));Assert.That(model.Resource("BARRAGE"),Is.Zero);
        model.CompleteInput("arrows");FireBarrage(model,target);model.Advance(2);
        Assert.That(count,Is.EqualTo(3));Assert.That(observed.Emitted,Has.Count.EqualTo(1));Assert.That(BarrageHits(),Has.Length.EqualTo(3));
    }

    [Test] public void BarrageWaitsForNativeReleaseWithoutDrawingOrChangingHp()
    {
        var observed=new ObserveTransport(transport);var rolls=0;var model=BarrageBridge(observed,()=>{rolls++;return new(.999m,.999m,1);});
        var before=enemy.Health;FireBarrage(model,target,true);model.Advance(4);
        Assert.That(rolls,Is.Zero);Assert.That(enemy.Health,Is.EqualTo(before));Assert.That(observed.Emitted,Is.Empty);
        Assert.That(model.CompleteInput("arrows"),Is.True);Assert.That(BarrageHits(),Has.Length.EqualTo(3));Assert.That(rolls,Is.EqualTo(3));
    }

    [TestCase("dead")] [TestCase("untargetable")] [TestCase("denied")] [TestCase("range")]
    public void BarrageInvalidFirstTargetDoesNotDrawDamage(string reason)
    {
        var observed=new ObserveTransport(transport);var rolls=0;var model=BarrageBridge(observed,()=>{rolls++;return new(0,0,1);});
        FireBarrage(model,target);
        if(reason=="dead")enemy.ApplyDamage(enemy.Health,1);
        if(reason=="untargetable")enemy.SetTargetable(false);
        if(reason=="denied")transport.DamageAdmissionPolicy=(_,_,_,_)=>new(CombatDamageAdmissionState.Denied,"test","test");
        if(reason=="range")fake.BattleCharas.ActorAt(enemy.Proxy!.Slot)!.Position+=new System.Numerics.Vector3(500,0,0);
        model.Advance(3);Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(rolls,Is.Zero);Assert.That(BarrageHits(),Is.Empty);
        Assert.That(observed.Emitted.Count,Is.EqualTo(reason=="denied"?1:0));
    }

    [Test] public void BarrageLethalSecondArrowClampsHpAndRetiresTheThird()
    {
        var observed=new ObserveTransport(transport);var model=BarrageBridge(observed,()=>new(.999m,.999m,1));FireBarrage(model,target);model.Advance(1.47);
        fake.BattleCharas.ActorAt(enemy.Proxy!.Slot)!.Health=17;model.Advance(.134);
        Assert.That(BarrageHits(),Has.Length.EqualTo(2));Assert.That(BarrageHits()[1].AppliedDelta,Is.EqualTo(17));Assert.That(enemy.Health,Is.Zero);
        model.Advance(.2);Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(BarrageHits(),Has.Length.EqualTo(2));Assert.That(observed.Emitted,Has.Count.EqualTo(1));
    }

    [Test] public void BarrageRechecksAdmissionForLaterArrows()
    {
        var observed=new ObserveTransport(transport);var model=BarrageBridge(observed,()=>new(.999m,.999m,1));FireBarrage(model,target);model.Advance(1.47);
        var after=enemy.Health;transport.DamageAdmissionPolicy=(_,_,_,_)=>new(CombatDamageAdmissionState.Denied,"test","changed phase");model.Advance(.14);
        transport.DamageAdmissionPolicy=null;model.Advance(.2);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(BarrageHits(),Has.Length.EqualTo(1));Assert.That(enemy.Health,Is.EqualTo(after));Assert.That(observed.Emitted,Has.Count.EqualTo(1));
    }

    [TestCase(false)] [TestCase(true)]
    public void BarrageUncertainNativeResponseNeverReplays(bool emitFailure)
    {
        var observed=new ObserveTransport(transport);var rolls=0;var model=BarrageBridge(observed,()=>{rolls++;return new(0,0,1);});
        if(emitFailure)observed.AfterEmit=()=>throw new InvalidOperationException("Injected emission uncertainty");else observed.FailConfirm=true;
        FireBarrage(model,target);model.Advance(2);
        Assert.That(model.Faulted,Is.True);Assert.That(BarrageHits(),Is.Empty);Assert.That(rolls,Is.EqualTo(3));Assert.That(observed.Emitted,Has.Count.EqualTo(1));
        Assert.That(results.Single(r=>r.State=="partial").ResponseEmissionStarted,Is.True);
        Assert.Throws<InvalidOperationException>(()=>model.CompleteInput("arrows"));Assert.That(observed.Emitted,Has.Count.EqualTo(1));
    }

    [TestCase(false)] [TestCase(true)]
    public void BarrageTargetDeathAndRestorationNeverRevivesPendingArrows(bool afterFirst)
    {
        var observed=new ObserveTransport(transport);var model=BarrageBridge(observed,()=>new(.999m,.999m,1));FireBarrage(model,target);
        if(afterFirst)model.Advance(1.47);
        enemy.ApplyDamage(enemy.Health,1);enemy.ClearRunState();enemy.SetTargetable(true);
        Assert.That(transport.TryRead(target,out var alive,out _),Is.True);Assert.That(alive!.Alive,Is.True);
        var restored=enemy.Health;model.Advance(3);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(BarrageHits().Length,Is.EqualTo(afterFirst?1:0));Assert.That(enemy.Health,Is.EqualTo(restored));
    }

    [Test] public void BarrageSourceDeathStopsRemainingArrowsAfterFirstConfirmation()
    {
        var observed=new ObserveTransport(transport);var model=BarrageBridge(observed,()=>new(.999m,.999m,1));FireBarrage(model,target);model.Advance(1.47);
        var after=enemy.Health;var sourceHealth=fake.BattleCharas.Player.Health;fake.BattleCharas.Player.Health=0;model.Advance(.01);
        fake.BattleCharas.Player.Health=sourceHealth;model.Advance(1,false);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(BarrageHits(),Has.Length.EqualTo(1));Assert.That(enemy.Health,Is.EqualTo(after));
    }

    [Test] public void BarrageNativeArrowsKeepOneAttributeAndBuffSnapshotAcrossExpiry()
    {
        var food=CombatAttributeRules.Embedded.Consumables.First(c=>c.Kind=="food"&&c.Parameters.Any(p=>p.Stat==27&&p.MaxHQ>=60));
        var frames=new CombatAttributeTimeline(CombatAttributeProfileTests.Request(23),[new(2.5,new(food.ItemId,true))]);
        var observed=new ObserveTransport(transport);var model=BarrageBridge(observed,()=>new(.999m,.999m,1),timeline:frames);
        model.SetPartyEffects([new(1878,1,1,2.5,null)]);FireBarrage(model,target);model.Advance(3);
        Assert.That(model.Faulted,Is.False,model.Failure);var hits=BarrageHits();Assert.That(hits,Has.Length.EqualTo(3));
        Assert.That(hits.Select(h=>h.NominalAmount).Distinct().Count(),Is.EqualTo(1));
        foreach(var h in hits){Assert.That(h.CalculationSteps!["criticalHit"],Is.EqualTo(frames.At(0).Attributes.HitAttributes.CriticalHit));
            Assert.That(h.NominalAmount,Is.EqualTo((uint)decimal.Floor(h.CalculationSteps["baseAmount"]*1.06m)));}
        Assert.That(hits[0].CalculationSteps!["applicationTime"],Is.LessThan(2.5));Assert.That(hits[1].CalculationSteps!["applicationTime"],Is.GreaterThan(2.5));
    }

    [TestCase(90)] [TestCase(100)]
    public void BarrageUnselectedNumericalModeKeepsOriginalDeferredComposite(int level)
    {
        var observed=new ObserveTransport(transport);var model=BarrageBridge(observed,()=>throw new InvalidOperationException("Unselected RNG"),level,false);
        FireBarrage(model,target);model.Advance(3);Assert.That(model.Faulted,Is.False,model.Failure);
        Assert.That(BarrageHits(),Is.Empty);Assert.That(model.DeferredNumericComponents["independent-hit-sequence"],Is.EqualTo(1));Assert.That(observed.Emitted,Has.Count.EqualTo(1));
    }
}
