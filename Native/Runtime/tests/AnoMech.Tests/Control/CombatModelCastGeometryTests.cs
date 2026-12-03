using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests.Control;

public sealed class CombatModelCastGeometryTests
{
    [TestCase(28u,"SCH",16546u)]
    [TestCase(24u,"WHM",124u)]
    [TestCase(33u,"AST",3601u)]
    [TestCase(40u,"SGE",24286u)]
    [TestCase(40u,"SGE",24310u)]
    [TestCase(24u,"WHM",135u)]
    public void ActualSelfCenteredAreaCastKeepsItsNativeSelfTargetInsteadOfApproachingTheInjuredMember(uint job,string key,uint actionId)
    {
        var fake=FakeGame.Install();using var game=new Game();
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        var source=(SimPartyNpc)game.World.Party.Get(0)!;var recipient=game.World.Party.Get(1)!;
        fake.BattleCharas.ActorAt(source.Proxy!.Slot)!.ClassJob=(byte)job;
        source.SetPosition(Vector3.Zero);recipient.SetPosition(new Vector3(15,0,0));
        var transport=new OwnedWorldCombatTransport(game.World,Guid.NewGuid(),()=>1,()=>true,()=>true);
        Assert.That(transport.TryBind(source,out var token),Is.True);
        using var engine=new EmbeddedJobEngine();var data=CombatJobNativeData.LoadEmbedded();
        Assert.That(NpcCombatPresets.TryGet(job,out var preset),Is.True);
        using var model=new CombatJobModelBridge(engine.Dispatch,transport,data.Action,_=>{},"cast-geometry",key,
            token!,preset!.Profile,preset.Action.Formula,nativeData:data);
        var action=model.Actions().Single(a=>a.ActionId==actionId);var metadata=data.Action(actionId)!;
        var selected=ClientCombatRuntime.SelectModelCastGeometry(source,recipient,action,metadata,true);
        var area=metadata.Range==0;
        Assert.That(selected.SelfCentered,Is.EqualTo(area));
        Assert.That(selected.Target,Is.SameAs(area?source:recipient));
        Assert.That(recipient.Position,Is.EqualTo(new Vector3(15,0,0)),"Planning never moves the injured member.");
        Assert.That(ClientCombatRuntime.SelectModelCastGeometry(source,recipient,action,metadata,false).Target,Is.SameAs(recipient));
        Assert.That(ClientCombatRuntime.SelectModelCastGeometry(source,recipient,action,metadata with{CanTargetSelf=false},true).Target,Is.SameAs(recipient));
        Assert.That(ClientCombatRuntime.SelectModelCastGeometry(source,recipient,action,metadata with{HasTargetPermissions=false},true).Target,Is.SameAs(recipient));
    }
}
