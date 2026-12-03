using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.EnemyActions;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class CombatMeleeControlTests
{
    private FakeGame fake=null!;private Game game=null!;private OwnedWorldCombatTransport transport=null!;
    private SimPartyNpc owner=null!;private SimEnemy enemy=null!;private CombatActorToken provider=null!,hostile=null!;
    private EmbeddedJobEngine? engine;private CombatJobModelBridge? bridge;
    private static EnemyCrowdControlProfile SyntheticSusceptibility=>new(EnemyControlDisposition.Susceptible,EnemyControlDisposition.Susceptible,
        "Explicit synthetic eligible enemy; not DSR immunity evidence",new([100,50,25,0],60,"Explicit synthetic diminishing rule, not a retail reset calibration"));
    [SetUp]public void Start()
    {
        fake=FakeGame.Install();game=new();DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        foreach(var member in game.World.Party.AllMembers().OfType<SimPartyNpc>())member.AiEnabled=false;
        owner=game.World.Party.AllMembers().OfType<SimPartyNpc>().First();owner.SetPosition(Vector3.Zero);
        fake.BattleCharas.ActorAt(owner.Proxy!.Slot)!.ClassJob=20;
        enemy=game.World.Children.OfType<SimEnemy>().First(e=>e.Targetable&&e.SpawnConfig.IsHostile);enemy.SetPosition(Vector3.Zero);
        enemy.SpawnConfig=enemy.SpawnConfig with{CrowdControl=SyntheticSusceptibility};
        transport=new(game.World,Guid.NewGuid(),()=>1,()=>true,()=>true);
        transport.TryBind(owner,out var source);provider=source!;transport.TryBind(enemy,out var target);hostile=target!;
        enemy.CancelCast(CastCancelReason.Silent);game.Events.Clear();
    }
    [TearDown]public void Stop(){bridge?.Dispose();engine?.Dispose();game.Dispose();}
    private void CreateSource(string job="MNK")
    {
        var row=CombatJobCatalog.Jobs.Single(j=>j.Key==job);fake.BattleCharas.ActorAt(owner.Proxy!.Slot)!.ClassJob=(byte)row.JobId;
        NpcCombatPresets.TryGet(row.JobId,out var preset);var data=CombatJobNativeData.LoadEmbedded();engine=new();
        bridge=new(engine.Dispatch,transport,data.Action,_=>{},"control",job,provider,preset!.Profile,preset.Action.Formula,nativeData:data);
    }
    private void Arms()
    {
        CreateSource();Assert.That(bridge!.Press("ARMS_LENGTH","arms",[provider],true,true),Is.True);
        Assert.That(bridge.CompleteInput("arms"),Is.True);bridge.Advance(.63);fake.Frame(0,game.World.Tick);
        Assert.That(owner.HasConfirmedKnockbackImmunity,Is.True);
    }
    private void Hit(IncomingDamageType? type,Guid? execution=null,bool shieldOnly=false)
    {
        var native=fake.BattleCharas.ActorAt(owner.Proxy!.Slot)!;var before=native.Health;
        if(!shieldOnly)native.Health--;
        transport.ConfirmIncomingDamage(execution??Guid.NewGuid(),hostile,provider,100,17,0,before,native.Health,shieldOnly?0u:1u,
            shieldOnly?100u:0u,false,type);
    }
    [TestCase("MNK")][TestCase("DRG")][TestCase("NIN")][TestCase("SAM")][TestCase("RPR")][TestCase("VPR")]
    public void LegSweepUsesOriginalApplicationAndThreeSecondStunForAllMelee(string job)
    {
        CreateSource(job);Assert.That(bridge!.Press("LEG_SWEEP","sweep",[hostile],false,true),Is.True);
        Assert.That(bridge.CompleteInput("sweep"),Is.True);bridge.Advance(.624);Assert.That(enemy.FindStatus(2,owner.GameObjectId),Is.Null);
        bridge.Advance(.002);Assert.That(bridge.Faulted,Is.False,bridge.Failure);
        Assert.That(enemy.FindStatus(2,owner.GameObjectId)!.RemainingTime,Is.EqualTo(3));Assert.That(enemy.ActionsLocked,Is.True);
        Assert.That(bridge.AppliedLegSweeps,Is.EqualTo(1));Assert.That(bridge.Actions().Single(a=>a.Key=="LEG_SWEEP").Ready,Is.False);
    }
    [Test]public void PendingOrCancelledOriginalInputCannotApplyStun()
    {
        CreateSource();Assert.That(bridge!.Press("LEG_SWEEP","pending",[hostile],false,true),Is.True);bridge.Advance(.63);
        Assert.That(enemy.FindStatus(2,owner.GameObjectId),Is.Null);Assert.That(bridge.CancelInput("pending"),Is.True);
        bridge.Advance(.1);Assert.That(enemy.FindStatus(2,owner.GameObjectId),Is.Null);Assert.That(bridge.AppliedLegSweeps,Is.Zero);
    }
    [TestCase(EnemyControlDisposition.Unreviewed)][TestCase(EnemyControlDisposition.Immune)]
    public void UnknownAndImmuneTargetsConsumeSweepWithoutChangingTheirClocks(EnemyControlDisposition disposition)
    {
        enemy.SpawnConfig=enemy.SpawnConfig with{CrowdControl=new(disposition,disposition,"Explicit fixture disposition")};
        CreateSource();Assert.That(bridge!.Press("LEG_SWEEP","immune",[hostile],false,true),Is.True);bridge.CompleteInput("immune");bridge.Advance(.63);
        Assert.That(bridge.Faulted,Is.False,bridge.Failure);Assert.That(enemy.FindStatus(2,owner.GameObjectId),Is.Null);
        Assert.That(bridge.AppliedLegSweeps,Is.Zero);Assert.That(bridge.Actions().Single(a=>a.Key=="LEG_SWEEP").Ready,Is.False);
        Assert.That(enemy.ControlledActionTimeFactor,Is.EqualTo(1));
    }
    [Test]public void StunCancelsCastAndScheduledEffectAndBlocksNewActions()
    {
        var action=new EnemyAction(25308){Cast=new(){CastSecondsOverride=2}};
        enemy.Cast(action,owner);Assert.That(enemy.Casting.IsCasting,Is.True);var count=fake.BattleCharas.ActionEffects.Count;
        Assert.That(enemy.ApplyOwnedStun(owner.GameObjectId,3,0,out var reason),Is.True,reason);
        Assert.That(enemy.Casting.IsCasting,Is.False);Assert.That(enemy.TryResolveAndReleaseNow(new EnemyAction(25308),owner),Is.False);
        game.Events.Tick(2.5f);Assert.That(fake.BattleCharas.ActionEffects.Count,Is.EqualTo(count));
        enemy.Tick(3.01f);Assert.That(enemy.ActionsLocked,Is.False);Assert.That(enemy.TryResolveAndReleaseNow(new EnemyAction(25308),owner),Is.True);
    }
    [Test]public void ExplicitResistanceControlsSuccessiveDurationsAndReset()
    {
        foreach(var duration in new[]{3f,1.5f,.75f})
        {
            Assert.That(enemy.ApplyOwnedStun(owner.GameObjectId,3,0,out var reason),Is.True,reason);
            Assert.That(enemy.FindStatus(2,owner.GameObjectId)!.RemainingTime,Is.EqualTo(duration));enemy.RemoveStatus(2,owner.GameObjectId);
        }
        Assert.That(enemy.ApplyOwnedStun(owner.GameObjectId,3,59,out _),Is.False);
        Assert.That(enemy.ApplyOwnedStun(owner.GameObjectId,3,60,out _),Is.True);
        Assert.That(enemy.FindStatus(2,owner.GameObjectId)!.RemainingTime,Is.EqualTo(3));
    }
    [TestCase(IncomingDamageType.Physical,true)][TestCase(IncomingDamageType.Magical,false)]
    public void RetaliationRequiresPhysicalConfirmation(IncomingDamageType type,bool reacts)
    {
        Arms();Hit(type);Assert.That(enemy.FindStatus(9,owner.GameObjectId)!=null,Is.EqualTo(reacts));
        Assert.That(transport.ArmsLengthRetaliations,Is.EqualTo(reacts?1:0));
        if(reacts){Assert.That(enemy.FindStatus(9,owner.GameObjectId)!.RemainingTime,Is.EqualTo(15));Assert.That(enemy.ControlledActionTimeFactor,Is.EqualTo(1.2f));}
    }
    [Test]public void UnknownDamageAndRemovedOriginalGrantCannotRetaliate()
    {
        Arms();Hit(null);Assert.That(enemy.FindStatus(9,owner.GameObjectId),Is.Null);
        owner.RemoveStatus(1209,owner.GameObjectId);fake.Frame(0,game.World.Tick);Hit(IncomingDamageType.Physical);
        Assert.That(enemy.FindStatus(9,owner.GameObjectId),Is.Null);
    }
    [Test]public void ResolutionCarriesValidatedPhysicalTypeIntoConfirmedReaction()
    {
        Arms();var input=Core.Combat.IncomingDamageCalculatorTests.Fixture(provider.EntityId,provider.GameObjectId);
        var feedback=new List<CombatConfirmedIncomingDamage>();transport.IncomingDamageConfirmed+=feedback.Add;
        var request=new CombatResolutionRequest(Guid.NewGuid(),hostile,provider,100,null,new Dictionary<uint,int>(),CombatResolutionFormula.IncomingDamage,null,
            new(100,0,0,0,1,"Explicit synthetic physical response"),new(false,100,"Synthetic target geometry"),ExclusiveResponseOwnership:true,IncomingDamage:input);
        var result=new CombatResolutionService(new CombatActionCatalog([]),transport).Resolve(request);
        Assert.That(result.State,Is.EqualTo("applied"),result.Reason);Assert.That(feedback.Single().DamageType,Is.EqualTo(IncomingDamageType.Physical));
        Assert.That(transport.ArmsLengthRetaliations,Is.EqualTo(1));Assert.That(enemy.FindStatus(9,owner.GameObjectId),Is.Not.Null);
    }
    [Test]public void FullyAbsorbedPhysicalAttackStillRetaliatesAndDuplicateCannotRefresh()
    {
        Arms();var execution=Guid.NewGuid();var health=owner.Health;Hit(IncomingDamageType.Physical,execution,true);
        Assert.That(owner.Health,Is.EqualTo(health));var slow=enemy.FindStatus(9,owner.GameObjectId)!;
        Assert.That(slow,Is.Not.Null);enemy.Tick(1);var remaining=slow.RemainingTime;
        transport.ConfirmIncomingDamage(execution,hostile,provider,100,17,0,health,health,0,100,false,IncomingDamageType.Physical);
        Assert.That(slow.RemainingTime,Is.EqualTo(remaining));Assert.That(transport.ArmsLengthRetaliations,Is.EqualTo(1));
        Assert.Throws<InvalidOperationException>(()=>transport.ConfirmIncomingDamage(execution,hostile,provider,100,17,0,health,health,0,100,false,IncomingDamageType.Magical));
    }
    [Test]public void SlowAffectsExplicitSpellCastAndAutoCadenceButPreservesScriptedTime()
    {
        Assert.That(enemy.ApplyOwnedSlow(owner.GameObjectId,20,15,out _),Is.True);
        enemy.Cast(new EnemyAction(25308){Cast=new(){CastSecondsOverride=2},Cadence=new(EnemyActionSpeedKind.Spell,"spell",2.5f,"Explicit synthetic spell cadence")},owner);
        Assert.That(enemy.Casting.Total,Is.EqualTo(2.4f).Within(.0001));enemy.CancelCast(CastCancelReason.Interrupted);
        var auto=new EnemyAction(25308){Cadence=new(EnemyActionSpeedKind.AutoAttack,"autos",3,"Explicit synthetic auto cadence")};
        Assert.That(enemy.TryResolveAndReleaseNow(auto,owner),Is.True);game.Events.Advance(3.59f);Assert.That(enemy.TryResolveAndReleaseNow(auto,owner),Is.False);
        game.Events.Advance(.02f);Assert.That(enemy.TryResolveAndReleaseNow(auto,owner),Is.True);
        enemy.Cast(new EnemyAction(25308){Cast=new(){CastSecondsOverride=2}},owner);Assert.That(enemy.Casting.Total,Is.EqualTo(2));
    }
    [Test]public void ChangedSlowNativeIdentityCannotAuthorizeCadenceChange()
    {
        Assert.That(enemy.ApplyOwnedSlow(owner.GameObjectId,20,15,out _),Is.True);
        var native=fake.BattleCharas.ActorAt(enemy.Proxy!.Slot)!;var key=native.Statuses.Keys.Single(k=>k.StatusId==9);
        native.Statuses[key]=native.Statuses[key] with{SourceEntityId=12345};Assert.That(enemy.ControlledActionTimeFactor,Is.EqualTo(1));
    }
}
