using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests.Control;

public sealed class CombatNpcRangeTests
{
    [TestCase(23u,"诗人塔塔露",35249u,25)]
    [TestCase(20u,"武僧塔塔露",35246u,3)]
    public void DynamicRangeReadsTheActualSourcePresetItem(uint job,string name,uint expectedItem,int expectedRange)
    {
        var calls=0;
        byte? Read(uint item,uint owner)
        {calls++;Assert.That(item,Is.EqualTo(expectedItem));Assert.That(owner,Is.EqualTo(job));return(byte)expectedRange;}
        Assert.That(ClientCombatRuntime.SelectNpcActionRange(-1,job,name,Read),Is.EqualTo(expectedRange));
        Assert.That(calls,Is.EqualTo(1));
        Assert.That(ClientCombatRuntime.SelectNpcActionRange(20,job,name,Read),Is.EqualTo(20));
        Assert.That(calls,Is.EqualTo(1),"Explicit spell/area ranges do not inherit a weapon context.");
        Assert.That(ClientCombatRuntime.SelectNpcActionRange(-1,job,"Unknown custom NPC",Read),Is.Null);
        Assert.That(ClientCombatRuntime.SelectNpcActionRange(-2,job,name,Read),Is.Null);
        Assert.That(ClientCombatRuntime.SelectNpcActionRange(-1,job,name,(_,_)=>null),Is.Null);
        Assert.That(ClientCombatRuntime.SelectNpcActionRange(-1,job,name,(_,_)=>0),Is.Null);
        Assert.That(ClientCombatRuntime.SelectNpcActionRange(-1,job,name,(_,_)=>101),Is.Null);
    }

    [TestCase(6,23u,"BRD",25,true)]
    [TestCase(5,20u,"MNK",3,false)]
    public void OriginalSourceAtTwentyMetresAdmitsRangedAndRefusesMeleeWithoutChangingThePlayer(int slot,uint job,string key,int weaponRange,bool accepted)
    {
        var fake=FakeGame.Install();using var game=new Game();
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        fake.BattleCharas.Player.ClassJob=28;
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        var source=(SimPartyNpc)game.World.Party.Get(slot)!;source.SetPosition(Vector3.Zero);
        var enemy=game.World.Children.OfType<SimEnemy>().First(e=>e.Targetable&&e.SpawnConfig.IsHostile);enemy.SetPosition(new Vector3(20,0,0));
        var owned=new OwnedWorldCombatTransport(game.World,Guid.NewGuid(),()=>1,()=>true,()=>true);
        Assert.That(owned.TryBind(source,out var from),Is.True);Assert.That(owned.TryBind(enemy,out var target),Is.True);
        using var engine=new EmbeddedJobEngine();var data=CombatJobNativeData.LoadEmbedded();var results=new List<CombatResolutionResult>();
        CombatJobActionMetadata? Metadata(uint action)=>data.Action(action) is{} row&&
            ClientCombatRuntime.SelectNpcActionRange((int)row.Range,source.ClassJob,source.DisplayName,(_,_)=>checked((byte)weaponRange)) is{} range?row with{Range=range,AttackType=row.AttackType is >=1 and <=6?row.AttackType:(byte)1}:null;
        Assert.That(NpcCombatPresets.TryGet(job,out var preset),Is.True);
        using var model=new CombatJobModelBridge(engine.Dispatch,owned,Metadata,results.Add,"npc-range",key,from!,preset!.Profile,preset.Action.Formula,nativeData:data);
        var action=model.Actions().First(a=>a.Ready&&a.ComboReady&&a.DamagePotency>0&&data.Action(a.ActionId)?.Range==-1);
        Assert.That(Metadata(action.ActionId)!.Range,Is.EqualTo(weaponRange));
        if(accepted)
        {
            Assert.That(model.Press(action.Key,"one",[target!]),Is.True);model.Advance(3);
            Assert.That(results.Any(r=>r.ActionId==action.ActionId&&r.State=="applied"&&r.AppliedDelta>0),Is.True,System.Text.Json.JsonSerializer.Serialize(new{action,results,model.Faulted,model.Failure,enemy.Health,enemy.MaxHealth}));
        }
        else Assert.Throws<InvalidOperationException>(()=>model.Press(action.Key,"one",[target!]));
        Assert.That(model.Faulted,Is.False,model.Failure);
        Assert.That(fake.BattleCharas.Player.ClassJob,Is.EqualTo(28));
    }
}

