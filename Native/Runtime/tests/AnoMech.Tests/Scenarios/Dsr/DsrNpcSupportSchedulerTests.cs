using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
namespace AnoMech.Tests;
public sealed class DsrNpcSupportSchedulerTests
{
    private sealed class Resolver(SimCharacter target) : IPartyCombatResolver
    {
        public int Begun, Released, Cancelled, Offensive;
        public bool TryPrepare(SimWorld world,SimPartyNpc source,SimEnemy enemy,NpcCombatPreset preset,out PartyCastPlan? plan)
        { Offensive++;plan=null;return false; }
        public bool Resolve(SimWorld world,SimPartyNpc source,SimEnemy enemy,NpcCombatPreset preset,Guid id)=>throw new InvalidOperationException();
        public bool TryPrepareSupport(SimWorld world,SimPartyNpc source,NpcCombatPreset preset,out PartySupportPlan? plan)
        {plan=new(target,new(1,2.5f,400,30,190));return true;}
        public bool BeginPrepared(SimWorld world,SimPartyNpc source,NpcCombatPreset preset,PartyCastPlan plan){Begun++;return true;}
        public void CancelPrepared(SimPartyNpc source,PartyCastPlan plan)=>Cancelled++;
        public bool ResolveSupportPrepared(SimWorld world,SimPartyNpc source,SimCharacter actual,NpcCombatPreset preset,Guid id,PartyCastPlan plan)
        {Assert.That(actual,Is.SameAs(target));Released++;actual.ApplyHealing(1000);return true;}
    }
    [TestCase("release")] [TestCase("move")] [TestCase("target-death")] [TestCase("leave")]
    public void SupportWorksWithoutEnemyAndOnlyValidReleaseSpendsMana(string operation)
    {
        var fake=FakeGame.Install();using var game=new Game();
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());
        DalamudServices.Install(nameof(Plugin.Game),game);
        fake.BattleCharas.Player.ClassJob=24;
        game.ZoneIn(DsrZone.Instance,SessionMode.Local,_=>{});fake.Frame(.02f,game.Tick);
        var scenario=new DsrScenario(DsrStart.P1Knights);
        game.StartScenario(new(scenario,new LocalPartyProvider(),null,0,7),_=>{});fake.Frame(.02f,game.Tick);
        foreach(var bot in game.World.Party.AllMembers().OfType<SimPartyNpc>())bot.AiEnabled=false;
        var source=game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(x=>x.ClassJob==28);
        source.AiEnabled=true;source.StopMoving();var target=game.World.Party.Get(0)!;
        var proxy=fake.BattleCharas.ActorAt(source.Proxy!.Slot)!;proxy.MaxMana=proxy.Mana=10000;
        var targetProxy=fake.BattleCharas.ActorAt(target.Proxy!.Slot)!;targetProxy.MaxHealth=10000;targetProxy.Health=5000;
        var resolver=new Resolver(target);var scheduler=new DsrNpcCombat(resolver);
        var noEnemies=new Dictionary<string,SimEnemy>();
        scheduler.Update(scenario.Encounter,game.World,noEnemies);
        Assert.That(resolver.Begun,Is.EqualTo(1));Assert.That(proxy.Mana,Is.EqualTo(10000));
        Assert.That(resolver.Offensive,Is.Zero);
        if(operation=="move")source.SetPosition(source.Position+new System.Numerics.Vector3(1,0,0));
        if(operation=="target-death")target.ApplyDamage(target.Health,26971);
        if(operation=="leave"){game.Leave();fake.Frame(.02f,game.Tick);}
        else scheduler.Update(scenario.Encounter,game.World,noEnemies);
        source.Casting.Tick(2);game.World.Events.Tick(2);fake.BattleCharas.Tick(2);
        source.Casting.Tick(2);game.World.Events.Tick(2);fake.BattleCharas.Tick(2);
        Assert.That(resolver.Released,Is.EqualTo(operation=="release"?1:0));
        if(operation!="leave")Assert.That(proxy.Mana,Is.EqualTo(operation=="release"?9600:10000));
        if(operation=="release")Assert.That(targetProxy.Health,Is.EqualTo(6000));
        if(operation is "move" or "target-death")Assert.That(resolver.Cancelled,Is.EqualTo(1));
    }

    [TestCase("release")] [TestCase("untargetable")] [TestCase("unowned")] [TestCase("hostile")]
    public void NonPartySupportRequiresAnOwnedTargetableAllyAtPreparationAndRelease(string operation)
    {
        var fake=FakeGame.Install();using var game=new Game { GodMode=true };
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());
        DalamudServices.Install(nameof(Plugin.Game),game);
        fake.BattleCharas.Player.ClassJob=24;
        void Frame()=>fake.Frame(.1f,game.Tick);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);Frame();
        var scenario=new DsrScenario(DsrStart.P4Rescue,()=>true);
        game.StartScenario(new(scenario,new LocalPartyProvider(),null,0,7));Frame();
        foreach(var bot in game.World.Party.AllMembers().OfType<SimPartyNpc>())bot.AiEnabled=false;
        var source=game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(npc=>npc.ClassJob==28);
        source.AiEnabled=true;source.StopMoving();
        var sourceProxy=fake.BattleCharas.ActorAt(source.Proxy!.Slot)!;sourceProxy.MaxMana=sourceProxy.Mana=10000;
        var target=game.World.Children.OfType<SimEnemy>().Single(actor=>actor.BNpcBaseId==(operation=="hostile"?0x313B:0x333D));
        source.SetPosition(target.Position);
        var targetProxy=fake.BattleCharas.ActorAt(target.Proxy!.Slot)!;targetProxy.MaxHealth=10000;targetProxy.Health=5000;
        var resolver=new Resolver(target);var scheduler=new DsrNpcCombat(resolver);
        var actors=new Dictionary<string,SimEnemy> { [operation=="hostile"?"SerCharibert":"Haurchefant"]=target };
        scheduler.Update(scenario.Encounter,game.World,actors);
        Assert.That(resolver.Begun,Is.Zero,"Hidden or not-yet-targetable allies cannot receive a prepared heal.");
        while(scenario.Encounter.Time<27)Frame();
        if(operation=="unowned")actors.Clear();
        scheduler.Update(scenario.Encounter,game.World,actors);
        var admitted=operation is "release" or "untargetable";
        Assert.That(resolver.Begun,Is.EqualTo(admitted?1:0));
        if(operation=="untargetable")target.SetTargetable(false);
        source.Casting.Tick(2);game.World.Events.Tick(2);fake.BattleCharas.Tick(2);
        source.Casting.Tick(2);game.World.Events.Tick(2);fake.BattleCharas.Tick(2);
        Assert.That(resolver.Released,Is.EqualTo(operation=="release"?1:0));
        Assert.That(sourceProxy.Mana,Is.EqualTo(operation=="release"?9600:10000));
        Assert.That(targetProxy.Health,Is.EqualTo(operation=="release"?6000:5000));
    }
}

