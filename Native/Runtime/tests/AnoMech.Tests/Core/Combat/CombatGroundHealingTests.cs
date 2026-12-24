using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using AnoMech.Tests.Core.Combat;

namespace AnoMech.Tests;

public sealed class CombatGroundHealingTests
{
    private sealed class Forward(OwnedWorldCombatTransport owned):ICombatResolutionTransport,ICombatIncomingDamageFeedbackTransport
    {
        public readonly List<ActionEffectData> Effects=[];
        public bool FailConfirm,ChangeAfterConfirm;public byte? FailIndex;
        public bool IsFrameworkThread=>owned.IsFrameworkThread;public bool Ready=>owned.Ready;
        public bool TryRead(CombatActorToken token,out CombatActorState? actor,out string reason)=>owned.TryRead(token,out actor,out reason);
        public uint Emit(CombatActorToken token,ActionEffectData action){Effects.Add(action);return owned.Emit(token,action);}
        public uint ApplyDamage(CombatActorToken token,uint amount,uint action)=>owned.ApplyDamage(token,amount,action);
        public uint ApplyDamage(CombatActorToken source,CombatActorToken target,uint amount,uint action,Guid id)=>owned.ApplyDamage(source,target,amount,action,id);
        public uint ApplyHealing(CombatActorToken target,uint amount)=>owned.ApplyHealing(target,amount);
        public void Confirm(CombatActorToken token,uint sequence,byte index,uint health)
        {if(FailConfirm||FailIndex==index)throw new InvalidOperationException("Injected native confirmation failure");owned.Confirm(token,sequence,index,health);if(ChangeAfterConfirm)owned.ApplyDamage(token,1,100);}
        public void ConfirmIncomingDamage(Guid id,CombatActorToken source,CombatActorToken target,uint action,uint sequence,byte index,uint before,uint after,uint nominal,uint absorbed,bool protect)
            =>owned.ConfirmIncomingDamage(id,source,target,action,sequence,index,before,after,nominal,absorbed,protect);
    }
    private FakeGame fake=null!;private Game game=null!;private EmbeddedJobEngine engine=null!;
    private OwnedWorldCombatTransport owned=null!;private Forward transport=null!;private CombatJobModelBridge model=null!;
    private SimPartyNpc caster=null!,other=null!;private CombatActorToken source=null!,recipient=null!,enemy=null!;
    private readonly List<CombatResolutionResult> results=[];private readonly List<CombatConfirmedIncomingDamage> incoming=[];
    private Vector3 anchor;
    [SetUp]public void Start()
    {
        fake=FakeGame.Install();game=new();DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        caster=(SimPartyNpc)game.World.Party.Get(0)!;other=(SimPartyNpc)game.World.Party.Get(1)!;
        fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!.ClassJob=24;
        owned=new(game.World,Guid.NewGuid(),()=>1,()=>true,()=>true);transport=new(owned);owned.IncomingDamageConfirmed+=incoming.Add;
        owned.TryBind(caster,out var a);source=a!;owned.TryBind(other,out var b);recipient=b!;
        owned.TryBind(game.World.Children.OfType<SimEnemy>().First(e=>e.SpawnConfig.IsHostile&&e.Targetable),out var c);enemy=c!;
        engine=new();var data=CombatJobNativeData.LoadEmbedded();NpcCombatPresets.TryGet(24,out var preset);
        model=new(engine.Dispatch,transport,data.Action,results.Add,"ground", "WHM",source,preset!.Profile,preset.Action.Formula,new{procMode="Never"},data);
        model.SetFriendlyParty([source,recipient]);anchor=caster.Proxy.Position;
        other.Proxy!.SetPos(anchor+new Vector3(2,0,0),0);
        foreach(var actor in new[]{caster,other}){var native=fake.BattleCharas.ActorAt(actor.Proxy!.Slot)!;native.MaxHealth=100000;native.Health=30000;}
    }
    [TearDown]public void Stop(){model.Dispose();engine.Dispose();owned.ClearExactShields();game.Dispose();results.Clear();incoming.Clear();}
    private void Place()
    {
        Assert.That(model.Press("LITURGY_OF_THE_BELL","bell",[source],true,true,groundPosition:anchor),Is.True);
        Assert.That(model.CompleteInput("bell"),Is.True,model.Failure);
    }
    private CombatResolutionResult Hit(bool protect=false,CombatActorToken? target=null)
    {
        game.GodMode=protect;var token=target??source;
        var input=IncomingDamageCalculatorTests.Fixture(token.EntityId,token.GameObjectId);
        var request=new CombatResolutionRequest(Guid.NewGuid(),enemy,token,100,null,new Dictionary<uint,int>(),CombatResolutionFormula.IncomingDamage,null,
            new(100,0,0,0,1,"Synthetic incoming native presentation"),new(false,100,"Explicit fake geometry"),ExclusiveResponseOwnership:true,IncomingDamage:input);
        return new CombatResolutionService(new CombatActionCatalog([]),transport).Resolve(request);
    }
    [Test]public void ConfirmedIncomingRunsOriginalPetHealAtFixedGroundPositionForCurrentParty()
    {
        Place();caster.Proxy!.SetPos(anchor+new Vector3(40,0,0),0);
        Assert.That(Hit().State,Is.EqualTo("applied"));var receipt=incoming.Single();
        Assert.That(receipt.HealthDamage,Is.EqualTo(1377));Assert.That(model.ObserveIncomingDamage(receipt,.2),Is.True);
        Assert.That(model.Resource("LITURGY_OF_THE_BELL"),Is.EqualTo(5));model.Advance(.3);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(model.Resource("LITURGY_OF_THE_BELL"),Is.EqualTo(4));
        var heal=transport.Effects.Single(e=>e.ActionId==25863);
        Assert.That(heal.Position,Is.EqualTo(anchor));Assert.That(heal.Targets!.Select(t=>t.Id.Id),Is.EqualTo(new[]{recipient.GameObjectId}));
        Assert.That(other.Health,Is.GreaterThan(30000));Assert.That(caster.Health,Is.EqualTo(28623));
        Assert.That(model.ObserveIncomingDamage(receipt,.3),Is.False);Assert.That(transport.Effects.Count(e=>e.ActionId==25863),Is.EqualTo(1));
    }
    [TestCase(true)]
    [TestCase(false)]
    public void BellPulseUsesTheOriginalPlacementsEncounterContext(bool stillCurrent)
    {
        bool active = true;
        model.InputContextCurrent = origin => active && origin == "bell";
        Place();
        active = stillCurrent;
        Assert.That(Hit().State, Is.EqualTo("applied"));
        model.ObserveConfirmedDamage(incoming.Single(), .2);
        model.Advance(.3);
        Assert.That(transport.Effects.Count(e => e.ActionId == 25863), Is.EqualTo(stillCurrent ? 1 : 0));
        Assert.That(other.Health > 30000, Is.EqualTo(stillCurrent));
    }

    [Test]public void ManualDismissalSeparatesRealInputMarkerFromDerivedHealingAndConsumesOnce()
    {
        Place();model.Advance(1);
        Assert.That(model.Actions().Single(a=>a.Key=="LITURGY_POP").ActionId,Is.EqualTo(28509));
        Assert.That(model.Actions().Any(a=>a.Key=="LITURGY_TRIGGER"),Is.False);
        Assert.That(model.Press("LITURGY_POP","dismiss",[source],true,true),Is.True);
        Assert.That(transport.Effects.Count(e=>e.ActionId==25863),Is.Zero);
        Assert.That(model.CompleteInput("dismiss"),Is.True,model.Failure);
        Assert.That(transport.Effects.Select(e=>e.ActionId),Is.EqualTo(new uint[]{25862,28509,25863}));
        Assert.That(model.Resource("LITURGY_OF_THE_BELL"),Is.Zero);
        model.CompleteInput("dismiss");model.Advance(21);Assert.That(transport.Effects.Count(e=>e.ActionId==25863),Is.EqualTo(1));
    }
    [Test]public void NaturalExpirySelectsPartyAtGroundInsteadOfPlacementTimeRoster()
    {
        other.Proxy!.SetPos(anchor+new Vector3(60,0,0),0);Place();model.Advance(19);
        other.Proxy.SetPos(anchor+new Vector3(1,0,0),0);caster.Proxy!.SetPos(anchor+new Vector3(40,0,0),0);model.Advance(1.1);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(model.Resource("LITURGY_OF_THE_BELL"),Is.Zero);
        Assert.That(transport.Effects.Single(e=>e.ActionId==25863).Targets!.Single().Id.Id,Is.EqualTo(recipient.GameObjectId));
    }
    [TestCase(0, 20)]
    [TestCase(119.5, 20)]
    [TestCase(119.5, 60)]
    public void RemainingBellStacksResolveExactlyOnceAcrossFractionalFrames(double start, int fps)
    {
        for (var remaining = start; remaining > 0; remaining -= 25)
            model.Advance(Math.Min(remaining, 25));
        Place();
        for (var frame = 0; frame < 20 * fps; ++frame)
        {
            if (frame == 3 * fps || frame == 11 * fps)
            {
                Assert.That(Hit().State, Is.EqualTo("applied"));
                var time = model.Snapshot.GetProperty("time").GetDouble();
                Assert.That(model.ObserveIncomingDamage(incoming.Last(), time), Is.True, model.IncomingDamageFeedbackReason);
            }
            if (frame == 20 * fps - 1)
            {
                Assert.That(model.Resource("LITURGY_OF_THE_BELL"), Is.EqualTo(3));
                Assert.That(transport.Effects.Count(e => e.ActionId == 25863), Is.EqualTo(2));
            }
            model.Advance(1d / fps);
        }
        model.Advance(.2);
        Assert.That(model.Faulted, Is.False, model.Failure);
        Assert.That(model.Resource("LITURGY_OF_THE_BELL"), Is.Zero);
        Assert.That(transport.Effects.Count(e => e.ActionId == 25863), Is.EqualTo(3));
        model.Advance(2);
        Assert.That(transport.Effects.Count(e => e.ActionId == 25863), Is.EqualTo(3));
    }
    [Test]public void PendingPlacementAndDeadOwnerCannotAuthorizeDamageReaction()
    {
        Assert.That(model.Press("LITURGY_OF_THE_BELL","bell",[source],true,true,groundPosition:anchor),Is.True);
        Hit();Assert.That(model.ObserveIncomingDamage(incoming.Last(),0),Is.False);Assert.That(model.Resource("LITURGY_OF_THE_BELL"),Is.EqualTo(5));
        Assert.That(model.CompleteInput("bell"),Is.True);Hit();var queued=incoming.Last();
        Assert.That(model.ObserveIncomingDamage(queued,.5),Is.True);
        fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!.Health=0;model.Advance(1);
        Assert.That(transport.Effects.Any(e=>e.ActionId==25863),Is.False);Assert.That(model.Faulted,Is.False);
    }
    [TestCase(true,false)] [TestCase(false,true)]
    public void NativeFailureAndFinalReadbackMismatchPublishNoReceipt(bool fail,bool mismatch)
    {
        Place();transport.FailConfirm=fail;transport.ChangeAfterConfirm=mismatch;
        Assert.That(Hit().State,Is.EqualTo("partial"));Assert.That(incoming,Is.Empty);
        Assert.That(model.Resource("LITURGY_OF_THE_BELL"),Is.EqualTo(5));
    }
    [Test]public void ProtectedDamageAndOtherRecipientDoNotTriggerTheOwnersBell()
    {
        Place();Assert.That(Hit(true).State,Is.EqualTo("applied"));var protectedReceipt=incoming.Single();
        Assert.That(protectedReceipt.HealthDamage,Is.Zero);Assert.That(model.ObserveIncomingDamage(protectedReceipt,0),Is.False);
        Assert.That(Hit(target:recipient).State,Is.EqualTo("applied"));Assert.That(model.ObserveIncomingDamage(incoming.Last(),0),Is.False);
        model.Advance(1);Assert.That(model.Resource("LITURGY_OF_THE_BELL"),Is.EqualTo(5));
    }
    [Test]public void GroundPlacementRequiresActualNativeLocationAndRejectsOutOfRange()
    {
        Assert.Throws<InvalidOperationException>(()=>model.Press("LITURGY_OF_THE_BELL","missing",[source],true,true));
        Assert.Throws<InvalidOperationException>(()=>model.Press("LITURGY_OF_THE_BELL","far",[source],true,true,groundPosition:anchor+new Vector3(31,0,0)));
        Assert.That(transport.Effects,Is.Empty);Assert.That(model.Resource("LITURGY_OF_THE_BELL"),Is.Zero);
    }
    [Test]public void ReceiptRemainsValidAfterAttackerLeavesAndLaterHpChanges()
    {
        Place();Hit();var receipt=incoming.Single();owned.ApplyDamage(source,1,100);
        var boss=game.World.Children.OfType<SimEnemy>().Single(e=>e.GameObjectId.Id==enemy.GameObjectId);fake.BattleCharas.ActorAt(boss.Proxy!.Slot)!.Health=0;
        Assert.That(model.ObserveIncomingDamage(receipt,.1),Is.True);model.Advance(.2);
        Assert.That(model.Resource("LITURGY_OF_THE_BELL"),Is.EqualTo(4));Assert.That(model.Faulted,Is.False,model.Failure);
    }
    [Test]public void BatchPublishesOnlySuccessfullyConfirmedTargetsWithOriginalIndex()
    {
        var id=Guid.NewGuid();var requests=new[]{source,recipient}.Select(token=>new CombatResolutionRequest(id,enemy,token,100,null,new Dictionary<uint,int>(),
            CombatResolutionFormula.IncomingDamage,null,new(100,0,0,0,1,"Synthetic native batch"),new(false,100,"Explicit fake geometry"),
            ExclusiveResponseOwnership:true,IncomingDamage:IncomingDamageCalculatorTests.Fixture(token.EntityId,token.GameObjectId))).ToArray();
        transport.FailIndex=1;var service=new CombatResolutionService(new CombatActionCatalog([]),transport);
        var request=new CombatIncomingBatchRequest(id,enemy,100,requests[0].Delivery,requests);
        var result=service.ResolveIncomingBatch(request);Assert.That(result.State,Is.EqualTo("partial"));
        Assert.That(incoming,Has.Count.EqualTo(1));Assert.That(incoming[0].Target,Is.EqualTo(source));Assert.That(incoming[0].TargetIndex,Is.Zero);
        Assert.That(incoming[0].GlobalSequence,Is.EqualTo(result.GlobalSequence));Assert.That(incoming[0].HealthDamage,Is.EqualTo(1377));
        service.ResolveIncomingBatch(request);Assert.That(incoming,Has.Count.EqualTo(1));
    }
    [Test]public void NativePlacementFailureLeavesPredictionUnconfirmedAndNeverReplays()
    {
        Assert.That(model.Press("LITURGY_OF_THE_BELL","bell",[source],true,true,groundPosition:anchor),Is.True);
        transport.FailConfirm=true;Assert.That(model.CompleteInput("bell"),Is.False);Assert.That(model.Faulted,Is.True);
        Assert.Throws<InvalidOperationException>(()=>model.CompleteInput("bell"));Assert.That(transport.Effects.Count(e=>e.ActionId==25862),Is.EqualTo(1));
        Assert.That(transport.Effects.Any(e=>e.ActionId==25863),Is.False);
    }
    [Test]public void ManualDismissalWithNoNearbyPartyStillCompletesWithoutInventingHealing()
    {
        Place();caster.Proxy!.SetPos(anchor+new Vector3(40,0,0),0);other.Proxy!.SetPos(anchor+new Vector3(45,0,0),0);model.Advance(1);
        Assert.That(model.Press("LITURGY_POP","dismiss",[source],true,true),Is.True);Assert.That(model.CompleteInput("dismiss"),Is.True,model.Failure);
        Assert.That(model.Resource("LITURGY_OF_THE_BELL"),Is.Zero);Assert.That(model.Faulted,Is.False);
        Assert.That(transport.Effects.Count(e=>e.ActionId==28509),Is.EqualTo(1));Assert.That(transport.Effects.Count(e=>e.ActionId==25863),Is.Zero);
    }
    [Test]public void LocalNativeRequestSequenceIsConsumedByDismissalInsteadOfHelper()
    {
        model.Dispose();var player=game.World.Party.Player!;fake.BattleCharas.Player.ClassJob=24;
        owned.TryBind(player,out var local);var data=CombatJobNativeData.LoadEmbedded();NpcCombatPresets.TryGet(24,out var preset);
        model=new(engine.Dispatch,transport,data.Action,results.Add,"player-ground","WHM",local!,preset!.Profile,preset.Action.Formula,new{procMode="Never"},data,true);
        model.SetFriendlyParty([local!,recipient]);var position=player.Proxy!.Position;
        Assert.That(model.Press("LITURGY_OF_THE_BELL","place",[local!],true,true,nativeSequence:51,groundPosition:position),Is.True);
        Assert.That(model.CompleteInput("place"),Is.True,model.Failure);model.Advance(1);
        Assert.That(model.Press("LITURGY_POP","dismiss",[local!],true,true,nativeSequence:52),Is.True);
        Assert.That(model.CompleteInput("dismiss"),Is.True,model.Failure);
        Assert.That(transport.Effects.Single(e=>e.ActionId==25862).SourceSequence,Is.EqualTo(51));
        Assert.That(transport.Effects.Single(e=>e.ActionId==28509).SourceSequence,Is.EqualTo(52));
        Assert.That(transport.Effects.Single(e=>e.ActionId==25863).SourceSequence,Is.Zero);
    }
    [Test]public void FullyAbsorbedNativeDamageIsReportedSeparatelyAndNotAdmittedAsHealthLoss()
    {
        Place();Assert.That(owned.RegisterExactShield(source,source,1457,2000,30,"Explicit exact shield fixture",out var why),Is.True,why);
        var input=IncomingDamageCalculatorTests.Fixture(source.EntityId,source.GameObjectId) with{ShieldAmount=2000,ShieldSource="Confirmed exact fixture"};
        var request=new CombatResolutionRequest(Guid.NewGuid(),enemy,source,100,null,new Dictionary<uint,int>(),CombatResolutionFormula.IncomingDamage,null,
            new(100,0,0,0,1,"Synthetic native shielded incoming"),new(false,100,"Explicit fake geometry"),ExclusiveResponseOwnership:true,IncomingDamage:input);
        var result=new CombatResolutionService(new CombatActionCatalog([]),owned).Resolve(request);Assert.That(result.State,Is.EqualTo("applied"),result.Reason);
        var receipt=incoming.Single();Assert.That(receipt.HealthDamage,Is.Zero);Assert.That(receipt.ShieldAbsorbed,Is.EqualTo(1377));
        Assert.That(model.ObserveIncomingDamage(receipt,0),Is.False);Assert.That(model.IncomingDamageFeedbackReason,Does.Contain("uncalibrated"));
        Assert.That(model.Resource("LITURGY_OF_THE_BELL"),Is.EqualTo(5));
    }
    [Test]public void DeathCancelsPendingCastButSourceClockAndCooldownContinueWithoutNativeReplay()
    {
        Place();model.Advance(1);
        Assert.That(model.Press("CURE_II","cast",[recipient],true,true),Is.True);
        var before=model.Snapshot.GetProperty("time").GetDouble();fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!.Health=0;
        model.Advance(4);Assert.That(model.Faulted,Is.False,model.Failure);
        Assert.That(model.Snapshot.GetProperty("time").GetDouble(),Is.EqualTo(before+4));
        Assert.That(transport.Effects.Any(e=>e.ActionId==135),Is.False);Assert.That(model.CancelledTargets,Is.Zero);
        fake.BattleCharas.ActorAt(caster.Proxy.Slot)!.Health=30000;model.Advance(1);model.CompleteInput("cast");
        Assert.That(transport.Effects.Any(e=>e.ActionId==135),Is.False);Assert.That(transport.Effects.Any(e=>e.ActionId==25863),Is.False);
    }
}
