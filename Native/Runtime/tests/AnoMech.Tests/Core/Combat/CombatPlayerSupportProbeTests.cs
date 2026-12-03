using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class CombatPlayerSupportProbeTests
{
    [Test]public void ExplicitSupportChainReservesEachActionOnceEvenAfterAnUnknownAttempt()
    {
        var ledger=new PracticeSupportProbeReservations();var run=new object();
        foreach(var action in new uint[]{17215,16545,16546})
        {
            Assert.That(ledger.CanReserve(run,action),Is.True);ledger.Reserve(run,action);
            Assert.That(ledger.CanReserve(run,action),Is.False);
            Assert.Throws<InvalidOperationException>(()=>ledger.Reserve(run,action));
        }
        Assert.That(ledger.CanReserve(null,17215),Is.False);Assert.That(ledger.CanReserve(run,0),Is.False);
        var next=new object();Assert.That(ledger.CanReserve(next,17215),Is.True);ledger.Reserve(next,17215);
        Assert.That(ledger.CanReserve(next,17215),Is.False);
    }
    [TestCase(28u,"SCH",17215u)] [TestCase(27u,"SMN",25798u)] [TestCase(28u,"SCH",16545u)] [TestCase(28u,"SCH",16546u)]
    [TestCase(28u,"SCH",166u)]
    [TestCase(28u,"SCH",25867u)] [TestCase(21u,"WAR",40u)]
    [TestCase(32u,"DRK",3638u)]
    [TestCase(21u,"WAR",43u)]
    [TestCase(19u,"PLD",30u)]
    [TestCase(40u,"SGE",24305u)] [TestCase(40u,"SGE",24311u)]
    [TestCase(24u,"WHM",140u)] [TestCase(37u,"GNB",25758u)]
    [TestCase(21u,"WAR",3552u)] [TestCase(37u,"GNB",16151u)]
    [TestCase(40u,"SGE",24303u)] [TestCase(35u,"RDM",7514u)]
    [TestCase(27u,"SMN",25799u)] [TestCase(30u,"NIN",2241u)]
    [TestCase(40u,"SGE",24310u)]
    [TestCase(19u,"PLD",3541u)]
    [TestCase(23u,"BRD",7405u)] [TestCase(31u,"MCH",16889u)] [TestCase(38u,"DNC",16012u)]
    [TestCase(20u,"MNK",7542u)] [TestCase(22u,"DRG",7542u)] [TestCase(30u,"NIN",7542u)]
    [TestCase(34u,"SAM",7542u)] [TestCase(39u,"RPR",7542u)] [TestCase(41u,"VPR",7542u)]
    public void ActualSourceSupportAndNativePermissionsAdmitOnceUntilItsOriginalCooldown(uint job,string key,uint actionId)
    {
        var fake=FakeGame.Install();using var game=new Game();
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        var actor=(SimPartyNpc)game.World.Party.Get(0)!;fake.BattleCharas.ActorAt(actor.Proxy!.Slot)!.ClassJob=(byte)job;
        var transport=new OwnedWorldCombatTransport(game.World,Guid.NewGuid(),()=>1,()=>true,()=>true);
        Assert.That(transport.TryBind(actor,out var source),Is.True);
        using var engine=new EmbeddedJobEngine();var data=CombatJobNativeData.LoadEmbedded();
        Assert.That(NpcCombatPresets.TryGet((byte)job,out var preset),Is.True);
        using var model=new CombatJobModelBridge(engine.Dispatch,transport,data.Action,_=>{},"support",key,source!,preset!.Profile,preset.Action.Formula,nativeData:data);
        if(actionId==166)
        {
            Assert.That(ClientCombatRuntime.SelectSupportProbeAction(model.Actions(),data.Action,key,actionId,90),Is.Null);
            var enemy=game.World.Children.OfType<SimEnemy>().First(e=>e.SpawnConfig.IsHostile);
            Assert.That(transport.TryBind(enemy,out var hostile),Is.True);
            Assert.That(model.Press("BROIL_IV","enter-combat",[hostile!]),Is.True);model.Advance(4);
            Assert.That(ClientCombatRuntime.SelectSupportProbeAction(model.Actions(),data.Action,key,actionId,90,false),Is.Null);
        }
        if(actionId==16546)
        {
            model.SetFriendlyParty([source!]);
            Assert.That(ClientCombatRuntime.SelectSupportProbeAction(model.Actions(),data.Action,key,actionId,90),Is.Null);
            Assert.That(model.Press("SUMMON_SERAPH","explicit-seraph",[source!],true,true,[source!]),Is.True);
            Assert.That(model.CompleteInput("explicit-seraph"),Is.True);model.Advance(1);fake.Frame(.1f,game.World.Tick);model.Advance(.1);
        }
        var selected=ClientCombatRuntime.SelectSupportProbeAction(model.Actions(),data.Action,key,actionId,90);
        Assert.That(selected,Is.Not.Null,System.Text.Json.JsonSerializer.Serialize(new{Action=model.Actions().SingleOrDefault(a=>a.ActionId==actionId),Native=data.Action(actionId)}));
        var attack=model.Actions().First(a=>a.DamagePotency>0);
        Assert.That(ClientCombatRuntime.SelectSupportProbeAction(model.Actions(),data.Action,key,attack.ActionId,90),Is.Null);
        Assert.That(ClientCombatRuntime.SelectSupportProbeAction(model.Actions(),_=>null,key,actionId,90),Is.Null);
        if(actionId is 17215 or 25798 or 16545 or 16546 or 3638 or 43 or 30)
            Assert.That(ClientCombatRuntime.SelectSupportProbeAction(model.Actions(),data.Action,key,actionId,90,false),Is.Null);
        Assert.That(model.Press(selected!.Key,"support-once",[source!],true,true,[source!]),Is.True);
        Assert.That(ClientCombatRuntime.SelectSupportProbeAction(model.Actions(),data.Action,key,actionId,90),Is.Null);
    }

    [TestCase(24u,"WHM",140u,true)] [TestCase(30u,"NIN",7542u,false)] [TestCase(19u,"PLD",3541u,true)]
    [TestCase(28u,"SCH",25867u,true)] [TestCase(21u,"WAR",40u,false)]
    [TestCase(32u,"DRK",3638u,false)]
    [TestCase(21u,"WAR",43u,false)]
    [TestCase(19u,"PLD",30u,false)]
    public void PartySupportRequiresItsActualNativePartyPermission(uint job,string key,uint actionId,bool expected)
    {
        var fake=FakeGame.Install();using var game=new Game();
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        var actor=(SimPartyNpc)game.World.Party.Get(0)!;fake.BattleCharas.ActorAt(actor.Proxy!.Slot)!.ClassJob=(byte)job;
        var transport=new OwnedWorldCombatTransport(game.World,Guid.NewGuid(),()=>1,()=>true,()=>true);transport.TryBind(actor,out var source);
        using var engine=new EmbeddedJobEngine();var data=CombatJobNativeData.LoadEmbedded();NpcCombatPresets.TryGet(job,out var preset);
        using var model=new CombatJobModelBridge(engine.Dispatch,transport,data.Action,_=>{},"party-support",key,source!,preset!.Profile,preset.Action.Formula,nativeData:data);
        var selected=ClientCombatRuntime.SelectSupportProbeAction(model.Actions(),data.Action,key,actionId,90,false);
        Assert.That(selected!=null,Is.EqualTo(expected));
        Assert.That(ClientCombatRuntime.SelectSupportProbeAction(model.Actions(),id=>data.Action(id) is{} row?row with{CanTargetParty=false}:null,key,actionId,90,false),Is.Null);
    }

    [Test]
    public void PartySupportSelectionRetainsOwnedLivingIdentityAndRejectsEnemyUnknownAndDeadRecipients()
    {
        var fake=FakeGame.Install();using var game=new Game();
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        var player=game.Player!;var party=game.World.Party.AllMembers().ToArray();var npc=party.OfType<SimPartyNpc>().First();
        var id="actor:"+npc.EntityId.ToString("X8");
        Assert.That(GameRuntimeControlAdapter.SelectPracticeSupportRecipient(player,party,""),Is.SameAs(player));
        Assert.That(GameRuntimeControlAdapter.SelectPracticeSupportRecipient(player,party,id),Is.SameAs(npc));
        Assert.That(GameRuntimeControlAdapter.SelectPracticeSupportRecipient(player,party,"actor:DEADBEEF"),Is.Null);
        var enemy=game.World.Children.OfType<SimEnemy>().First();
        Assert.That(GameRuntimeControlAdapter.SelectPracticeSupportRecipient(player,party.Append(enemy),"actor:"+enemy.EntityId.ToString("X8")),Is.Null);
        npc.OnKilled(false);Assert.That(GameRuntimeControlAdapter.SelectPracticeSupportRecipient(player,party,id),Is.Null);
    }
}
