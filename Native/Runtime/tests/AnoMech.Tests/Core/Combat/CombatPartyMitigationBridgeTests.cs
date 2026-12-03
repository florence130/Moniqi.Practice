using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
namespace AnoMech.Tests;
public sealed class CombatPartyMitigationBridgeTests
{
    private FakeGame fake=null!;private Game game=null!;private OwnedWorldCombatTransport owned=null!;
    private SimPartyNpc caster=null!,war=null!,distant=null!;private SimEnemy enemy=null!;
    private CombatActorToken source=null!,target=null!,far=null!,hostile=null!;private EmbeddedJobEngine engine=null!;
    private CombatJobModelBridge model=null!;private CombatJobNativeData data=null!;
    [SetUp]public void Start()
    {
        fake=FakeGame.Install();game=new();DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        var bots=game.World.Party.AllMembers().OfType<SimPartyNpc>().ToArray();foreach(var b in bots){b.AiEnabled=false;b.SetPosition(Vector3.Zero);}
        war=bots[0];caster=bots.First(b=>b.ClassJob==23);distant=bots.First(b=>b.ClassJob==22);distant.SetPosition(new Vector3(50,0,0));
        fake.BattleCharas.ActorAt(war.Proxy!.Slot)!.ClassJob=21;fake.BattleCharas.ActorAt(war.Proxy.Slot)!.MaxHealth=84760;fake.BattleCharas.ActorAt(war.Proxy.Slot)!.Health=84760;
        enemy=game.World.Children.OfType<SimEnemy>().First(e=>e.SpawnConfig.IsHostile&&e.Targetable);enemy.Proxy!.SetPos(war.Proxy.Position,0);
        owned=new(game.World,Guid.NewGuid(),()=>1,()=>true,()=>true);owned.TryBind(caster,out var a);source=a!;owned.TryBind(war,out a);target=a!;
        owned.TryBind(distant,out a);far=a!;owned.TryBind(enemy,out a);hostile=a!;engine=new();data=CombatJobNativeData.LoadEmbedded();
    }
    [TearDown]public void Stop(){model?.Dispose();engine.Dispose();game.Dispose();}
    private void Create(string job,uint jobId)
    {
        fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!.ClassJob=(byte)jobId;NpcCombatPresets.TryGet(jobId,out var preset);
        model=new(engine.Dispatch,owned,data.Action,_=>{},"ranged-defense",job,source,preset!.Profile,preset.Action.Formula,nativeData:data);
        model.SetFriendlyParty([source,target,far]);
    }
    private void Apply(string key)
    {
        Assert.That(model.Press(key,"defense",[source],true,true,[source]),Is.True,model.Failure);
        Assert.That(model.CompleteInput("defense"),Is.True,model.Failure);model.Advance(1);
        owned.SynchronizePartyEffects(source,model.ConfirmedGrants(),data.Action);fake.Frame(.01f,game.Tick);
    }
    [TestCase("BRD",23u,"TROUBADOUR",(ushort)1934)]
    [TestCase("MCH",31u,"TACTICIAN",(ushort)1951)]
    [TestCase("DNC",38u,"SHIELD_SAMBA",(ushort)1826)]
    public void RealSourceConfirmedGrantReachesInRangePartyOnceAndExpires(string job,uint jobId,string key,ushort status)
    {
        Create(job,jobId);Assert.That(model.Press(key,"defense",[source],true,true,[source]),Is.True);
        owned.SynchronizePartyEffects(source,model.ConfirmedGrants(),data.Action);Assert.That(caster.FindStatus(status,caster.GameObjectId),Is.Null);
        Assert.That(model.CompleteInput("defense"),Is.True);model.Advance(1);
        owned.SynchronizePartyEffects(source,model.ConfirmedGrants(),data.Action);fake.Frame(.01f,game.Tick);
        Assert.That(model.Faulted,Is.False,model.Failure);Assert.That(war.FindStatus(status,caster.GameObjectId),Is.Not.Null);
        Assert.That(caster.FindStatus(status,caster.GameObjectId),Is.Not.Null);Assert.That(distant.FindStatus(status,caster.GameObjectId),Is.Null);
        Assert.That(((ICombatStatusReadback)war.Proxy!).ReadCombatStatuses()!.Any(s=>s.StatusId==status&&s.SourceEntityId==source.EntityId),Is.True);
        distant.SetPosition(Vector3.Zero);owned.SynchronizePartyEffects(source,model.ConfirmedGrants(),data.Action);
        Assert.That(distant.FindStatus(status,caster.GameObjectId),Is.Null,"Recipient set freezes at application.");
        model.Advance(16);owned.SynchronizePartyEffects(source,model.ConfirmedGrants(),data.Action);
        Assert.That(war.FindStatus(status,caster.GameObjectId),Is.Null);Assert.That(caster.FindStatus(status,caster.GameObjectId),Is.Null);
    }
    [TestCase("BRD",23u,"TROUBADOUR")][TestCase("MCH",31u,"TACTICIAN")][TestCase("DNC",38u,"SHIELD_SAMBA")]
    public void ReviewedNativeStatusProducesActualIncomingReductionAndReceipt(string job,uint jobId,string key)
    {
        Create(job,jobId);Apply(key);
        Assert.That(owned.TryBuildControlledEncounterIncoming(hostile,target,25300,out _,out _),Is.False,"Old neutral entry remains strict.");
        Assert.That(owned.TryBuildReviewedEncounterIncoming(hostile,target,25300,out var quote,out var reason),Is.True,reason);
        Assert.That(quote!.IsCurrent(),Is.True);var calculated=IncomingDamageCalculator.Calculate(quote.Input);
        Assert.That(calculated.Supported,Is.True,calculated.Reason);Assert.That(calculated.HealthDamage,Is.EqualTo(43383));
        var service=new CombatResolutionService(new CombatActionCatalog([]),owned);var id=Guid.NewGuid();
        var delivery=new CombatDeliverySpec(25300,0,0,0,5,"Explicit reference fixture, not retail damage");
        var request=new CombatResolutionRequest(id,hostile,target,25300,null,new Dictionary<uint,int>(),CombatResolutionFormula.IncomingDamage,null,delivery,
            new(false,100,"Actual owned same-position fixture"),ExclusiveResponseOwnership:true,IncomingDamage:quote.Input);
        var result=service.Resolve(request);Assert.That(result.State,Is.EqualTo("applied"),result.Reason);
        Assert.That(result.AppliedDelta,Is.EqualTo(43383));Assert.That(war.Proxy!.Health,Is.EqualTo(84760-43383));
    }
    [Test]public void CancellationNeverProjectsStatusOrRefundsOriginalCooldown()
    {
        Create("MCH",31);Assert.That(model.Press("TACTICIAN","cancel",[source],true,true,[source]),Is.True);
        model.CancelInput("cancel");model.Advance(1);owned.SynchronizePartyEffects(source,model.ConfirmedGrants(),data.Action);
        Assert.That(war.FindStatus(1951,caster.GameObjectId),Is.Null);Assert.That(model.Actions().Single(a=>a.Key=="TACTICIAN").Ready,Is.False);
    }
    [Test]public void ConflictingFamilyIsRejectedPerRecipientWithoutLaterReapplication()
    {
        Create("MCH",31);war.AddStatus(1934,15,1,true,war.GameObjectId);fake.Frame(.01f,game.Tick);Apply("TACTICIAN");
        Assert.That(war.FindStatus(1951,caster.GameObjectId),Is.Null);Assert.That(caster.FindStatus(1951,caster.GameObjectId),Is.Not.Null);
        Assert.That(owned.PartyEffectReason,Does.Contain("Mutually exclusive"));war.RemoveStatus(1934,war.GameObjectId);
        owned.SynchronizePartyEffects(source,model.ConfirmedGrants(),data.Action);Assert.That(war.FindStatus(1951,caster.GameObjectId),Is.Null);
    }
    [Test]public void UnknownStatusAndUnconfirmedMatchingStatusCannotProduceReviewedQuote()
    {
        Create("BRD",23);war.AddStatus(1934,15,1,true,caster.GameObjectId);fake.Frame(.01f,game.Tick);
        Assert.That(owned.TryBuildReviewedEncounterIncoming(hostile,target,25300,out _,out var reason),Is.False);Assert.That(reason,Does.Contain("no unique confirmed"));
        war.RemoveStatus(1934,caster.GameObjectId);Apply("TROUBADOUR");war.AddStatus(2622,10,1,true,war.GameObjectId);fake.Frame(.01f,game.Tick);
        Assert.That(owned.TryBuildReviewedEncounterIncoming(hostile,target,25300,out _,out reason),Is.False);Assert.That(reason,Does.Contain("2622"));
    }
    [Test]public void PreparedQuoteRetiresOnDispellingItsConfirmedStatus()
    {
        Create("DNC",38);Apply("SHIELD_SAMBA");Assert.That(owned.TryBuildReviewedEncounterIncoming(hostile,target,25300,out var quote,out var reason),Is.True,reason);
        war.RemoveStatus(1826,caster.GameObjectId);fake.Frame(.01f,game.Tick);Assert.That(quote!.IsCurrent(),Is.False);
    }
    [Test]public void NativeOnlyForeignConflictIsNotOverwritten()
    {
        Create("DNC",38);fake.BattleCharas.ActorAt(war.Proxy!.Slot)!.Statuses[(1934,12345)]=new StatusSlot(1934,1,10,12345);
        Apply("SHIELD_SAMBA");Assert.That(war.FindStatus(1826,caster.GameObjectId),Is.Null);
        Assert.That(owned.PartyEffectReason,Does.Contain("Mutually exclusive"));
    }
    [Test]public void CancelledInputCannotBeCompletedAgainIntoLatePartyProjection()
    {
        Create("BRD",23);Assert.That(model.Press("TROUBADOUR","cancel-again",[source],true,true,[source]),Is.True);
        Assert.That(model.CancelInput("cancel-again"),Is.True);model.CompleteInput("cancel-again");model.Advance(1);
        owned.SynchronizePartyEffects(source,model.ConfirmedGrants(),data.Action);
        Assert.That(war.FindStatus(1934,caster.GameObjectId),Is.Null);Assert.That(model.Faulted,Is.False,model.Failure);
    }
    [Test]public void ProfilePreservesActual98TraitTierWithoutClaimingNative100Support()
    {
        foreach(var rule in CombatPartyMitigationRules.Embedded.Rules)
        {Assert.That(rule.ReductionAt(90),Is.EqualTo(10));Assert.That(rule.ReductionAt(98),Is.EqualTo(15));Assert.That(rule.ReductionAt(100),Is.EqualTo(15));}
        Assert.That(CombatPartyMitigationRules.Embedded.Find("BRD",7405,"TROUBADOUR",61),Is.Null);
    }
}



