using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests.Control;

public sealed class CombatResurrectionProbeTests
{
    [TestCase(24u,"WHM",125u)][TestCase(28u,"SCH",173u)][TestCase(27u,"SMN",173u)]
    [TestCase(33u,"AST",3603u)][TestCase(40u,"SGE",24287u)][TestCase(35u,"RDM",7523u)]
    public void ExplicitRaiseProbeRequiresActualReadySourceAndExactOwnedDeadNpcWithoutRelaxingLiveSupport(uint job,string key,uint actionId)
    {
        var fake=FakeGame.Install();using var game=new Game();
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        var player=game.Player!;fake.BattleCharas.Player.ClassJob=(byte)job;
        var target=(SimPartyNpc)game.World.Party.Get(0)!;var party=game.World.Party.AllMembers().ToArray();
        var transport=new OwnedWorldCombatTransport(game.World,Guid.NewGuid(),()=>1,()=>true,()=>true);transport.TryBind(player,out var source);
        using var engine=new EmbeddedJobEngine();var data=CombatJobNativeData.LoadEmbedded();NpcCombatPresets.TryGet(job,out var preset);
        using var model=new CombatJobModelBridge(engine.Dispatch,transport,data.Action,_=>{},"explicit-raise-probe",key,source!,preset!.Profile,preset.Action.Formula,nativeData:data,localPlayer:true);
        var actions=model.Actions();var effects=fake.BattleCharas.ActionEffects.Count;
        SimCharacter? Select(SimCharacter selected,Func<uint,CombatJobActionMetadata?>? metadata=null,IReadOnlyList<CombatJobModelAction>? choices=null)=>
            ClientCombatRuntime.SelectPlayerResurrectionProbeRecipient(player,party,selected,choices??actions,metadata??data.Action,key,90,actionId);
        Assert.That(ClientCombatRuntime.SelectSupportProbeAction(actions,data.Action,key,actionId,90),Is.Null,"No self/empty-target resurrection fallback.");
        Assert.That(ClientCombatRuntime.SelectSupportProbeAction(actions,data.Action,key,actionId,90,false),Is.Not.Null);
        Assert.That(Select(target),Is.Null);target.OnKilled(false);Assert.That(Select(target),Is.SameAs(target));
        Assert.That(GameRuntimeControlAdapter.SelectPracticeSupportRecipient(player,party,"actor:"+target.EntityId.ToString("X8")),Is.Null,"Ordinary support still requires a living recipient.");
        Assert.That(Select(player),Is.Null);var hostile=game.World.Children.OfType<SimEnemy>().First();Assert.That(Select(hostile),Is.Null);
        Assert.That(Select(target,id=>data.Action(id) is{} m?m with{DeadTargetBehaviour=0}:null),Is.Null);
        Assert.That(Select(target,id=>data.Action(id) is{} m?m with{CanTargetParty=false}:null),Is.Null);
        Assert.That(Select(target,choices:actions.Select(a=>a with{Ready=false}).ToArray()),Is.Null);
        Assert.That(Select(target,choices:actions.Select(a=>a with{Resurrection=false}).ToArray()),Is.Null);
        Assert.That(fake.BattleCharas.ActionEffects.Count,Is.EqualTo(effects));Assert.That(target.Health,Is.Zero);Assert.That(corpseMana(),Is.Zero);
        fake.BattleCharas.Player.ClassJob=21;Assert.That(Select(target),Is.Null);fake.BattleCharas.Player.ClassJob=(byte)job;
        target.ClearRunState();Assert.That(Select(target),Is.Null);target.OnKilled(false);target.Despawn();Assert.That(Select(target),Is.Null);
        uint corpseMana()=>fake.BattleCharas.Find(target.EntityId)!.Mana;
    }
}
