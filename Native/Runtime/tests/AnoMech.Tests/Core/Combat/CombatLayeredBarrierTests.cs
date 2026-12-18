using System.Numerics;
using System.Reflection;
using System.Text.Json;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using AnoMech.Tests.Core.Combat;

namespace AnoMech.Tests;

public sealed class CombatLayeredBarrierTests
{
    private FakeGame fake=null!;private Game game=null!;private EmbeddedJobEngine engine=null!;
    private OwnedWorldCombatTransport transport=null!;private ClientCombatRuntime runtime=null!;private CombatJobModelBridge model=null!;
    private SimPartyNpc caster=null!,other=null!;private CombatActorToken source=null!,target=null!,enemy=null!;
    private readonly List<CombatResolutionResult> results=[];private readonly List<CombatConfirmedShieldBreak> breaks=[];
    private const BindingFlags Private=BindingFlags.NonPublic|BindingFlags.Instance;
    [SetUp]public void Begin()
    {
        fake=FakeGame.Install();game=new();DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        caster=(SimPartyNpc)game.World.Party.Get(0)!;other=(SimPartyNpc)game.World.Party.Get(1)!;
        fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!.ClassJob=40;other.Proxy!.SetPos(caster.Proxy.Position+new Vector3(2,0,0),0);
        foreach(var actor in new[]{caster,other}){var native=fake.BattleCharas.ActorAt(actor.Proxy!.Slot)!;native.MaxHealth=1000000;native.Health=500000;native.MaxMana=native.Mana=10000;}
        transport=new(game.World,Guid.NewGuid(),()=>1,()=>true,()=>true);transport.TryBind(caster,out var a);source=a!;transport.TryBind(other,out var b);target=b!;
        transport.TryBind(game.World.Children.OfType<SimEnemy>().First(e=>e.SpawnConfig.IsHostile&&e.Targetable),out var c);enemy=c!;
        engine=new();var data=CombatJobNativeData.LoadEmbedded();NpcCombatPresets.TryGet(40,out var preset);
        model=new(engine.Dispatch,transport,data.Action,results.Add,"layered","SGE",source,preset!.Profile,preset.Action.Formula,new{procMode="Never"},data);
        model.SetFriendlyParty([source,target]);
        runtime=new(game);typeof(ClientCombatRuntime).GetField("transport",Private)!.SetValue(runtime,transport);
        ((Dictionary<SimPartyNpc,CombatJobModelBridge>)typeof(ClientCombatRuntime).GetField("liveJobModels",Private)!.GetValue(runtime)!).Add(caster,model);
        typeof(ClientCombatRuntime).GetField("previousModelTime",Private)!.SetValue(runtime,(double)game.World.Events.Elapsed);
        typeof(ClientCombatRuntime).GetMethod("ConfigureShieldFeedback",Private)!.Invoke(runtime,[transport]);transport.ShieldBroken+=breaks.Add;
    }
    [TearDown]public void End(){runtime.Dispose();engine.Dispose();game.Dispose();results.Clear();breaks.Clear();}
    private int Releases(uint id)=>fake.Timeline.Rows.Count(row=>row["kind"]=="ability"&&row["id"]==id.ToString()&&row["actor"]==source.EntityId.ToString("X8"));
    private JsonElement Layer(CombatActorToken recipient)=>model.Snapshot.GetProperty("layeredShields").EnumerateArray().Single(r=>r.GetProperty("target").GetString()==recipient.InstanceId.ToString("N"));
    private uint Shield(CombatActorToken recipient)
    {
        var row=transport.CaptureExactShields().Select(value=>JsonSerializer.SerializeToElement(value)).Single(r=>r.GetProperty("TargetEntityId").GetUInt32()==recipient.EntityId);
        return row.GetProperty("RemainingHp").GetUInt32();
    }
    private void Press(string key="HAIMA",bool complete=true)
    {
        var recipients=key=="PANHAIMA"?new[]{source,target}:new[]{target};Assert.That(model.Press(key,"input",recipients,true,true),Is.True);
        if(complete)Assert.That(model.CompleteInput("input"),Is.True,model.Failure);
    }
    private CombatResolutionResult Hit(CombatActorToken recipient,bool partial=false)
    {
        var shield=Shield(recipient);var fixture=IncomingDamageCalculatorTests.Fixture(recipient.EntityId,recipient.GameObjectId);
        var input=fixture with{Base=fixture.Base! with{AmountBeforeTargetDefense=partial?shield*2:shield*8+1000},ShieldAmount=shield,ShieldSource="Exact confirmed layered barrier fixture"};
        var request=new CombatResolutionRequest(Guid.NewGuid(),enemy,recipient,100,null,new Dictionary<uint,int>(),CombatResolutionFormula.IncomingDamage,null,
            new(100,0,0,0,1,"Synthetic incoming fixture"),new(false,100,"Explicit fake geometry"),ExclusiveResponseOwnership:true,IncomingDamage:input);
        var result=new CombatResolutionService(new CombatActionCatalog([]),transport).Resolve(request);
        Assert.That(result.State,Is.EqualTo("applied"),result.Reason);Assert.That(model.Faulted,Is.False,model.Failure);return result;
    }
    [Test]public void HaimaCanFollowStemTheTideWithoutSpendingAReserveOnItsBreak()
    {
        fake.BattleCharas.ActorAt(other.Proxy!.Slot)!.ClassJob=21;
        Assert.That(transport.RegisterWarriorBarrier(target,target,4000,20,out var reason),Is.True,reason);
        Press();model.Advance(.761);Assert.That(model.Faulted,Is.False,model.Failure);
        Assert.That(transport.HasConfirmedShield(source,target,2612,0),Is.True);
        Assert.That(transport.TryPrepareShield(target,transport.ExactShieldHp(target),4000,out var hit,out reason),Is.True,reason);
        var execution=Guid.NewGuid();Assert.That(transport.ConsumeShield(execution,hit!,out reason),Is.True,reason);
        transport.ConfirmShieldConsumption(execution,hit!);
        Assert.That(breaks.Single().StatusId,Is.EqualTo(2680));Assert.That(Shield(target),Is.GreaterThan(0));
        Assert.That(other.FindStatus(2642,caster.GameObjectId)!.Stacks,Is.EqualTo(5));
    }
    [Test]public void OriginalHaimaApplicationGrantsOnlySelectedPartyTargetAndNoInitialHeal()
    {
        Press();Assert.That(Releases(24305),Is.Zero);model.Advance(.759);Assert.That(transport.CaptureExactShields(),Is.Empty);
        model.Advance(.002);Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(other.Health,Is.EqualTo(500000));
        Assert.That(Shield(target),Is.GreaterThan(0));Assert.That(other.FindStatus(2612,caster.GameObjectId),Is.Not.Null);
        Assert.That(other.FindStatus(2642,caster.GameObjectId)!.Stacks,Is.EqualTo(5));Assert.That(caster.FindStatus(2612,caster.GameObjectId),Is.Null);
        Assert.That(Releases(24305),Is.EqualTo(1));Assert.That(results.Single().GlobalSequence,Is.GreaterThan(0));
    }
    [Test]public void NativeConfirmedSameFrameHitsRefreshBeforeNextQuoteAndExhaustInitialPlusFiveLayers()
    {
        Press();model.Advance(.761);var amount=Shield(target);var executions=new HashSet<Guid>();
        for(var index=1;index<=6;index++)
        {
            Hit(target);Assert.That(breaks.Count,Is.EqualTo(index));Assert.That(executions.Add(breaks.Last().OriginalBarrierExecution),Is.True);
            Assert.That(Layer(target).GetProperty("stacks").GetInt32(),Is.EqualTo(Math.Max(0,5-index)));
            if(index<=5){Assert.That(Shield(target),Is.EqualTo(amount));Assert.That(Layer(target).GetProperty("layer").GetInt32(),Is.EqualTo(index));}
        }
        Assert.That(transport.CaptureExactShields(),Is.Empty);Assert.That(other.FindStatus(2612,caster.GameObjectId),Is.Null);
        Assert.That(other.FindStatus(2642,caster.GameObjectId),Is.Null);Assert.That(Releases(24305),Is.EqualTo(1));
        Assert.That(model.ConfirmedShieldBreaks,Is.EqualTo(6));
    }
    [Test]public void PanhaimaRecipientsHaveIndependentReservesAndOriginalExpiryHealingWithoutReplayingAbility()
    {
        Press("PANHAIMA");model.Advance(.621);for(var i=0;i<4;i++)Hit(target);
        Assert.That(Layer(target).GetProperty("stacks").GetInt32(),Is.EqualTo(1));Assert.That(Layer(source).GetProperty("stacks").GetInt32(),Is.EqualTo(5));
        var beforeA=caster.Health;var beforeB=other.Health;results.Clear();model.Advance(15);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(caster.Health,Is.GreaterThan(beforeA));Assert.That(other.Health,Is.GreaterThan(beforeB));
        var healing=results.Where(r=>r.AppliedDelta>0).ToArray();Assert.That(healing,Has.Length.EqualTo(2));
        Assert.That(healing.Single(r=>r.TargetEntityId==source.EntityId).NominalAmount,Is.GreaterThan(healing.Single(r=>r.TargetEntityId==target.EntityId).NominalAmount*4));
        Assert.That(Releases(24311),Is.EqualTo(1));Assert.That(transport.CaptureExactShields(),Is.Empty);
    }
    [Test]public void PartialAbsorptionDuplicateReceiptAndOldLayerCannotConsumeAnotherReserve()
    {
        Press();model.Advance(.761);Hit(target,true);Assert.That(breaks,Is.Empty);Assert.That(Layer(target).GetProperty("stacks").GetInt32(),Is.EqualTo(5));
        Hit(target);var receipt=breaks.Single();Assert.That(model.ObserveShieldBroken(receipt,model.Snapshot.GetProperty("time").GetDouble()),Is.False);
        Assert.That(Layer(target).GetProperty("stacks").GetInt32(),Is.EqualTo(4));
        Assert.That(model.ObserveShieldBroken(receipt with{ReceiptId=Guid.NewGuid()},model.Snapshot.GetProperty("time").GetDouble()),Is.False);
        Assert.Throws<InvalidOperationException>(()=>model.ObserveShieldBroken(receipt with{Absorbed=receipt.Absorbed+1},model.Snapshot.GetProperty("time").GetDouble()));
    }
    [Test]public void ExistingShieldIsPreservedAndRefusedLayerHasNoExpiryHeal()
    {
        Assert.That(transport.RegisterExactShield(source,target,1457,7777,30,"Explicit existing shield fixture",out var reason),Is.True,reason);
        Press();model.Advance(.761);Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(Shield(target),Is.EqualTo(7777));
        Assert.That(other.FindStatus(1457,caster.GameObjectId),Is.Not.Null);Assert.That(other.FindStatus(2612,caster.GameObjectId),Is.Null);
        var before=other.Health;model.Advance(16);Assert.That(other.Health,Is.EqualTo(before));Assert.That(Shield(target),Is.EqualTo(7777));
    }
    [TestCase(true)] [TestCase(false)]public void DeathOrManualCounterRemovalRetiresWithoutExpiryHealing(bool death)
    {
        Press();model.Advance(.761);if(death)fake.BattleCharas.ActorAt(other.Proxy!.Slot)!.Health=0;else other.FindStatus(2642,caster.GameObjectId)!.Despawn();
        model.Advance(.2);fake.BattleCharas.ActorAt(other.Proxy!.Slot)!.Health=500000;model.Advance(16);
        Assert.That(other.Health,Is.EqualTo(500000));Assert.That(transport.CaptureExactShields(),Is.Empty);Assert.That(model.Faulted,Is.False,model.Failure);
    }
    [Test]public void ApplicationBeforeNativeCompleteWaitsAndCancellationDoesNotLeaveLayerOrExpiry()
    {
        Press(complete:false);model.Advance(.8);Assert.That(transport.CaptureExactShields(),Is.Empty);Assert.That(model.CancelInput("input"),Is.True);
        model.Advance(16);Assert.That(Releases(24305),Is.Zero);Assert.That(other.Health,Is.EqualTo(500000));Assert.That(transport.CaptureExactShields(),Is.Empty);
    }
    [Test]public void ActualSourceActionsExposeSelectedHaimaAndPartyAreaPanhaima()
    {
        var haima=model.Actions().Single(a=>a.ActionId==24305);var pan=model.Actions().Single(a=>a.ActionId==24311);
        Assert.That(haima.LayeredBarrier&&pan.LayeredBarrier,Is.True);Assert.That(haima.AoeHeal,Is.False);Assert.That(pan.AoeHeal,Is.True);
        var data=CombatJobNativeData.LoadEmbedded();Assert.That(data.Action(24311)!.EffectRange,Is.EqualTo(30));Assert.That(data.Action(24305)!.CanTargetAlly,Is.False);
    }
    [Test]public void PartyAreaFiltersMovedOutRecipientAtApplicationWithoutRejectingTheWholeInput()
    {
        other.Proxy!.SetPos(caster.Proxy!.Position+new Vector3(40,0,0),0);Press("PANHAIMA");model.Advance(.621);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(Shield(source),Is.GreaterThan(0));Assert.That(other.FindStatus(2613,caster.GameObjectId),Is.Null);
        var before=other.Health;model.Advance(15);Assert.That(other.Health,Is.EqualTo(before));Assert.That(Releases(24311),Is.EqualTo(1));
    }
    [Test]public void ApplicationBeforeNativeCompleteCanBeConfirmedOnceWithoutRestartingOriginalLifetime()
    {
        Press(complete:false);model.Advance(1);Assert.That(transport.CaptureExactShields(),Is.Empty);
        Assert.That(model.CompleteInput("input"),Is.True,model.Failure);Assert.That(other.FindStatus(2612,caster.GameObjectId)!.RemainingTime,Is.LessThan(15));
        model.CompleteInput("input");Assert.That(Releases(24305),Is.EqualTo(1));model.Advance(14.77);
        Assert.That(other.Health,Is.GreaterThan(500000));Assert.That(Releases(24305),Is.EqualTo(1));
    }
    [Test]public void NearExpiryBreakUsesTranslatedTimeAndDoesNotRenewFifteenSeconds()
    {
        Press();model.Advance(.761);
        typeof(ClientCombatRuntime).GetField("previousModelTime",Private)!.SetValue(runtime,(double)game.World.Events.Elapsed-14.99);
        Hit(target);Assert.That(other.FindStatus(2612,caster.GameObjectId)!.RemainingTime,Is.LessThan(.02));
        Assert.That(Layer(target).GetProperty("end").GetDouble(),Is.EqualTo(15.76).Within(.0001));
        var before=other.Health;model.Advance(15);Assert.That(other.Health,Is.GreaterThan(before));Assert.That(Releases(24305),Is.EqualTo(1));
    }
    [Test]public void ConfirmedIncomingHealModifierBelongsOnlyToItsActualRecipient()
    {
        other.AddStatus(2622,10,1,true,caster.GameObjectId);other.Tick(0);Press("PANHAIMA");model.Advance(.621);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(Shield(target),Is.GreaterThan(Shield(source)*1.15));
        var beforeA=caster.Health;var beforeB=other.Health;model.Advance(15);
        Assert.That(other.Health-beforeB,Is.GreaterThan(caster.Health-beforeA));Assert.That(Releases(24311),Is.EqualTo(1));
    }
    [Test]public void ObservedDeathBeforeOriginalApplicationDoesNotGrantAfterRevival()
    {
        Press();fake.BattleCharas.ActorAt(other.Proxy!.Slot)!.Health=0;model.Advance(.2);
        fake.BattleCharas.ActorAt(other.Proxy.Slot)!.Health=500000;model.Advance(16);
        Assert.That(transport.CaptureExactShields(),Is.Empty);Assert.That(other.Health,Is.EqualTo(500000));Assert.That(Releases(24305),Is.Zero);
    }
}
