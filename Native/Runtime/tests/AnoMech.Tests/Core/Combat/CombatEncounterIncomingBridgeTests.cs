using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class CombatEncounterIncomingBridgeTests
{
    private sealed class Forward(OwnedWorldCombatTransport owned,bool fail=true):ICombatResolutionTransport,ICombatIncomingDamageFeedbackTransport
    {
        public bool IsFrameworkThread=>owned.IsFrameworkThread;public bool Ready=>owned.Ready;
        public bool TryRead(CombatActorToken t,out CombatActorState? a,out string reason)=>owned.TryRead(t,out a,out reason);
        public ActionEffectData? LastEffect;
        public uint Emit(CombatActorToken s,ActionEffectData a){LastEffect=a;return owned.Emit(s,a);}
        public uint ApplyDamage(CombatActorToken t,uint hp,uint action)=>owned.ApplyDamage(t,hp,action);
        public uint ApplyHealing(CombatActorToken t,uint hp)=>owned.ApplyHealing(t,hp);
        public void Confirm(CombatActorToken t,uint global,byte index,uint hp){if(fail)throw new InvalidOperationException("Injected actual native confirmation failure");owned.Confirm(t,global,index,hp);}
        public void ConfirmIncomingDamage(Guid id,CombatActorToken s,CombatActorToken t,uint action,uint global,byte index,uint before,uint after,uint nominal,uint absorbed,bool protect)
            =>owned.ConfirmIncomingDamage(id,s,t,action,global,index,before,after,nominal,absorbed,protect);
    }
    private FakeGame fake=null!;private Game game=null!;private OwnedWorldCombatTransport owned=null!;
    private CombatEncounterIncomingBridge bridge=null!;private SimPartyNpc war=null!,healer=null!;private SimEnemy knight=null!;
    private CombatActorToken source=null!,target=null!,healingSource=null!,player=null!;private EmbeddedJobEngine engine=null!;private CombatJobModelBridge model=null!;
    private readonly List<CombatConfirmedIncomingDamage> receipts=[];private readonly List<CombatResolutionResult> healing=[];
    private DamageEventContext context=null!;private CombatIncomingBatchResult? released;
    [SetUp]public void Start()
    {
        fake=FakeGame.Install();game=new();DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        war=(SimPartyNpc)game.World.Party.Get(0)!;healer=(SimPartyNpc)game.World.Party.Get(2)!;
        fake.BattleCharas.ActorAt(war.Proxy!.Slot)!.ClassJob=21;fake.BattleCharas.ActorAt(war.Proxy.Slot)!.MaxHealth=84760;fake.BattleCharas.ActorAt(war.Proxy.Slot)!.Health=84760;
        fake.BattleCharas.ActorAt(healer.Proxy!.Slot)!.ClassJob=28;
        knight=game.World.Children.OfType<SimEnemy>().First(e=>e.SpawnConfig.IsHostile&&e.Targetable);
        foreach(var a in new SimCharacter[]{war,healer,knight,game.World.Party.Player!})a.Proxy!.SetPos(game.World.Coordinates.ToGlobal(Vector3.Zero),0);
        owned=new(game.World,Guid.NewGuid(),()=>1,()=>true,()=>true);owned.TryBind(knight,out var s);source=s!;owned.TryBind(war,out var t);target=t!;
        owned.TryBind(healer,out s);healingSource=s!;owned.TryBind(game.World.Party.Player!,out s);player=s!;owned.IncomingDamageConfirmed+=receipts.Add;
        context=game.World.DamageContext;bridge=new(new(new CombatActionCatalog([]),owned),()=>context,()=>game.World.Events.Elapsed);
        engine=new();NpcCombatPresets.TryGet(28,out var preset);var data=CombatJobNativeData.LoadEmbedded();
        model=new(engine.Dispatch,owned,data.Action,healing.Add,"source-scholar","SCH",healingSource,preset!.Profile,preset.Action.Formula,new{procMode="Never"},data);
        model.SetFriendlyParty([healingSource,target]);
    }
    [TearDown]public void Stop(){model.Dispose();engine.Dispose();owned.ClearExactShields();game.Dispose();receipts.Clear();healing.Clear();released=null;}
    private CombatEncounterIncomingHit Hit(Guid? id=null,string cue="resolved-25300")=>new(id??Guid.NewGuid(),context,"pinned-cue-source-fixture",cue,25300,game.World.Events.Elapsed,source,[target,healingSource,player]);
    private CombatEncounterIncomingAuthority Authority(bool enabled=true,string basis="controlled-pre-target-defense-reference")=>
        new(CombatEncounterIncomingBridge.ReferenceProfile,CombatPeriodicDefinitions.GameVersion,"pinned-cue-source-fixture",context.Phase,25300,basis,enabled);
    private CombatEncounterIncomingPlan Plan(CombatEncounterIncomingHit? hit=null)
    {
        hit??=Hit();Assert.That(owned.TryBuildControlledEncounterIncoming(source,target,25300,out var quote,out var reason),Is.True,reason);
        var delivery=new CombatDeliverySpec(25300,0,0,0,5,"Explicit source-cue fixture delivery, not retail damage");
        var request=new CombatResolutionRequest(hit.ExecutionId,source,target,25300,null,new Dictionary<uint,int>(),CombatResolutionFormula.IncomingDamage,null,
            delivery,new(false,100,"Explicit fixture geometry; actual cue hit identities are separately frozen"),ExclusiveResponseOwnership:true,IncomingDamage:quote!.Input);
        var plan=bridge.Prepare(hit,Authority(),[request],quote.IsCurrent,out var result,new(source,knight.Proxy!.Position,knight.Rotation,"Original source-targeted native raidwide release"));Assert.That(plan,Is.Not.Null,result.Reason);return plan!;
    }
    private int Releases()=>fake.Timeline.Rows.Count(r=>r["kind"]=="ability"&&r["id"]=="25300"&&r["actor"]==source.EntityId.ToString("X8"));
    private void CastFromActualResolvedTargets()
    {
        var action=new EnemyAction(25300){Cast=new(){CastSecondsOverride=0},Area=new(){AdjustTargets=(_,_)=>[war,healer,game.World.Party.Player!]},
            Effects=[new DsrVisualHitEffect(()=>[war,healer,game.World.Party.Player!])],PrepareExternalResponse=ctx=>
            {
                var hit=Hit();Assert.That(ctx.Hits.Select(a=>a.EntityId),Is.EquivalentTo(hit.HitTargets.Select(t=>t.EntityId)));
                var plan=Plan(hit);ctx.RegisterExternalResponse(()=>{released=bridge.Release(plan);return released.State=="partial"?EnemyActionResponseDisposition.Uncertain:EnemyActionResponseDisposition.Owned;});
            }};
        knight.Cast(action,war);fake.Frame(.4f,game.Tick);
    }
    private void Heal(string key,string sequence)
    {Assert.That(model.Press(key,sequence,[target],true,true),Is.True,model.Failure);Assert.That(model.CompleteInput(sequence),Is.True,model.Failure);model.Advance(4);Assert.That(model.Faulted,Is.False,model.Failure);}
    [Test]public void ActualMarkHitCastHasOneResponseAndConfirmedInjuryThenOriginalSourceHealing()
    {
        var recording=new Forward(owned,false);bridge=new(new(new CombatActionCatalog([]),recording),()=>context,()=>game.World.Events.Elapsed);
        var otherHp=healer.Health;var playerHp=game.World.Party.Player!.Health;CastFromActualResolvedTargets();
        Assert.That(released!.State,Is.EqualTo("applied"),released.Reason);Assert.That(war.Health,Is.EqualTo(84760-48204));Assert.That(Releases(),Is.EqualTo(1));
        Assert.That(released.Targets,Has.Count.EqualTo(1));Assert.That(receipts.Single().HealthDamage,Is.EqualTo(48204));Assert.That(receipts.Single().GlobalSequence,Is.GreaterThan(0));
        Assert.That(healer.Health,Is.EqualTo(otherHp));Assert.That(game.World.Party.Player.Health,Is.EqualTo(playerHp));
        var entries=recording.LastEffect!.Value.Targets!;Assert.That(entries,Has.Count.EqualTo(3));
        foreach(var visual in entries.Skip(1))Assert.That(visual.Effects,Is.EqualTo(new[]{ActionEffectEntry.ActionMarker(25300)}));
        Assert.That(recording.LastEffect.Value.AnimationTarget!.Value.Id,Is.EqualTo(source.GameObjectId));
        var before=war.Health;Heal("PHYSICK","heal-injured");Assert.That(war.Health,Is.GreaterThan(before));Assert.That(healing.Single().AppliedDelta,Is.GreaterThan(0));Assert.That(Releases(),Is.EqualTo(1));
        var packet=fake.Timeline.Rows.Single(r=>r["kind"]=="ability"&&r["id"]=="25300");Assert.That(packet["targets"].Split(' '),Is.EquivalentTo(new[]{target.EntityId.ToString("X8"),healingSource.EntityId.ToString("X8"),player.EntityId.ToString("X8")}));Assert.That(packet["target"],Is.EqualTo(source.EntityId.ToString("X8")));
    }
    [Test]public void OriginalAdloExactShieldAbsorbsCueDamageBeforeInjuryAndOrdinaryRecovery()
    {
        Heal("ADLOQUIUM","pre-shield");Assert.That(war.Health,Is.EqualTo(84760));Assert.That(owned.CaptureExactShields(),Has.Length.EqualTo(1));
        CastFromActualResolvedTargets();Assert.That(released!.State,Is.EqualTo("applied"),released.Reason);var receipt=receipts.Single();
        Assert.That(receipt.ShieldAbsorbed,Is.GreaterThan(0));Assert.That(receipt.HealthDamage,Is.GreaterThan(0));Assert.That(receipt.HealthDamage+receipt.ShieldAbsorbed,Is.EqualTo(48204));
        Assert.That(owned.CaptureExactShields(),Is.Empty);Assert.That(Releases(),Is.EqualTo(1));var before=war.Health;Heal("PHYSICK","after-shield-break");Assert.That(war.Health,Is.GreaterThan(before));
    }
    [Test]public void CueOnceIdentitySurvivesNewExecutionAndRepeatedRelease()
    {
        var hit=Hit();var plan=Plan(hit);var first=bridge.Release(plan);Assert.That(bridge.Release(plan),Is.SameAs(first));
        var request=plan.Batch.Request.Targets[0] with{ExecutionId=Guid.NewGuid()};
        Assert.That(bridge.Prepare(hit with{ExecutionId=request.ExecutionId},Authority(),[request],()=>true,out var conflict),Is.Null);
        Assert.That(conflict.State,Is.EqualTo("conflict"));Assert.That(Releases(),Is.EqualTo(1));Assert.That(receipts,Has.Count.EqualTo(1));
    }
    [Test]public void PhaseRetirementAndQuoteChangesCancelBeforeEmission()
    {
        var plan=Plan();context=context with{Generation=context.Generation+1,Phase="P2Thordan"};Assert.That(bridge.Release(plan).State,Is.EqualTo("cancelled"));Assert.That(Releases(),Is.Zero);Assert.That(war.Health,Is.EqualTo(84760));
    }
    [Test]public void NewUnknownModifierAfterPrepareDoesNotBecomeIdentityAtRelease()
    {var plan=Plan();war.AddStatus(2622,15,1,true,war.GameObjectId);war.Tick(0);Assert.That(bridge.Release(plan).State,Is.EqualTo("cancelled"));Assert.That(Releases(),Is.Zero);Assert.That(receipts,Is.Empty);}
    [Test]public void PartialNativeConfirmationCannotPublishIncomingFeedbackOrReplayTheCue()
    {
        bridge=new(new(new CombatActionCatalog([]),new Forward(owned)),()=>context,()=>game.World.Events.Elapsed);
        var plan=Plan();var partial=bridge.Release(plan);Assert.That(partial.State,Is.EqualTo("partial"));Assert.That(partial.ResponseEmissionStarted,Is.True);
        Assert.That(war.Health,Is.LessThan(84760));Assert.That(receipts,Is.Empty);Assert.That(bridge.Release(plan),Is.SameAs(partial));Assert.That(Releases(),Is.EqualTo(1));
    }
    [Test]public void ChangedOriginalPresentationTransformCannotEmitFromAStaleSourceSnapshot()
    {var plan=Plan();knight.Proxy!.SetPos(knight.Position+Vector3.UnitX,knight.Rotation);Assert.That(bridge.Release(plan).State,Is.EqualTo("stale"));Assert.That(Releases(),Is.Zero);Assert.That(receipts,Is.Empty);}
    [TestCase("unused-practice-maxhp-fraction")] [TestCase("observed-post-defense-hp")] [TestCase("unknown")]
    public void UnsupportedNumericalProvenanceCannotUseEvenAnOtherwiseValidBatch(string basis)
    {
        var plan=Plan();var hit=Hit(cue:"unsupported");var request=plan.Batch.Request.Targets[0] with{ExecutionId=hit.ExecutionId};
        Assert.That(bridge.Prepare(hit,Authority(basis:basis),[request],()=>true,out var result),Is.Null);Assert.That(result.State,Is.EqualTo("unsupported"));
        Assert.That(bridge.Prepare(hit,Authority(),[request],()=>true,out result),Is.Null);Assert.That(result.State,Is.EqualTo("conflict"));Assert.That(Releases(),Is.Zero);
    }
    [Test]public void ExplicitlyDisabledReferenceLeavesDefaultPresentationAvailable()
    {var plan=Plan();var hit=Hit(cue:"disabled");var request=plan.Batch.Request.Targets[0] with{ExecutionId=hit.ExecutionId};Assert.That(bridge.Prepare(hit,Authority(false),[request],()=>true,out _),Is.Null);Assert.That(Releases(),Is.Zero);}
    [Test]public void AdditionalNonvisualMechanicsCannotBeSilentlyOwned()
    {
        var action=new EnemyAction(25300){Cast=new(){CastSecondsOverride=0},Area=new(){AdjustTargets=(_,_)=>[war]},
            Effects=[new DsrVisualHitEffect(()=>[war]),EnemyActionEffects.ApplyStatus(2622,10)],PrepareExternalResponse=ctx=>ctx.RegisterExternalResponse(()=>EnemyActionResponseDisposition.Owned)};
        Assert.Throws<InvalidOperationException>(()=>knight.Cast(action,war));Assert.That(Releases(),Is.Zero);
    }
}
