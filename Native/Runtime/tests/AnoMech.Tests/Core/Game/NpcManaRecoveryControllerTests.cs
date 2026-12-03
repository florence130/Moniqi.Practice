using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
namespace AnoMech.Tests;
public sealed class NpcManaRecoveryControllerTests
{
    [TestCase(false,false)] [TestCase(true,false)] [TestCase(false,true)]
    public void OwnedReleaseRecoversManaAndDisposeSuppressesDelayedWork(bool disposeBeforeApplication, bool limitBreakActive)
    {
        var fake=FakeGame.Install(); using var game=new Game();
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());
        DalamudServices.Install(nameof(Plugin.Game),game);
        fake.BattleCharas.Player.ClassJob=24;
        game.ZoneIn(DsrZone.Instance,SessionMode.Local,_=>{});fake.Frame(.02f,game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7),_=>{});fake.Frame(.02f,game.Tick);
        foreach(var npc in game.World.Party.AllMembers().OfType<SimPartyNpc>())npc.AiEnabled=false;
        var bot=game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(x=>x.ClassJob==28);
        bot.AiEnabled=true;var actor=fake.BattleCharas.ActorAt(bot.Proxy!.Slot)!;actor.MaxMana=10000;actor.Mana=3000;
        var playerMana=fake.BattleCharas.Player.Mana;
        using var controller=new NpcManaRecoveryController(game.World,_=>true);
        if(limitBreakActive)
        {
            game.World.Party.LimitBreak.Set(3);
            Assert.That(game.World.Party.UseLimitBreak(PartyRole.ShieldHealer),Is.False, "Current party API deliberately supports only tank NPC limit breaks.");
            Assert.That(game.World.Party.IsUsingLimitBreak(bot),Is.False);
            Assert.That(controller.Results,Is.Empty);
            Assert.That(game.World.Party.IsUsingLimitBreak(bot),Is.False);
            return;
        }
        controller.Tick();
        for(var i=0;i<20;i++){fake.Frame(.02f,game.Tick);controller.Tick();}
        Assert.That(controller.Results.Count(x=>x.State=="released"),Is.EqualTo(1));
        if(disposeBeforeApplication)controller.Dispose();
        bot.AiEnabled=false;
        for(var i=0;i<1000;i++){fake.Frame(.02f,game.Tick);controller.Tick();}
        Assert.That(actor.Mana,disposeBeforeApplication?Is.EqualTo(3000):Is.GreaterThan(3000));
        Assert.That(fake.BattleCharas.Player.Mana,Is.EqualTo(playerMana));
        Assert.That(controller.Results.Count(x=>x.State=="released"),Is.EqualTo(1));
        controller.Dispose();
        Assert.That(bot.ActiveStatuses.Any(x=>x.StatusId==1204),Is.False);
    }
}


