using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class CombatMnk100SkillsTests
{
    private FakeGame fake=null!;private Game game=null!;private EmbeddedJobEngine engine=null!;
    private OwnedWorldCombatTransport transport=null!;private CombatJobModelBridge monk=null!;
    private SimPartyNpc owner=null!;private SimEnemy enemy=null!;private CombatActorToken source=null!,target=null!;
    private readonly List<CombatResolutionResult> receipts=[];private int sequence;
    [SetUp]public void Start()
    {
        fake=FakeGame.Install();game=new();DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        foreach(var member in game.World.Party.AllMembers().OfType<SimPartyNpc>())member.AiEnabled=false;
        owner=game.World.Party.AllMembers().OfType<SimPartyNpc>().First();owner.SetPosition(Vector3.Zero);
        var actor=fake.BattleCharas.ActorAt(owner.Proxy!.Slot)!;actor.ClassJob=20;actor.MaxHealth=1000000;actor.Health=100000;
        enemy=game.World.Children.OfType<SimEnemy>().First(e=>e.SpawnConfig.IsHostile&&e.Targetable);enemy.SetPosition(Vector3.Zero);
        var hostile=fake.BattleCharas.ActorAt(enemy.Proxy!.Slot)!;hostile.MaxHealth=10000000;hostile.Health=10000000;
        transport=new(game.World,Guid.NewGuid(),()=>1,()=>true,()=>true);transport.TryBind(owner,out var s);source=s!;transport.TryBind(enemy,out var t);target=t!;
        Assert.That(CombatMnk100Profile.TryBuild(CombatMnk100ProfileTests.Stats with{EntityId=source.EntityId},"2026.10.06.0000.0000",[],out var context,out var reason),Is.True,reason);
        engine=new();var data=CombatJobNativeData.LoadEmbedded();
        monk=new(engine.Dispatch,transport,id=>id==25762?data.Action(id):data.Action(id) is{} a?a with{Range=100,AttackType=3}:null,receipts.Add,"mnk100","MNK",source,
            context!.Profile,DirectFormula.PhysicalDamage,nativeData:data,mnk100:context);sequence=0;
    }
    [TearDown]public void Stop(){monk?.Dispose();engine?.Dispose();game?.Dispose();receipts.Clear();}
    private void Advance(double seconds)
    {
        while(seconds>1e-8)
        {
            var step=Math.Min(.05,seconds);fake.Frame((float)step,game.Tick);
            foreach(var character in new SimCharacter[]{owner,enemy})
            {
                var native=fake.BattleCharas.ActorAt(character.Proxy!.Slot)!;
                // FakeCharacter does not tick native status timers.
                foreach(var key in native.Statuses.Keys.ToArray())native.Statuses[key]=native.Statuses[key] with{RemainingTime=Math.Max(0,native.Statuses[key].RemainingTime-(float)step)};
            }
            monk.Advance(step);fake.Frame(0,game.World.Tick);seconds-=step;
        }
        Assert.That(monk.Faulted,Is.False,monk.Failure);
    }
    private string Press(string key,bool healing=false,bool complete=true)
    {
        var seq="input-"+(++sequence);Assert.That(monk.Press(key,seq,healing?[source]:[target],healing,true),Is.True,
            monk.Failure??monk.Actions().Single(a=>a.Key==key).Availability.GetRawText());
        if(complete)Assert.That(monk.CompleteInput(seq),Is.True);return seq;
    }
    private void Buff(string key){Press(key,true);Advance(1.1);}
    private void Hit(string key){Press(key);Advance(2.1);}
    [Test]public void Level92ThreeFormUpgradesApplyTheirActualActionIdsAndForms()
    {
        Hit("LEAPING_OPO");Assert.That(owner.FindStatus(108,owner.GameObjectId),Is.Not.Null);
        Hit("RISING_RAPTOR");Assert.That(owner.FindStatus(109,owner.GameObjectId),Is.Not.Null);
        Hit("POUNCING_COEURL");Assert.That(owner.FindStatus(107,owner.GameObjectId),Is.Not.Null);
        Assert.That(receipts.Where(r=>r.TargetEntityId==target.EntityId&&r.AppliedDelta>0).Select(r=>r.ActionId),Is.EqualTo(new uint[]{36945,36946,36947}));
        Assert.That(monk.Actions().Single(a=>a.Key=="BOOTSHINE").Ready,Is.False);
    }
    [TestCase("RIDDLE_OF_WIND","WINDS_REPLY",(ushort)3842,36949u)][TestCase("RIDDLE_OF_FIRE","FIRES_REPLY",(ushort)3843,36950u)]
    public void HighLevelReplyRequiresAndConsumesOriginalReadiness(string buff,string reply,ushort status,uint action)
    {
        Assert.That(monk.Actions().Single(a=>a.Key==reply).Ready,Is.False);Buff(buff);
        Assert.That(owner.FindStatus(status,owner.GameObjectId),Is.Not.Null);Assert.That(monk.Actions().Single(a=>a.Key==reply).Ready,Is.True);
        Hit(reply);Assert.That(owner.FindStatus(status,owner.GameObjectId),Is.Null);
        Assert.That(monk.Actions().Single(a=>a.Key==reply).Ready,Is.False);
        Assert.That(receipts.Single(r=>r.ActionId==action&&r.AppliedDelta>0).TargetEntityId,Is.EqualTo(target.EntityId));
        if(reply=="FIRES_REPLY")Assert.That(monk.Resource("FORMLESS_FIST"),Is.EqualTo(1));
    }
    [TestCase("RIDDLE_OF_WIND","WINDS_REPLY",15)][TestCase("RIDDLE_OF_FIRE","FIRES_REPLY",20)]
    public void Owned100ReadinessUsesCnExpiryWithoutChangingOriginalSource100(string buff,string reply,double duration)
    {
        Press(buff,true);Advance(duration-.01);Assert.That(monk.Actions().Single(a=>a.Key==reply).Ready,Is.True);
        Advance(.02);Assert.That(monk.Actions().Single(a=>a.Key==reply).Ready,Is.False);
    }
    [Test]public void PendingFireInputDoesNotProjectItsClientStatus()
    {
        var seq=Press("RIDDLE_OF_FIRE",true,false);Advance(.1);Assert.That(owner.FindStatus(3843,owner.GameObjectId),Is.Null);
        Assert.That(monk.CompleteInput(seq),Is.True);fake.Frame(0,game.World.Tick);Assert.That(owner.FindStatus(3843,owner.GameObjectId),Is.Not.Null);
    }
    [Test]public void EnhancedFeintRemainsConfirmedForFifteenSeconds()
    {
        Press("FEINT");Advance(.55);Assert.That(enemy.FindStatus(1195,owner.GameObjectId),Is.Not.Null);
        Advance(10);Assert.That(transport.TryReadReviewedOutgoingDamageStages(target,IncomingDamageType.Physical,out var quote,out var reason),Is.True,reason);
        Assert.That(quote!.Stages.Single().Numerator,Is.EqualTo(90));Advance(5);
        Assert.That(enemy.FindStatus(1195,owner.GameObjectId),Is.Null);
    }
    [Test]public void RiddleOfEarthUsesIncomingReactionInsteadOfImmediateHealingAt100()
    {
        var before=owner.Health;Buff("RIDDLE_OF_EARTH");Assert.That(owner.Health,Is.EqualTo(before));
        Assert.That(receipts.Any(r=>r.ActionId==7394&&r.NominalAmount>0),Is.False);
        Assert.That(owner.FindStatus(1179,owner.GameObjectId),Is.Not.Null);
        Assert.That(monk.Actions().Single(a=>a.Key=="EARTHS_REPLY").HealingPotency,Is.EqualTo(300));
    }
    [Test]public void Thunderclap100ChecksBindBeforeMovingAndSpendingOneCharge()
    {
        fake.BattleCharas.ActorAt(owner.Proxy!.Slot)!.HitboxRadius=.5f;
        fake.BattleCharas.ActorAt(enemy.Proxy!.Slot)!.HitboxRadius=2;
        enemy.SetPosition(new Vector3(0,0,12));
        owner.AddStatus(2,10);owner.Tick(0);
        Assert.That(monk.Actions(25762).Single().Ready,Is.False);
        Assert.That(monk.Press("THUNDERCLAP","bound",[target],deferNative:true),Is.False);
        Assert.That(owner.Position,Is.EqualTo(Vector3.Zero));
        owner.RemoveStatus(2);
        Assert.That(monk.Actions(25762).Single().Ready,Is.True);
        Press("THUNDERCLAP");
        Assert.That(owner.Position, Is.EqualTo(Vector3.Zero));
        Advance(.1);
        Assert.That(owner.Position, Is.EqualTo(Vector3.Zero));
        Advance(.2);
        Assert.That(owner.Position.Z, Is.InRange(.01f, 9.49f));
        Advance(.2);
        Assert.That(owner.Position,Is.EqualTo(new Vector3(0,0,9.5f)));
        Assert.That(owner.ClientPosition,Is.EqualTo(owner.Position));
        Assert.That(monk.Snapshot.GetProperty("cooldowns").EnumerateArray().Single(cd=>cd.GetProperty("key").GetString()=="cd_THUNDERCLAP").GetProperty("stacks").GetInt32(),Is.EqualTo(2));
        Assert.That(receipts,Is.Empty);
    }
    [Test]public void FireAndReadinessContextsPreserveSingleConfirmedBloodbathRecovery()
    {
        Buff("BLOODBATH");Buff("RIDDLE_OF_FIRE");Hit("FIRES_REPLY");
        var parent=receipts.Single(r=>r.ActionId==36950&&r.TargetEntityId==target.EntityId&&r.AppliedDelta>0);var child=receipts.Single(r=>r.ParentExecutionId==parent.ExecutionId);
        Assert.That(child.NominalAmount,Is.EqualTo(parent.AppliedDelta/4));Assert.That(monk.AppliedHitRecoveries,Is.EqualTo(1),monk.HitRecoveryReason);
    }
    [Test]public void Original100AndLegacyOwnershipFlagKeepTheirOriginalEarthSemantics()
    {
        foreach(var flag in new[]{false,true})
        {
            var id="old-"+flag;engine.Dispatch(new{op="create",id,job="MNK",level=100,ownedMnkEarth=flag});
            var action=engine.Dispatch(new{op="actions",id}).GetProperty("actions").EnumerateArray().Single(a=>a.GetProperty("key").GetString()=="RIDDLE_OF_EARTH");
            Assert.That(action.GetProperty("healingPotency").GetInt32(),Is.EqualTo(100));
        }
    }
    [Test]public void ElixirBurstUsesThreeActualBeastChakraAndGrantsLunarNadi()
    {
        Hit("LEAPING_OPO");Buff("PERFECT_BALANCE");
        Hit("LEAPING_OPO");Hit("LEAPING_OPO");Hit("LEAPING_OPO");
        Assert.That(monk.Actions().Single(a=>a.Key=="ELIXIR_BURST").Ready,Is.True);Hit("ELIXIR_BURST");
        Assert.That(receipts.Any(r=>r.ActionId==36948&&r.AppliedDelta>0),Is.True);
        Assert.That(monk.Resource("LUNAR_NADI"),Is.EqualTo(1));
        Assert.That(monk.Resource("BEAST_CHAKRA_1"),Is.Zero);
    }
    [Test]public void ActualConfirmedInjuryStarts100EarthHotAndEnhancedReply()
    {
        Buff("RIDDLE_OF_EARTH");
        Assert.That(transport.TryReadReviewedMitigationStages(source,out var stages,out var reason),Is.True,reason);
        var input=AnoMech.Tests.Core.Combat.IncomingDamageCalculatorTests.Fixture(source.EntityId,source.GameObjectId);
        input=input with{OrderedStages=input.OrderedStages!.SelectMany(s=>s.Kind==IncomingDamageStageKind.Mitigation?stages:new[]{s}).ToArray()};
        var incoming=new List<CombatConfirmedIncomingDamage>();transport.IncomingDamageConfirmed+=incoming.Add;
        var request=new CombatResolutionRequest(Guid.NewGuid(),target,source,100,null,new Dictionary<uint,int>(),CombatResolutionFormula.IncomingDamage,null,
            new(100,0,0,0,1,"Synthetic incoming context; not100 defense calibration"),new(false,100,"Fake geometry"),ExclusiveResponseOwnership:true,IncomingDamage:input);
        Assert.That(new CombatResolutionService(new CombatActionCatalog([]),transport).Resolve(request).State,Is.EqualTo("applied"));
        transport.IncomingDamageConfirmed-=incoming.Add;
        var receipt=incoming.Single();var time=monk.Snapshot.GetProperty("time").GetDouble();
        Assert.That(monk.ObserveIncomingDamage(receipt,time),Is.True);Assert.That(monk.ObserveIncomingDamage(receipt,time),Is.False);
        fake.Frame(0,game.World.Tick);Assert.That(owner.FindStatus(1180,owner.GameObjectId),Is.Not.Null);
        Assert.That(monk.Actions().Single(a=>a.Key=="EARTHS_REPLY").HealingPotency,Is.EqualTo(500));
        Advance(4);Assert.That(receipts.Any(r=>r.ActionId==7394&&r.GlobalSequence==0&&r.NominalAmount>0),Is.True);
    }
    [Test]public void NewReadinessContextDoesNotBroadenLegacyMnkRecoveryChannel()
    {
        owner.AddStatus(3842,10,1,true,owner.GameObjectId);owner.Tick(0);
        Assert.That(transport.HasNeutralRecoveryContext(source,84,CombatDerivedRecoveryChannel.ConfirmedMnk100PhysicalHit,out var reason),Is.True,reason);
        Assert.That(transport.HasNeutralRecoveryContext(source,84,CombatDerivedRecoveryChannel.ConfirmedMnkPhysicalHit,out _),Is.False);
        owner.AddStatus(102,10,1,true,owner.GameObjectId);owner.Tick(0);
        Assert.That(transport.HasNeutralRecoveryContext(source,84,CombatDerivedRecoveryChannel.ConfirmedMnk100PhysicalHit,out _),Is.False);
    }
    [Test]public void Explicit100BrotherhoodRetirementUsesExistingCapacityContract()
    {
        engine.Dispatch(new{op="create",id="capacity100",job="MNK",level=100,ownedMnk100=true,ownedMnkEarth=true});
        engine.Dispatch(new{op="press",id="capacity100",action="BROTHERHOOD",sequence="bh"});
        var state=engine.Dispatch(new{op="advance",id="capacity100",seconds=1});
        var grant=state.GetProperty("partyResourceGrants").EnumerateArray().Single();var revision=grant.GetProperty("revision").GetInt64();
        var result=engine.Dispatch(new{op="retireMnkBrotherhood",id="capacity100",profile="cn-2026.10.06-owned-mnk-brotherhood-lifecycle-v1",sequence="bh",revision});
        Assert.That(result.GetProperty("retired").GetBoolean(),Is.True);
        Assert.That(result.GetProperty("state").GetProperty("resources").EnumerateArray().Single(r=>r.GetProperty("key").GetString()=="CHAKRA").GetProperty("max").GetInt32(),Is.EqualTo(5));
    }
}
