using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class CombatJobFriendlyTargetTests
{
    [Test] public void SourceHealingMayReachARescueAllyButPartyOnlyActionsCannot()
    {
        var fake=FakeGame.Install();using var game=new Game{GodMode=true};
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        fake.BattleCharas.Player.ClassJob=24;void Frame()=>fake.Frame(.1f,game.Tick);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);Frame();var scenario=new DsrScenario(DsrStart.P4Rescue,()=>true);
        game.StartScenario(new(scenario,new LocalPartyProvider(),null,0,7));Frame();
        foreach(var bot in game.World.Party.AllMembers().OfType<SimPartyNpc>())bot.AiEnabled=false;
        while(scenario.Encounter.Time<27)Frame();var ally=scenario.FriendlyCombatActors.Single();
        var healer=game.World.Party.AllMembers().OfType<SimPartyNpc>().Single(a=>a.ClassJob==28);
        fake.BattleCharas.ActorAt(healer.Proxy!.Slot)!.Position=ally.Proxy!.Position;
        var proxy=fake.BattleCharas.ActorAt(ally.Proxy.Slot)!;proxy.MaxHealth=10000;proxy.Health=2000;
        var transport=new OwnedWorldCombatTransport(game.World,Guid.NewGuid(),()=>1,()=>true,()=>true);
        transport.TryBind(healer,out var source);transport.TryBind(ally,out var target);var data=CombatJobNativeData.LoadEmbedded();
        Assert.That(data.Action(190)!.CanTargetAlly,Is.True);NpcCombatPresets.TryGet(28,out var preset);using var engine=new EmbeddedJobEngine();
        using var scholar=new CombatJobModelBridge(engine.Dispatch,transport,data.Action,_=>{},"rescue-sch","SCH",source!,preset!.Profile,preset.Action.Formula);
        Assert.That(scholar.Press("PHYSICK","friendly",[target!],true),Is.True);scholar.Advance(4);
        Assert.That(proxy.Health,Is.GreaterThan(2000));Assert.That(scholar.Faulted,Is.False,scholar.Failure);
        fake.BattleCharas.ActorAt(healer.Proxy.Slot)!.ClassJob=40;NpcCombatPresets.TryGet(40,out var sage);
        using var model=new CombatJobModelBridge(engine.Dispatch,transport,data.Action,_=>{},"rescue-sge","SGE",source!,sage!.Profile,sage.Action.Formula);
        Assert.That(data.Action(model.Actions().Single(a=>a.Key=="HAIMA").ActionId)!.CanTargetAlly,Is.False);
        Assert.Throws<InvalidOperationException>(()=>model.Press("HAIMA","party-only",[target!],true));
        Assert.That(model.Resource("MANA"),Is.EqualTo(10000));Assert.That(model.Faulted,Is.False);
    }
}
