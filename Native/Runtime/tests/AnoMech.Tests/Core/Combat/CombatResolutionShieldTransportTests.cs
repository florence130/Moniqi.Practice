using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Scenarios.Dsr;
namespace AnoMech.Tests;
public sealed class CombatResolutionShieldTransportTests
{
    private FakeGame fake=null!;private Game game=null!;private OwnedWorldCombatTransport transport=null!;
    private SimPartyNpc actor=null!;private CombatActorToken token=null!;
    [SetUp]public void Setup()
    {
        fake=FakeGame.Install();game=new();DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        fake.BattleCharas.Player.ClassJob=25;game.ZoneIn(DsrZone.Instance,SessionMode.Local,_=>{});fake.Frame(1f/60,game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7),_=>{});fake.Frame(1f/60,game.Tick);
        actor=(SimPartyNpc)game.World.Party.Get(0)!;transport=new(game.World,Guid.NewGuid(),()=>1,()=>true,()=>true);
        Assert.That(transport.TryBind(actor,out var bound),Is.True);token=bound!; fake.BattleCharas.ActorAt(actor.Proxy!.Slot)!.Mana=10000; fake.BattleCharas.ActorAt(actor.Proxy.Slot)!.MaxMana=10000;
    }
    [TearDown]public void Stop(){transport.ClearExactShields();game.Dispose();}
    private byte? Hud()=>((ICombatShieldReadback)actor.Proxy!).ReadCombatShieldPercent();
    private void Register(float duration=10)=>Assert.That(transport.RegisterExactShield(token,token,1457,20000,duration,"explicit synthetic20000HP shield fixture",out var reason),Is.True,reason);
    [TestCase(true)] [TestCase(false)]public void StemTheTideCoexistsInEitherRegistrationOrderAndDefersToExplicitOrder(bool warriorFirst)
    {
        fake.BattleCharas.ActorAt(actor.Proxy!.Slot)!.ClassJob=21;
        if(!warriorFirst)Register();
        Assert.That(transport.RegisterWarriorBarrier(token,token,4000,20,out var reason),Is.True,reason);
        if(warriorFirst)Register();
        Assert.That(transport.RegisterWarriorBarrier(token,token,8000,20,out _),Is.False);
        Assert.That(transport.TryPrepareShield(token,24000,1000,[1457u,2680u],"Explicit fixture",out var custom,out reason),Is.True,reason);
        Assert.That(custom!.Preview.Entries.First().Key.StatusId,Is.EqualTo(1457));
        Assert.That(transport.TryPrepareShield(token,24000,5000,out var plan,out reason),Is.True,reason);
        Assert.That(plan!.Preview.Evidence,Does.Contain("Conservative simulation"));
        Assert.That(transport.ConsumeShield(Guid.NewGuid(),plan,out reason),Is.True,reason);
        Assert.That(actor.FindStatus(2680,actor.GameObjectId),Is.Null);Assert.That(actor.FindStatus(1457,actor.GameObjectId),Is.Not.Null);
        Assert.That(Hud(),Is.EqualTo(SimCharacter.ExactShieldDisplayPercent(19000,actor.MaxHealth)));
    }
    [Test]public void StemTheTideRejectsAnUnregisteredShield()
    {
        fake.BattleCharas.ActorAt(actor.Proxy!.Slot)!.ClassJob=21;actor.AddStatus(297,10,sourceObject:actor.GameObjectId);
        Assert.That(transport.RegisterWarriorBarrier(token,token,4000,20,out _),Is.False);
        Assert.That(actor.FindStatus(2680,actor.GameObjectId),Is.Null);
    }
    [Test]public void ConfirmedShieldReadinessRequiresCurrentCensusSourceDurationAndPositiveAmount()
    {
        Register(20);
        Assert.That(transport.HasConfirmedShield(token, token, 1457, 11), Is.True);
        Assert.That(transport.HasConfirmedShield(token, token, 1457, 20), Is.False);
        Assert.That(transport.HasConfirmedShield(token, token, 297, 11), Is.False);
        Assert.That(transport.HasConfirmedShield(token with { InstanceId = Guid.NewGuid() }, token, 1457, 11), Is.False);
        Assert.That(transport.HasConfirmedShield(token, token, 1457, float.NaN), Is.False);
        fake.BattleCharas.ActorAt(actor.Proxy!.Slot)!.ShieldPercent = 0;
        Assert.That(transport.HasConfirmedShield(token, token, 1457, 11), Is.False);
    }
    [Test]public void UncertainShieldCannotSatisfyPreparationEvenWhenItsStatusAndHudRemain()
    {
        Register(20);
        Assert.That(transport.TryPrepareShield(token, 20000, 100, out var plan, out _), Is.True);
        transport.MarkShieldUncertain(Guid.NewGuid(), plan!);
        Assert.That(transport.HasConfirmedShield(token, token, 1457, 11), Is.False);
    }
    [Test]public void ExpiredOrReplacedStatusCannotSatisfyPreparation()
    {
        Register(.1f);
        Assert.That(transport.HasConfirmedShield(token, token, 1457, 0), Is.True);
        fake.Frame(.2f, game.Tick);
        Assert.That(transport.HasConfirmedShield(token, token, 1457, 0), Is.False);
        Register(20);
        actor.AddStatus(1457, 30, 1, true, actor.GameObjectId);
        Assert.That(transport.HasConfirmedShield(token, token, 1457, 11), Is.False);
    }
    [Test]public void PartialThenFullAbsorptionHasExactHudAndManaRefreshDoesNotRestorePercentageShield()
    {
        Register();Assert.That(Hud(),Is.EqualTo(SimCharacter.ExactShieldDisplayPercent(20000,actor.MaxHealth)));
        var status=actor.FindStatus(1457,actor.GameObjectId);Assert.That(status,Is.Not.Null);
        Assert.That(transport.TryPrepareShield(token,20000,10000,out var plan,out var reason),Is.True,reason);
        Assert.That(transport.ConsumeShield(Guid.NewGuid(),plan!,out reason),Is.True,reason);
        Assert.That(Hud(),Is.EqualTo(SimCharacter.ExactShieldDisplayPercent(10000,actor.MaxHealth)));
        Assert.That(actor.TrySpendMana(10),Is.True);Assert.That(Hud(),Is.EqualTo(SimCharacter.ExactShieldDisplayPercent(10000,actor.MaxHealth)));
        Assert.That(transport.TryPrepareShield(token,10000,20000,out plan,out reason),Is.True,reason);
        Assert.That(plan!.Preview.RemainingDamage,Is.EqualTo(10000));
        Assert.That(transport.ConsumeShield(Guid.NewGuid(),plan,out reason),Is.True,reason);Assert.That(Hud(),Is.Zero);
        Assert.That(status!.IsActive,Is.False);actor.RestoreMana(10);Assert.That(Hud(),Is.Zero);
    }
    [Test]public void UnknownPositiveHudOrLogicalShieldRejectsRegistrationAndPreparedQuote()
    {
        fake.BattleCharas.ActorAt(actor.Proxy!.Slot)!.ShieldPercent=5;
        Assert.That(transport.RegisterExactShield(token,token,1457,20000,10,"fixture",out _),Is.False);
        Assert.That(transport.TryPrepareShield(token,0,100,out _,out _),Is.False);
        fake.BattleCharas.ActorAt(actor.Proxy.Slot)!.ShieldPercent=0;actor.AddStatus(297,10,sourceObject:actor.GameObjectId);
        Assert.That(transport.RegisterExactShield(token,token,1457,20000,10,"fixture",out _),Is.False);
    }
    [Test]public void SameSourceLogicalRefreshAndReplacementCannotSilentlyReuseLedgerAmount()
    {
        Register(); Assert.That(transport.TryPrepareShield(token,20000,100,out var quote,out _),Is.True);
        actor.AddStatus(1457,20,1,overrideStacks:true,sourceObject:actor.GameObjectId);
        Assert.That(transport.ShieldPlanCurrent(quote!,out _),Is.False);
        Assert.That(transport.TryPrepareShield(token,20000,100,out _,out _),Is.False);
        actor.RemoveStatus(1457,actor.GameObjectId); actor.AddStatus(1457,20,sourceObject:actor.GameObjectId);
        Assert.That(transport.TryPrepareShield(token,20000,100,out _,out _),Is.False);
    }
    [Test]public void ExpiryDispelAndUncertainInvalidateQuoteWithoutReplenishing()
    {
        Register(.1f);Assert.That(transport.TryPrepareShield(token,20000,100,out var old,out _),Is.True);
        fake.Frame(.2f,game.Tick);Assert.That(transport.ShieldPlanCurrent(old!,out _),Is.False);Assert.That(Hud(),Is.Zero);
        Register();Assert.That(transport.TryPrepareShield(token,20000,100,out old,out _),Is.True);
        actor.RemoveStatus(1457,actor.GameObjectId);Assert.That(transport.ShieldPlanCurrent(old!,out _),Is.False);Assert.That(Hud(),Is.Zero);
        Register();Assert.That(transport.TryPrepareShield(token,20000,100,out old,out _),Is.True);
        transport.MarkShieldUncertain(Guid.NewGuid(),old!);Assert.That(transport.TryPrepareShield(token,20000,100,out _,out _),Is.False);
    }
    [Test]public void ConsumptionWaitsForConfirmationAndDuplicateOrUncertainReceiptsCannotAnnounce()
    {
        var events=new List<CombatConfirmedShieldBreak>();transport.ShieldBroken+=events.Add;
        Register();Assert.That(transport.TryPrepareShield(token,20000,20000,out var plan,out _),Is.True);
        var id=Guid.NewGuid();Assert.That(transport.ConsumeShield(id,plan!,out var reason),Is.True,reason);
        Assert.That(events,Is.Empty);transport.ConfirmShieldConsumption(id,plan!);
        Assert.That(events,Has.Count.EqualTo(1));transport.ConfirmShieldConsumption(id,plan!);
        Assert.That(events,Has.Count.EqualTo(1));
        Register();Assert.That(transport.TryPrepareShield(token,20000,20000,out var uncertain,out _),Is.True);
        var next=Guid.NewGuid();Assert.That(transport.ConsumeShield(next,uncertain!,out reason),Is.True,reason);
        transport.MarkShieldUncertain(next,uncertain!);transport.ConfirmShieldConsumption(next,uncertain!);
        Assert.That(events,Has.Count.EqualTo(1));
    }
    [Test]public void ExpiryDispelRefreshAndWorldCleanupDoNotProduceDamageBreakEvents()
    {
        var events=new List<CombatConfirmedShieldBreak>();transport.ShieldBroken+=events.Add;
        Register(.1f);fake.Frame(.2f,game.Tick);Assert.That(transport.CaptureExactShields(),Is.Empty);
        Register();actor.RemoveStatus(1457,actor.GameObjectId);Assert.That(transport.CaptureExactShields(),Is.Empty);
        Register();actor.AddStatus(1457,20,1,true,actor.GameObjectId);
        Assert.That(transport.TryPrepareShield(token,20000,20000,out _,out _),Is.False);
        transport.ClearExactShields();Assert.That(events,Is.Empty);
    }
}

