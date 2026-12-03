using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests.Control;

public sealed class CombatPlayerGroundProbeTests
{
    [Test]
    public void OriginalBellPlacementUsesItsGroundContractAndNotOrdinaryTargetPermissions()
    {
        var fake=FakeGame.Install();using var game=new Game();
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        var actor=(SimPartyNpc)game.World.Party.Get(0)!;fake.BattleCharas.ActorAt(actor.Proxy!.Slot)!.ClassJob=24;
        var transport=new OwnedWorldCombatTransport(game.World,Guid.NewGuid(),()=>1,()=>true,()=>true);
        Assert.That(transport.TryBind(actor,out var source),Is.True);
        using var engine=new EmbeddedJobEngine();var data=CombatJobNativeData.LoadEmbedded();NpcCombatPresets.TryGet(24,out var preset);
        using var model=new CombatJobModelBridge(engine.Dispatch,transport,data.Action,_=>{},"ground-probe","WHM",source!,preset!.Profile,preset.Action.Formula,nativeData:data);
        var row=data.Action(25862)!;
        Assert.That(row.CastType,Is.EqualTo(7));Assert.That(row.CanTargetSelf,Is.False);Assert.That(row.CanTargetParty,Is.False);
        var action=ClientCombatRuntime.SelectGroundProbeAction(model.Actions(),data.Action,"WHM",25862,90);
        Assert.That(action,Is.Not.Null);
        Assert.That(ClientCombatRuntime.SelectSupportProbeAction(model.Actions(),data.Action,"WHM",25862,90),Is.Null);
        Assert.That(ClientCombatRuntime.SelectGroundProbeAction(model.Actions(),data.Action,"WHM",28509,90),Is.Null);
        Assert.That(ClientCombatRuntime.SelectGroundProbeAction(model.Actions(),data.Action,"WHM",25862,89),Is.Null);
        Assert.That(ClientCombatRuntime.SelectGroundProbeAction(model.Actions(),_=>row with{CastType=1},"WHM",25862,90),Is.Null);
        Assert.That(ClientCombatRuntime.SelectGroundProbeAction(model.Actions(),_=>row with{Range=20},"WHM",25862,90),Is.Null);
        Assert.That(transport.TryRead(source!,out var nativeActor,out _),Is.True);
        Assert.That(model.Press(action!.Key,"place",[source!],true,true,[source!],groundPosition:nativeActor!.Position),Is.True);
        Assert.That(ClientCombatRuntime.SelectGroundProbeAction(model.Actions(),data.Action,"WHM",25862,90),Is.Null);
    }
}
