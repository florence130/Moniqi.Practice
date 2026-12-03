using System.Numerics;using AnoMech.Control;using AnoMech.Core.Combat;using AnoMech.Core.Game;using AnoMech.Core.Game.Party;using AnoMech.Core.SimObjects;using AnoMech.Scenarios.Dsr;
namespace AnoMech.Tests;
public sealed class CombatMnkFeintTests
{
    private FakeGame fake=null!;private Game game=null!;private EmbeddedJobEngine engine=null!;private OwnedWorldCombatTransport transport=null!;
    private CombatJobModelBridge monk=null!;private SimPartyNpc owner=null!;private SimEnemy enemy=null!;private CombatActorToken source=null!,attacker=null!;
    [SetUp] public void Start()
    {
        fake=FakeGame.Install();game=new();DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        owner=game.World.Party.AllMembers().OfType<SimPartyNpc>().First();owner.AiEnabled=false;fake.BattleCharas.ActorAt(owner.Proxy!.Slot)!.ClassJob=20;
        enemy=game.World.Children.OfType<SimEnemy>().First(e=>e.SpawnConfig.IsHostile&&e.Targetable&&e.Health>0);owner.SetPosition(enemy.Position);
        transport=new(game.World,Guid.NewGuid(),()=>1,()=>true,()=>true);transport.TryBind(owner,out var t);source=t!;transport.TryBind(enemy,out t);attacker=t!;engine=new();
        NpcCombatPresets.TryGet(20,out var p);var data=CombatJobNativeData.LoadEmbedded();monk=new(engine.Dispatch,transport,data.Action,_=>{},"feint","MNK",source,p!.Profile,p.Action.Formula,nativeData:data);
    }
    [TearDown] public void Stop(){monk.Dispose();engine.Dispose();game.Dispose();}
    private void Apply()
    {Assert.That(monk.Press("FEINT","feint",[attacker],false,true),Is.True);Assert.That(monk.CompleteInput("feint"),Is.True);monk.Advance(.6);fake.Frame(0,game.World.Tick);Assert.That(monk.Faulted,Is.False,monk.Failure);}
    [TestCase(IncomingDamageType.Physical,900)][TestCase(IncomingDamageType.Magical,950)]
    public void ExactSourceStatusFeedsExplicitIncomingStage(IncomingDamageType type,int expected)
    {
        Apply();Assert.That(owner.FindStatus(1195,owner.GameObjectId),Is.Null);Assert.That(enemy.FindStatus(1195,owner.GameObjectId),Is.Not.Null);
        Assert.That(transport.TryReadReviewedOutgoingDamageStages(attacker,type,out var quote,out var reason),Is.True,reason);Assert.That(quote!.IsCurrent(),Is.True);
        var stages=new List<IncomingDamageStage>{new(IncomingDamageStageKind.Defense,100,100,"explicit zero defense"),new(IncomingDamageStageKind.Tenacity,1000,1000,"explicit neutral tenacity"),new(IncomingDamageStageKind.Passive,1,1,"explicit neutral passive")};
        stages.AddRange(quote.Stages);stages.AddRange(new[]{new IncomingDamageStage(IncomingDamageStageKind.Variance,1,1,"fixed reference"),new IncomingDamageStage(IncomingDamageStageKind.Split,1,1,"one target"),new IncomingDamageStage(IncomingDamageStageKind.Falloff,1,1,"no falloff")});
        var input=new IncomingDamageInput(new(123,1000,CombatMnkFeintRules.Rule.GameVersion,"synthetic pre-defense test reference"),new(source.EntityId,1,90,0,0,400,false,"explicit test stats",CombatMnkFeintRules.Rule.GameVersion),type,stages,true,"Explicit outgoing Feint before remaining recipient factors",0,"explicit no shield");
        var result=IncomingDamageCalculator.Calculate(input);Assert.That(result.Supported,Is.True,result.Reason);Assert.That(result.HealthDamage,Is.EqualTo(expected));Assert.That(result.NativeValidated,Is.False);
        enemy.RemoveStatus(1195,owner.GameObjectId);fake.Frame(0,game.World.Tick);Assert.That(quote.IsCurrent(),Is.False);
    }
    [Test] public void ApplicationDelayAndExpiryRetainOriginalClock()
    {
        Assert.That(monk.Press("FEINT","feint",[attacker],false,true),Is.True);Assert.That(monk.CompleteInput("feint"),Is.True);monk.Advance(.53);fake.Frame(0,game.World.Tick);Assert.That(enemy.FindStatus(1195,owner.GameObjectId),Is.Null);
        monk.Advance(.01);fake.Frame(0,game.World.Tick);Assert.That(enemy.FindStatus(1195,owner.GameObjectId),Is.Not.Null);
        monk.Advance(10);fake.Frame(0,game.World.Tick);Assert.That(enemy.FindStatus(1195,owner.GameObjectId),Is.Null);
    }
    [TestCase(false)][TestCase(true)] public void ReplacedOrForeignStatusCannotAuthorizeSourceStage(bool foreign)
    {
        Apply();enemy.RemoveStatus(1195,owner.GameObjectId);enemy.AddStatus(1195,9,sourceObject:foreign?enemy.GameObjectId:owner.GameObjectId);fake.Frame(0,game.World.Tick);
        Assert.That(transport.TryReadReviewedOutgoingDamageStages(attacker,IncomingDamageType.Physical,out _,out _),Is.False);
    }
    [Test] public void UnknownSourceStatusAndInvalidDamageTypeRemainUnsupported()
    {
        Apply();enemy.AddStatus(777,10,sourceObject:owner.GameObjectId);fake.Frame(0,game.World.Tick);
        Assert.That(transport.TryReadReviewedOutgoingDamageStages(attacker,IncomingDamageType.Physical,out _,out _),Is.False);
        Assert.That(transport.TryReadReviewedOutgoingDamageStages(attacker,(IncomingDamageType)99,out _,out _),Is.False);
    }
    [Test] public void UnconfirmedInputCannotProjectFeintOrSupplyStage()
    {
        Assert.That(monk.Press("FEINT","pending",[attacker],false,true),Is.True);monk.Advance(1);fake.Frame(0,game.World.Tick);
        Assert.That(enemy.FindStatus(1195,owner.GameObjectId),Is.Null);Assert.That(transport.TryReadReviewedOutgoingDamageStages(attacker,IncomingDamageType.Magical,out var quote,out var reason),Is.True,reason);
        Assert.That(quote!.Stages.Single().Numerator,Is.EqualTo(1));
    }
    [Test] public void CurrentProfileKeepsSource100AndRawStatusMappingUnchanged()
    {
        Assert.That(CombatJobNativeData.LoadEmbedded().Status("MNK","FEINT"),Is.Null);Assert.That(CombatMnkFeintRules.Rule.UnlockLevel,Is.EqualTo(22));Assert.That(CombatMnkFeintRules.Rule.EnhancedUnlockLevel,Is.EqualTo(98));
        using var original=new EmbeddedJobEngine();original.Dispatch(new{op="create",id="source100",job="MNK",level=100});Assert.That(original.Dispatch(new{op="press",id="source100",action="FEINT",sequence="source"}).GetProperty("accepted").GetBoolean(),Is.True);
        var state=original.Dispatch(new{op="advance",id="source100",seconds=1});var feint=state.GetProperty("resources").EnumerateArray().Single(r=>r.GetProperty("key").GetString()=="FEINT");Assert.That(feint.GetProperty("remaining").GetDouble(),Is.GreaterThan(14));
    }
    [TestCase(70)][TestCase(80)] public void HistoricalOwnedBridgeProfilesProjectTenSecondFeint(int level)
    {
        monk.Dispose();NpcCombatPresets.TryGet(20,out var p);var data=CombatJobNativeData.LoadEmbedded();
        monk=new(engine.Dispatch,transport,data.Action,_=>{},"historical-feint","MNK",source,p!.Profile with{Level=level},p.Action.Formula,nativeData:data);Apply();
        Assert.That(transport.TryReadReviewedOutgoingDamageStages(attacker,IncomingDamageType.Magical,out var quote,out var reason),Is.True,reason);
        Assert.That(quote!.Stages.Single().Numerator,Is.EqualTo(95));Assert.That(enemy.FindStatus(1195,owner.GameObjectId)!.RemainingTime,Is.LessThanOrEqualTo(10));
    }
    [TestCase("self")][TestCase("friendly")][TestCase("multiple")][TestCase("untargetable")][TestCase("range")][TestCase("stale")]
    public void InvalidTargetInputLeavesModelAndNativeStatusUnchanged(string kind)
    {
        IReadOnlyList<CombatActorToken> targets=[attacker];
        if(kind=="self")targets=[source];
        if(kind=="friendly"){var member=game.World.Party.AllMembers().OfType<SimPartyNpc>().First(p=>p!=owner);transport.TryBind(member,out var token);targets=[token!];}
        if(kind=="multiple")targets=[attacker,source];
        if(kind=="untargetable")enemy.SetTargetable(false);
        if(kind=="range")owner.SetPosition(enemy.Position+new Vector3(100,0,0));
        if(kind=="stale")targets=[attacker with{Generation=attacker.Generation+1}];
        var before=monk.Snapshot.GetRawText();Assert.Throws<InvalidOperationException>(()=>monk.Press("FEINT","invalid",targets,false,true));
        Assert.That(monk.Snapshot.GetRawText(),Is.EqualTo(before));Assert.That(monk.Faulted,Is.False,monk.Failure);
        Assert.That(enemy.FindStatus(1195,owner.GameObjectId),Is.Null);Assert.That(owner.FindStatus(1195,owner.GameObjectId),Is.Null);
    }
    [Test] public void DisposingProviderClearsStatusAndInvalidatesOldQuote()
    {
        Apply();Assert.That(transport.TryReadReviewedOutgoingDamageStages(attacker,IncomingDamageType.Physical,out var quote,out var reason),Is.True,reason);
        monk.Dispose();fake.Frame(0,game.World.Tick);Assert.That(enemy.FindStatus(1195,owner.GameObjectId),Is.Null);Assert.That(quote!.IsCurrent(),Is.False);
    }
    [Test] public void SameInstanceReapplyCannotBeAdoptedByNewQuoteOrRepeatedSynchronization()
    {
        Apply();Assert.That(transport.TryReadReviewedOutgoingDamageStages(attacker,IncomingDamageType.Physical,out var quote,out var reason),Is.True,reason);
        var status=enemy.FindStatus(1195,owner.GameObjectId)!;status.Reapply(9,0);fake.Frame(0,game.World.Tick);
        Assert.That(quote!.IsCurrent(),Is.False);Assert.That(transport.TryReadReviewedOutgoingDamageStages(attacker,IncomingDamageType.Physical,out _,out _),Is.False);
        monk.Advance(0);fake.Frame(0,game.World.Tick);monk.Advance(0);fake.Frame(0,game.World.Tick);
        Assert.That(enemy.FindStatus(1195,owner.GameObjectId),Is.SameAs(status));Assert.That(quote.IsCurrent(),Is.False);
        Assert.That(transport.TryReadReviewedOutgoingDamageStages(attacker,IncomingDamageType.Physical,out _,out _),Is.False);
    }
    [TestCase(false)][TestCase(true)] public void OriginalTargetDeathOrDespawnRetiresGrantWithoutFaultOrRetarget(bool despawn)
    {
        Apply();Assert.That(transport.TryReadReviewedOutgoingDamageStages(attacker,IncomingDamageType.Physical,out var quote,out var reason),Is.True,reason);
        var health=enemy.Health;if(despawn)enemy.Despawn();else fake.BattleCharas.ActorAt(enemy.Proxy!.Slot)!.Health=0;
        Assert.DoesNotThrow(()=>monk.Advance(0));fake.Frame(0,game.World.Tick);Assert.That(monk.Faulted,Is.False,monk.Failure);
        Assert.That(quote!.IsCurrent(),Is.False);Assert.That(transport.TryReadReviewedOutgoingDamageStages(attacker,IncomingDamageType.Physical,out _,out _),Is.False);
        Assert.That(owner.FindStatus(1195,owner.GameObjectId),Is.Null);
        if(!despawn)
        {
            fake.BattleCharas.ActorAt(enemy.Proxy!.Slot)!.Health=health;monk.Advance(0);fake.Frame(0,game.World.Tick);
            Assert.That(enemy.FindStatus(1195,owner.GameObjectId),Is.Null);Assert.That(transport.TryReadReviewedOutgoingDamageStages(attacker,IncomingDamageType.Physical,out var empty,out reason),Is.True,reason);Assert.That(empty!.Stages.Single().Numerator,Is.EqualTo(1));
        }
    }
    [TestCase("provider")][TestCase("stacks")][TestCase("lifetime")]
    public void DisagreeingNativeReadbackInvalidatesPreviouslyReviewedStage(string field)
    {
        Apply();Assert.That(transport.TryReadReviewedOutgoingDamageStages(attacker,IncomingDamageType.Physical,out var quote,out var reason),Is.True,reason);
        var native=fake.BattleCharas.ActorAt(enemy.Proxy!.Slot)!;var key=native.Statuses.Keys.Single(k=>k.StatusId==1195);
        native.Statuses[key]=field switch
        {
            "provider"=>native.Statuses[key] with{SourceEntityId=123456},
            "stacks"=>native.Statuses[key] with{Param=2},
            _=>native.Statuses[key] with{RemainingTime=float.NaN}
        };
        var before=monk.Snapshot.GetRawText();var effects=fake.BattleCharas.ActionEffects.Count;
        Assert.That(quote!.IsCurrent(),Is.False);
        Assert.That(transport.TryReadReviewedOutgoingDamageStages(attacker,IncomingDamageType.Physical,out _,out _),Is.False);
        Assert.That(monk.Snapshot.GetRawText(),Is.EqualTo(before));Assert.That(fake.BattleCharas.ActionEffects.Count,Is.EqualTo(effects));
    }
}
