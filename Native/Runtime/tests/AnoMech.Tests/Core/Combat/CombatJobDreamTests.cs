using AnoMech.Core.Combat;
using AnoMech.Tests.Core.Combat;

namespace AnoMech.Tests;

public sealed partial class CombatJobModelBridgeTests
{
    private CombatJobModelBridge DreamBridge(ObserveTransport observed,Func<CombatHitRolls> roll,int level=90,bool enabled=true,CombatAttributeTimeline? timeline=null)
    {
        fake.BattleCharas.Player.ClassJob=30;transport.TryBind(game.Player!,out var player);
        var a=timeline?.At(0).Attributes??CombatAttributeProfile.Compose(CombatAttributeProfileTests.Request(30) with{Profile=level==90?CombatAttributeProfile.Dsr90:CombatAttributeProfile.Unsynced100});
        var s=a.HitAttributes;
        var model=new CombatJobModelBridge(engine.Dispatch,new BarrageTransport(observed,transport),id=>new(id,100,1),results.Add,"dream-numbers","NIN",player!,a.Numeric,DirectFormula.PhysicalDamage,
            new{criticalHit=s.CriticalHit,directHit=s.DirectHit,determination=s.Determination,skillSpeed=s.SkillSpeed,spellSpeed=s.SpellSpeed},nativeData:CombatJobNativeData.LoadEmbedded(),localPlayer:true,
            hitSettlement:new(level==90?CombatHitSettlement.Level90:CombatHitSettlement.Level100,s,()=>new(.999m,.999m,1),Timeline:timeline??new(a),
                DreamProfileId:enabled?level==90?CombatDreamSettlement.Level90:CombatDreamSettlement.Level100:null,DreamRoll:enabled?roll:null));
        bridges.Add(model);model.SetFriendlyParty([player!]);return model;
    }
    private void FireDream(CombatJobModelBridge model,bool deferred=false)
        =>Assert.That(model.Press("DREAM_WITHIN_A_DREAM","dream",[target],deferNative:deferred,nativeSequence:182),Is.True);
    private CombatResolutionResult[] DreamHits()=>results.Where(r=>r.FormulaRevision==CombatDreamSettlement.Revision&&r.State=="applied").ToArray();

    [TestCase(90)] [TestCase(100)]
    public void DreamThreeIndependentOutcomesReachOneNativeResponseAndThreeHpDeltas(int level)
    {
        var observed=new ObserveTransport(transport);var draws=0;
        var model=DreamBridge(observed,()=>++draws switch{1=>new(.999m,.999m,1),2=>new(0,.999m,1),_=>new(0,0,1)},level);
        var before=enemy.Health;FireDream(model);model.Advance(.713);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(DreamHits(),Has.Length.EqualTo(1));Assert.That(draws,Is.EqualTo(3));
        var response=observed.Emitted.Single();Assert.That(response.ActionId,Is.EqualTo(3566));Assert.That(response.SourceSequence,Is.EqualTo(182));
        Assert.That(response.Targets!.Single().Effects!.Where(e=>e.Type==3).Select(e=>e.Param0),Is.EqualTo(new byte[]{0,0x20,0x60}));
        model.Advance(.134);Assert.That(DreamHits(),Has.Length.EqualTo(2));model.Advance(.134);
        Assert.That(model.Faulted,Is.False,model.Failure);var hits=DreamHits();Assert.That(hits,Has.Length.EqualTo(3));
        Assert.That(before-enemy.Health,Is.EqualTo(hits.Sum(h=>h.AppliedDelta)));Assert.That(hits.Select(h=>h.ExecutionId).Distinct().Count(),Is.EqualTo(3));
        Assert.That(hits.Select(h=>h.GlobalSequence).Distinct().Count(),Is.EqualTo(1));Assert.That(hits.Select(h=>h.ParentExecutionId).Distinct().Count(),Is.EqualTo(1));
        Assert.That(hits.Select(h=>h.CalculationSteps!["hitIndex"]),Is.EqualTo(new decimal[]{0,1,2}));
        Assert.That(hits.All(h=>h.CalculationSteps!["effectivePotency"]==180),Is.True);Assert.That(model.SettledDirectHits,Is.EqualTo(3));
        FireDream(model);model.Advance(2);Assert.That(draws,Is.EqualTo(3));Assert.That(observed.Emitted,Has.Count.EqualTo(1));
        var path=Path.Combine(TestContext.CurrentContext.WorkDirectory,$"dream-native-{level}.json");
        File.WriteAllText(path,System.Text.Json.JsonSerializer.Serialize(new{JobId=30,Level=level,Hits=hits},new System.Text.Json.JsonSerializerOptions{WriteIndented=true}));
        TestContext.AddTestAttachment(path);
    }

    [TestCase(false)] [TestCase(true)] public void DreamWaitsForNativeReleaseAndCancelledInputDoesNotApply(bool cancel)
    {
        var observed=new ObserveTransport(transport);var draws=0;var model=DreamBridge(observed,()=>{draws++;return new(0,0,1);});
        var before=enemy.Health;FireDream(model,true);model.Advance(3);
        Assert.That(draws,Is.Zero);Assert.That(enemy.Health,Is.EqualTo(before));Assert.That(observed.Emitted,Is.Empty);
        if(cancel)Assert.That(model.CancelInput("dream"),Is.True);
        model.CompleteInput("dream");model.Advance(1);
        Assert.That(DreamHits(),Has.Length.EqualTo(cancel?0:3));Assert.That(draws,Is.EqualTo(cancel?0:3));
        if(cancel){Assert.That(enemy.Health,Is.EqualTo(before));Assert.That(observed.Emitted,Is.Empty);
            Assert.That(model.Actions().Single(a=>a.Key=="DREAM_WITHIN_A_DREAM").Ready,Is.False);}
    }

    [TestCase("dead")] [TestCase("untargetable")] [TestCase("denied")] [TestCase("range")]
    public void DreamInvalidFirstTargetNeverDraws(string reason)
    {
        var observed=new ObserveTransport(transport);var draws=0;var model=DreamBridge(observed,()=>{draws++;return new(0,0,1);});FireDream(model);
        if(reason=="dead")enemy.ApplyDamage(enemy.Health,1);
        if(reason=="untargetable")enemy.SetTargetable(false);
        if(reason=="denied")transport.DamageAdmissionPolicy=(_,_,_,_)=>new(CombatDamageAdmissionState.Denied,"test","test");
        if(reason=="range")fake.BattleCharas.ActorAt(enemy.Proxy!.Slot)!.Position+=new System.Numerics.Vector3(500,0,0);
        model.Advance(2);Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(draws,Is.Zero);Assert.That(DreamHits(),Is.Empty);
    }

    [TestCase("lethal")] [TestCase("revived")] [TestCase("denied")] [TestCase("source-death")]
    public void DreamLaterHitsRespectOriginalLivesAndCurrentAdmission(string reason)
    {
        var observed=new ObserveTransport(transport);var model=DreamBridge(observed,()=>new(.999m,.999m,1));FireDream(model);model.Advance(.713);
        if(reason=="lethal")fake.BattleCharas.ActorAt(enemy.Proxy!.Slot)!.Health=17;
        if(reason=="revived"){enemy.ApplyDamage(enemy.Health,1);enemy.ClearRunState();enemy.SetTargetable(true);}
        if(reason=="denied")transport.DamageAdmissionPolicy=(_,_,_,_)=>new(CombatDamageAdmissionState.Denied,"test","new phase");
        var before=enemy.Health;
        if(reason=="source-death"){var hp=fake.BattleCharas.Player.Health;fake.BattleCharas.Player.Health=0;model.Advance(.01);fake.BattleCharas.Player.Health=hp;}
        model.Advance(1,false);Assert.That(model.Faulted,Is.False,model.Failure);
        Assert.That(DreamHits().Length,Is.EqualTo(reason=="lethal"?2:1));Assert.That(observed.Emitted,Has.Count.EqualTo(1));
        Assert.That(enemy.Health,Is.EqualTo(reason=="lethal"?0:before));
        if(reason=="lethal")Assert.That(DreamHits()[1].AppliedDelta,Is.EqualTo(17));
    }

    [TestCase(false)] [TestCase(true)]
    public void DreamUncertainResponseCannotReplay(bool emission)
    {
        var observed=new ObserveTransport(transport);var model=DreamBridge(observed,()=>new(0,0,1));
        if(emission)observed.AfterEmit=()=>throw new InvalidOperationException("Injected uncertainty");else observed.FailConfirm=true;
        FireDream(model);model.Advance(2);Assert.That(model.Faulted,Is.True);Assert.That(DreamHits(),Is.Empty);
        Assert.That(observed.Emitted,Has.Count.EqualTo(1));Assert.Throws<InvalidOperationException>(()=>model.CompleteInput("dream"));
    }

    [Test] public void DreamRetainsOriginalBuffAndAttributeSnapshot()
    {
        var food=CombatAttributeRules.Embedded.Consumables.First(c=>c.Kind=="food"&&c.Parameters.Any(p=>p.Stat==27&&p.MaxHQ>=60));
        var frames=new CombatAttributeTimeline(CombatAttributeProfileTests.Request(30),[new(.8,new(food.ItemId,true))]);
        var model=DreamBridge(new ObserveTransport(transport),()=>new(.999m,.999m,1),timeline:frames);
        model.SetPartyEffects([new(1878,1,0,.8,null)]);FireDream(model);model.Advance(2);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(DreamHits(),Has.Length.EqualTo(3));
        Assert.That(DreamHits().Select(h=>h.NominalAmount).Distinct().Count(),Is.EqualTo(1));
        foreach(var hit in DreamHits()){Assert.That(hit.CalculationSteps!["criticalHit"],Is.EqualTo(frames.At(0).Attributes.HitAttributes.CriticalHit));
            Assert.That(hit.NominalAmount,Is.EqualTo((uint)decimal.Floor(hit.CalculationSteps["baseAmount"]*1.06m)));}
    }

    [TestCase(90)] [TestCase(100)]
    public void DreamUnselectedPathKeepsOriginalAggregateAndTiming(int level)
    {
        var observed=new ObserveTransport(transport);var model=DreamBridge(observed,()=>throw new InvalidOperationException("Unselected RNG"),level,false);
        FireDream(model);model.Advance(.8);Assert.That(observed.Emitted,Is.Empty);model.Advance(.2);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(DreamHits(),Is.Empty);
        var hit=results.Single(r=>r.State=="applied");Assert.That(hit.CalculationSteps!["effectivePotency"],Is.EqualTo(540));
        Assert.That(hit.CalculationSteps["applicationTime"],Is.EqualTo(.98m));Assert.That(model.SettledDirectHits,Is.EqualTo(1));
    }
}
