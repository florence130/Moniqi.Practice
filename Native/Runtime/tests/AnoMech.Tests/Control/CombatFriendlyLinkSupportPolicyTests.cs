using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests.Control;

public sealed class CombatFriendlyLinkSupportPolicyTests
{
    private FakeGame fake=null!;private Game game=null!;private SimCharacter source=null!,tank=null!,otherTank=null!;
    private static readonly CombatJobActionMetadata Metadata=new(24285,30,0,CanTargetSelf:true,CanTargetParty:true,CanTargetHostile:false,HasTargetPermissions:true);
    [SetUp]public void Setup()
    {
        fake=FakeGame.Install();fake.BattleCharas.Player.ClassJob=25;game=new();DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        source=game.World.Party.Get(2)!;tank=game.World.Party.Get(0)!;otherTank=game.World.Party.Get(1)!;
        fake.BattleCharas.ActorAt(source.Proxy!.Slot)!.ClassJob=40;
        source.Proxy.SetPos(new(100,0,100),0);tank.Proxy!.SetPos(new(102,0,100),0);otherTank.Proxy!.SetPos(new(103,0,100),0);
    }
    [TearDown]public void Stop()=>game.Dispose();
    private SimCharacter? Select(CombatJobActionMetadata? metadata=null)=>ClientCombatRuntime.SelectFriendlyLinkSupportRecipient(source,game.World.Party.AllMembers(),metadata??Metadata);
    [Test]public void OpeningLinkUsesAnActualLivingPartyTank()=>Assert.That(Select(),Is.SameAs(tank));
    [Test]public void DeadOrOutOfRangeTankDoesNotPreventSelectingAnotherEligibleTank()
    {
        fake.BattleCharas.ActorAt(tank.Proxy!.Slot)!.Health=0;Assert.That(Select(),Is.SameAs(otherTank));
        fake.BattleCharas.ActorAt(tank.Proxy.Slot)!.Health=100;otherTank.Proxy!.SetPos(new(200,0,100),0);Assert.That(Select(),Is.SameAs(tank));
    }
    [Test]public void NoTankDoesNotFallBackToCasterOrAnUnownedEnemy()
    {
        fake.BattleCharas.ActorAt(tank.Proxy!.Slot)!.Health=0;fake.BattleCharas.ActorAt(otherTank.Proxy!.Slot)!.Health=0;
        Assert.That(Select(),Is.Null);
        var enemy=game.World.Children.OfType<SimEnemy>().First();fake.BattleCharas.ActorAt(enemy.Proxy!.Slot)!.ClassJob=37;
        Assert.That(ClientCombatRuntime.SelectFriendlyLinkSupportRecipient(source,new[]{source,enemy},Metadata),Is.Null);
    }
    [Test]public void MissingNativePermissionOrDynamicRangeDoesNotInventARecipient()
    {
        Assert.That(Select(Metadata with{CanTargetParty=false}),Is.Null);
        Assert.That(Select(Metadata with{HasTargetPermissions=false}),Is.Null);
        Assert.That(Select(Metadata with{Range=-1}),Is.Null);
    }
}
