using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class CombatSourceMitigationSelectionTests
{
    [TestCase(19u)]
    [TestCase(21u)]
    [TestCase(32u)]
    [TestCase(37u)]
    public void EveryTankSelectsTypedMitigationUsingSourceCooldownOrRemainingCharges(uint job)
    {
        var fake=FakeGame.Install();using var game=new Game();
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        var tank=game.World.Party.AllMembers().OfType<SimPartyNpc>().First();fake.BattleCharas.ActorAt(tank.Proxy!.Slot)!.ClassJob=(byte)job;
        var native=new OwnedWorldCombatTransport(game.World,Guid.NewGuid(),()=>1,()=>true,()=>true);native.TryBind(tank,out var token);
        using var engine=new EmbeddedJobEngine();var data=CombatJobNativeData.LoadEmbedded();NpcCombatPresets.TryGet(job,out var preset);
        var key=CombatJobCatalog.Find(job)!.Key;
        CombatJobActionMetadata? Metadata(uint id)=>data.Action(id) is{} row?row with{AttackType=row.AttackType is >=1 and <=6?row.AttackType:(byte)1}:null;
        using var model=new CombatJobModelBridge(engine.Dispatch,native,Metadata,_=>{},"tank",""+key,token!,preset!.Profile,preset.Action.Formula,nativeData:data);
        var first=CombatJobActionPolicy.SelectUniversalMitigation(key,model,data,Metadata);
        Assert.That(first,Is.Not.Null,key+" must have a typed source-ready mitigation");
        var status=data.Status(key,first!.GrantedResource!)!.Value;
        Assert.That(Mitigation.ByStatusId[status].Damage,Is.InRange(.0001f,.9999f));
        Assert.That(model.Press(first.Key,"first",[token!],true,true,[token!]),Is.True);
        Assert.That(model.CompleteInput("first"),Is.True);model.Advance(1.5);
        Assert.That(tank.FindStatus(status,tank.GameObjectId),Is.Not.Null,"The original source application must produce the native status");
        model.Advance(20);
        var second=CombatJobActionPolicy.SelectUniversalMitigation(key,model,data,Metadata);
        Assert.That(second,Is.Not.Null,"A second imminent buster needs a different ready source action");
        if(second!.ActionId==first.ActionId)
            Assert.That(second.Availability.GetProperty("stacksAvailable").GetInt32(),Is.LessThan(first.Availability.GetProperty("stacksAvailable").GetInt32()),"A ready second charge must come from the source");
        else Assert.That(model.Actions().Single(a=>a.Key==first.Key).Ready,Is.False,"The source cooldown remains authoritative");
    }
}
