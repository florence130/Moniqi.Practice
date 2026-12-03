using System.Numerics;
using System.Reflection;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests.Control;

public sealed class CombatResurrectionRuntimeFeedbackTests
{
    [TestCase(true)] [TestCase(false)]
    public void RuntimeDeliversReceiptImmediatelyToExistingModelWithoutCreatingASecondModel(bool retainedModel)
    {
        var fake=FakeGame.Install();using var game=new Game();
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        foreach(var actor in game.World.Party.AllMembers()){actor.SetPosition(Vector3.Zero);if(actor is SimPartyNpc npc)npc.AiEnabled=false;}
        var target=(SimPartyNpc)game.World.Party.Get(0)!;var caster=(SimPartyNpc)game.World.Party.Get(1)!;
        var targetNative=fake.BattleCharas.Find(target.EntityId)!;targetNative.ClassJob=21;targetNative.MaxHealth=targetNative.Health=100003;targetNative.MaxMana=targetNative.Mana=10000;
        fake.BattleCharas.Find(caster.EntityId)!.ClassJob=24;
        var owned=new OwnedWorldCombatTransport(game.World,Guid.NewGuid(),()=>1,()=>true,()=>game.LastRun is{Ended:false});
        Assert.That(owned.TryBind(target,out var recipient),Is.True);Assert.That(owned.TryBind(caster,out var source),Is.True);
        using var engine=new EmbeddedJobEngine();var data=CombatJobNativeData.LoadEmbedded();
        NpcCombatPresets.TryGet(24,out var whm);NpcCombatPresets.TryGet(21,out var war);
        using var raise=new CombatJobModelBridge(engine.Dispatch,owned,data.Action,_=>{},"root-raise","WHM",source!,whm!.Profile,whm.Action.Formula,nativeData:data);
        CombatJobModelBridge? targetModel=retainedModel?new(engine.Dispatch,owned,data.Action,_=>{},"root-target","WAR",recipient!,war!.Profile,war.Action.Formula,nativeData:data):null;
        var runtime=new ClientCombatRuntime(game);const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
        var models=(Dictionary<SimPartyNpc,CombatJobModelBridge>)typeof(ClientCombatRuntime).GetField("liveJobModels",flags)!.GetValue(runtime)!;
        var configure=typeof(ClientCombatRuntime).GetMethod("ConfigureResurrectionFeedback",flags)!;
        decimal? manaAtReceipt=null;var count=0;
        try
        {
            if(targetModel!=null)models.Add(target,targetModel);
            configure.Invoke(runtime,[owned]);configure.Invoke(runtime,[owned]);
            owned.ResurrectionConfirmed+=_=>{count++;manaAtReceipt=targetModel?.Snapshot.GetProperty("resources").EnumerateArray().Single(r=>r.GetProperty("key").GetString()=="MANA").GetProperty("value").GetDecimal();};
            target.OnKilled(false);raise.SetFriendlyParty([source!,recipient!]);
            Assert.That(raise.Press("RAISE","one",[recipient!],true,true,[recipient!]),Is.True);Assert.That(raise.CompleteInput("one"),Is.True);
            for(var i=0;i<120;i++){fake.Frame(.1f,d=>{game.Events.Advance(d);game.World.Tick(d);});raise.Advance(.1,false);targetModel?.Advance(.1,false);}
            Assert.That(raise.Faulted,Is.False,raise.Failure);Assert.That(target.Dead,Is.False);Assert.That(count,Is.EqualTo(1));
            var telemetry=System.Text.Json.JsonSerializer.SerializeToElement(typeof(ClientCombatRuntime).GetProperty("ResurrectionFeedbackSnapshot",flags)!.GetValue(runtime));
            Assert.That(telemetry.GetProperty("Failure").ValueKind,Is.EqualTo(System.Text.Json.JsonValueKind.Null));
            Assert.That(telemetry.GetProperty("Observed").GetInt32(),Is.EqualTo(retainedModel?1:0));
            Assert.That(telemetry.GetProperty("Unmodelled").GetInt32(),Is.EqualTo(retainedModel?0:1));
            Assert.That(models.Count,Is.EqualTo(retainedModel?1:0));
            if(retainedModel)Assert.That(manaAtReceipt,Is.EqualTo(2000));
            else
            {
                targetModel=new(engine.Dispatch,owned,data.Action,_=>{},"root-created-after-raise","WAR",recipient!,war!.Profile,war.Action.Formula,nativeData:data);
                Assert.That(targetModel.Snapshot.GetProperty("resources").EnumerateArray().Single(r=>r.GetProperty("key").GetString()=="MANA").GetProperty("value").GetDecimal(),Is.EqualTo(targetNative.Mana));
            }
        }
        finally{configure.Invoke(runtime,[null]);models.Clear();runtime.Dispose();targetModel?.Dispose();}
    }
}
