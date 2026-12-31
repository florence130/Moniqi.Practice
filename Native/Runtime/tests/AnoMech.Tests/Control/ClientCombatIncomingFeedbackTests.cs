using System.Reflection;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using AnoMech.Tests.Core.Combat;

namespace AnoMech.Tests;

public sealed class ClientCombatIncomingFeedbackTests
{
    private FakeGame fake = null!;
    private Game game = null!;
    private EmbeddedJobEngine engine = null!;
    private ClientCombatRuntime runtime = null!;
    private OwnedWorldCombatTransport transport = null!;
    private CombatJobModelBridge model = null!;
    private SimPartyNpc caster = null!;
    private CombatActorToken source = null!, enemy = null!;
    private readonly List<CombatConfirmedIncomingDamage> receipts = [];
    private static readonly BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    private object? Call(string method, params object?[] args) => typeof(ClientCombatRuntime).GetMethod(method, Private)!.Invoke(runtime, args);
    private T Field<T>(string name) => (T)typeof(ClientCombatRuntime).GetField(name, Private)!.GetValue(runtime)!;
    private void Set(string name, object value) => typeof(ClientCombatRuntime).GetField(name, Private)!.SetValue(runtime, value);

    [SetUp]
    public void Start()
    {
        fake = FakeGame.Install(); game = new();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); fake.Frame(.1f, game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights), new LocalPartyProvider(), null, 0, 7));
        fake.Frame(.1f, game.Tick);
        caster = (SimPartyNpc)game.World.Party.Get(0)!;
        fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!.ClassJob = 24;
        transport = new(game.World, Guid.NewGuid(), () => 1, () => true, () => true);
        transport.TryBind(caster, out var self); source = self!;
        transport.TryBind(game.World.Children.OfType<SimEnemy>().First(e => e.SpawnConfig.IsHostile && e.Targetable), out var hostile); enemy = hostile!;
        engine = new(); var data = CombatJobNativeData.LoadEmbedded(); NpcCombatPresets.TryGet(24, out var preset);
        model = new(engine.Dispatch, transport, data.Action, _ => { }, "runtime-ground", "WHM", source,
            preset!.Profile, preset.Action.Formula, new { procMode = "Never" }, data);
        model.SetFriendlyParty([source]);
        runtime = new(game); Set("transport", transport);
        Field<Dictionary<SimPartyNpc, CombatJobModelBridge>>("liveJobModels").Add(caster, model);
        Set("previousModelTime", game.World.Events.Elapsed);
        Call("ConfigureIncomingFeedback", transport);
        transport.IncomingDamageConfirmed += receipts.Add;
        Assert.That(model.Press("LITURGY_OF_THE_BELL", "place", [source], true, true, groundPosition: caster.Proxy.Position), Is.True);
        Assert.That(model.CompleteInput("place"), Is.True);
    }

    [TearDown]
    public void Stop() { runtime.Dispose(); engine.Dispose(); game.Dispose(); receipts.Clear(); }

    private void Hit()
    {
        var request = new CombatResolutionRequest(Guid.NewGuid(), enemy, source, 100, null, new Dictionary<uint, int>(),
            CombatResolutionFormula.IncomingDamage, null, new(100, 0, 0, 0, 1, "Synthetic native incoming"),
            new(false, 100, "Explicit fake geometry"), ExclusiveResponseOwnership: true,
            IncomingDamage: IncomingDamageCalculatorTests.Fixture(source.EntityId, source.GameObjectId));
        Assert.That(new CombatResolutionService(new CombatActionCatalog([]), transport).Resolve(request).State, Is.EqualTo("applied"));
    }

    [TestCase(0.0)]
    [TestCase(0.04)]
    public void NpcBatchConsumesOnlyTheRemainderAfterASeatHasAlreadyAdvanced(double remainder)
    {
        var ledger = Field<Dictionary<CombatJobModelBridge, double>>("incomingModelWorldTimes");
        var now = (double)game.World.Events.Elapsed + .1;
        model.Advance(.1 - remainder, false);
        ledger[model] = now - remainder;
        var before = engine.SessionRevision("runtime-ground");
        Set("previousModelTime", now);
        Call("AdvanceNpcModels", now, .1);
        var after = engine.SessionRevision("runtime-ground");
        if (remainder == 0) Assert.That(after, Is.EqualTo(before), "A zero interval must not dispatch a second advance.");
        else Assert.That(after, Is.GreaterThan(before));
        Assert.That(model.Snapshot.GetProperty("time").GetDouble(), Is.EqualTo(.1).Within(1e-6));
        Assert.That(ledger, Is.Empty);
        Assert.That(caster.Proxy!.Mana, Is.EqualTo((uint)model.Resource("MANA")));
        Call("AdvanceNpcModels", now + .1, .1);
        Assert.That(model.Snapshot.GetProperty("time").GetDouble(), Is.EqualTo(.2).Within(1e-6));
        Assert.That(model.Faulted, Is.False, model.Failure);
    }

    [TestCase(false)] [TestCase(true)]
    public void BenchmarkPlayerIncomingAdvancesAreNotReplayedByLaterBatches(bool repeatedHits)
    {
        Field<Dictionary<SimPartyNpc, CombatJobModelBridge>>("liveJobModels").Clear();
        Set("playerModel", model);
        var ledger = Field<Dictionary<CombatJobModelBridge, double>>("incomingModelWorldTimes");
        var worldStart = (double)game.World.Events.Elapsed;
        var sourceStart = model.Snapshot.GetProperty("time").GetDouble();
        var before = model.Snapshot.GetProperty("cooldowns").EnumerateArray()
            .Single(c => c.GetProperty("key").GetString() == "cd_LITURGY_OF_THE_BELL").GetProperty("nextStack").GetDouble();
        for (var frame = 0; frame < 30; frame++)
        {
            var at = worldStart + frame * .2;
            if (repeatedHits && frame % 3 == 0)
            {
                model.Advance(.04, false); ledger[model] = at + .04;
                model.Advance(.06, false); ledger[model] = at + .10;
            }
            Call("AdvanceBatchedPlayerModel", at + .2, .2, (Action<double>)(seconds => model.Advance(seconds, false)));
            Assert.That(model.Snapshot.GetProperty("time").GetDouble(), Is.EqualTo(sourceStart + (frame + 1) * .2).Within(1e-6));
            Assert.That(ledger.ContainsKey(model), Is.False, "A later incoming hit must start at the latest batch, not a stale damage timestamp.");
        }
        var after = model.Snapshot.GetProperty("cooldowns").EnumerateArray()
            .Single(c => c.GetProperty("key").GetString() == "cd_LITURGY_OF_THE_BELL").GetProperty("nextStack").GetDouble();
        Assert.That(before - after, Is.EqualTo(6).Within(1e-6), "Six world seconds must consume exactly six original cooldown seconds.");
        Assert.That(model.Faulted, Is.False, model.Failure);
    }

    [Test]
    public void ConfirmedReceiptRoutesOnceWithoutAdvancingSourceClock()
    {
        fake.Frame(.05f, game.Tick); Hit(); Call("QueueIncomingFeedback", receipts.Single());
        Call("TickIncomingFeedback");
        Assert.That(Field<int>("incomingFeedbackObserved"), Is.EqualTo(1));
        Assert.That(Field<int>("incomingFeedbackIgnored"), Is.EqualTo(1));
        Assert.That(model.Snapshot.GetProperty("time").GetDouble(), Is.Zero);
        Assert.That(model.Resource("LITURGY_OF_THE_BELL"), Is.EqualTo(5));
        model.Advance(.1);
        Assert.That(model.Resource("LITURGY_OF_THE_BELL"), Is.EqualTo(4));
        Assert.That(model.Faulted, Is.False, model.Failure);
    }

    [Test]
    public void ReplacingWorldTransportDropsQueuedReceiptsAndUnsubscribesOldWorld()
    {
        Hit();
        var next = new OwnedWorldCombatTransport(game.World, Guid.NewGuid(), () => 1, () => true, () => true);
        Call("ConfigureIncomingFeedback", next); Hit(); Call("TickIncomingFeedback");
        Assert.That(Field<int>("incomingFeedbackObserved"), Is.Zero);
        Assert.That(Field<System.Collections.ICollection>("incomingFeedbackQueue"), Is.Empty);
        Assert.That(model.Resource("LITURGY_OF_THE_BELL"), Is.EqualTo(5));
    }

    [Test]
    public void SelectedPlayerReactionUsesItsFrameClockBeforeAdvancingAndDoesNotReplayInNpcBatch()
    {
        Field<Dictionary<SimPartyNpc,CombatJobModelBridge>>("liveJobModels").Clear();
        Set("playerModel",model);
        var clock=CombatPlayerModelClock.Select(24,90,true,false,game.World.Events.Elapsed)!;
        Set("playerModelClock",clock);
        fake.Frame(.08f,game.Tick);
        clock.AdvanceTo(game.World.Events.Elapsed,seconds=>model.Advance(seconds));
        fake.Frame(.02f,game.Tick);Hit();
        Call("TickSelectedIncomingFeedback");
        Assert.That(Field<int>("incomingFeedbackObserved"),Is.EqualTo(1));
        Assert.That(model.Resource("LITURGY_OF_THE_BELL"),Is.EqualTo(5));
        clock.AdvanceTo(game.World.Events.Elapsed+.000001,seconds=>model.Advance(seconds));
        Assert.That(model.Resource("LITURGY_OF_THE_BELL"),Is.EqualTo(4),"The hit at .1 must not be shifted to .18 by the old batch clock.");
        Call("TickIncomingFeedback");Call("TickSelectedIncomingFeedback");
        Assert.That(Field<int>("incomingFeedbackObserved"),Is.EqualTo(1));
        Assert.That(Field<int>("incomingFeedbackIgnored"),Is.Zero);
        Assert.That(Field<System.Collections.ICollection>("incomingFeedbackQueue"),Is.Empty);
    }

    [Test]
    public void ReplacingTransportDropsSelectedPlayerFeedbackBeforeSourceAdvance()
    {
        Field<Dictionary<SimPartyNpc,CombatJobModelBridge>>("liveJobModels").Clear();Set("playerModel",model);
        Set("playerModelClock",CombatPlayerModelClock.Select(24,90,true,false,game.World.Events.Elapsed)!);
        fake.Frame(.02f,game.Tick);Hit();
        Assert.That(Field<System.Collections.ICollection>("selectedIncomingFeedbackQueue"),Has.Count.EqualTo(1));
        Call("ConfigureIncomingFeedback",new OwnedWorldCombatTransport(game.World,Guid.NewGuid(),()=>2,()=>true,()=>true));
        Call("TickSelectedIncomingFeedback");model.Advance(.1);
        Assert.That(model.Resource("LITURGY_OF_THE_BELL"),Is.EqualTo(5));
        Assert.That(Field<int>("incomingFeedbackObserved"),Is.Zero);
    }

    [Test]
    public void DeadPartyStillAdvancesModelAndRetiresGroundWithoutEmptyRosterFailure()
    {
        foreach (var member in game.World.Party.AllMembers()) fake.BattleCharas.ActorAt(member.Proxy!.Slot)!.Health = 0;
        var now = game.World.Events.Elapsed;
        Call("TickModels", now + .2);
        Assert.That(model.Snapshot.GetProperty("time").GetDouble(), Is.EqualTo(.2).Within(1e-6));
        Assert.That(model.Faulted, Is.False, model.Failure);
        var applied = model.AppliedEvents;
        fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!.Health = 30000;
        model.Advance(21);
        Assert.That(model.AppliedEvents, Is.EqualTo(applied), "A retired ground instance must not heal after revival.");
        Assert.That(model.Faulted, Is.False, model.Failure);
    }

    [Test]
    public void ConfirmedDamageToAnotherMemberReachesTheHealersAttachedEffect()
    {
        model.Dispose();
        fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!.ClassJob=28;
        var other=game.World.Party.Get(1)!;
        other.Proxy!.SetPos(caster.Proxy.Position+new System.Numerics.Vector3(2,0,0),0);
        transport.TryBind(other,out var recipient);var data=CombatJobNativeData.LoadEmbedded();NpcCombatPresets.TryGet(28,out var preset);
        model=new(engine.Dispatch,transport,data.Action,_=>{},"runtime-sch","SCH",source,preset!.Profile,preset.Action.Formula,new{procMode="Never"},data);
        model.SetFriendlyParty([source,recipient!]);
        var models=Field<Dictionary<SimPartyNpc,CombatJobModelBridge>>("liveJobModels");models.Clear();models.Add(caster,model);
        Assert.That(model.Press("RECITATION","recitation",[source],true,true),Is.True);model.CompleteInput("recitation");model.Advance(1);
        var native=fake.BattleCharas.ActorAt(other.Proxy!.Slot)!;native.MaxHealth=100000;native.Health=90000;
        Assert.That(model.Press("EXCOGITATION","attach",[recipient!],true,true),Is.True);model.CompleteInput("attach");model.Advance(1);
        native.Health=51000;fake.Frame(.05f,game.Tick);
        var request=new CombatResolutionRequest(Guid.NewGuid(),enemy,recipient!,100,null,new Dictionary<uint,int>(),
            CombatResolutionFormula.IncomingDamage,null,new(100,0,0,0,1,"Synthetic native incoming"),new(false,100,"Explicit fake geometry"),
            ExclusiveResponseOwnership:true,IncomingDamage:IncomingDamageCalculatorTests.Fixture(recipient!.EntityId,recipient.GameObjectId));
        Assert.That(new CombatResolutionService(new CombatActionCatalog([]),transport).Resolve(request).State,Is.EqualTo("applied"));
        var before=other.Health;Call("TickIncomingFeedback");
        Assert.That(Field<int>("incomingFeedbackObserved"),Is.EqualTo(1));
        Assert.That(other.Health,Is.EqualTo(before));model.Advance(.1);
        Assert.That(other.Health,Is.GreaterThan(before));Assert.That(model.Faulted,Is.False,model.Failure);
    }
}
