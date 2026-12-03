using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests.Control;

public sealed class CombatExplicitFriendlyLinkPolicyTests
{
    [TestCase(33u,"AST",3612u,false)][TestCase(40u,"SGE",24285u,true)]
    public void ReviewedExplicitLinksDoNotEnterTheOldAutomaticOpeningPolicy(uint job,string key,uint actionId,bool automatic)
    {
        var fake=FakeGame.Install();using var game=new Game();
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        var actor=(SimPartyNpc)game.World.Party.Get(0)!;fake.BattleCharas.ActorAt(actor.Proxy!.Slot)!.ClassJob=(byte)job;
        var transport=new OwnedWorldCombatTransport(game.World,Guid.NewGuid(),()=>1,()=>true,()=>true);transport.TryBind(actor,out var source);
        using var engine=new EmbeddedJobEngine();var data=CombatJobNativeData.LoadEmbedded();NpcCombatPresets.TryGet(job,out var preset);
        using var model=new CombatJobModelBridge(engine.Dispatch,transport,data.Action,_=>{},"explicit-link-policy",key,source!,preset!.Profile,preset.Action.Formula,nativeData:data);
        var actions=model.Actions();var link=actions.Single(a=>a.ActionId==actionId);
        Assert.That(link.FriendlyLink,Is.True);Assert.That(link.Ready,Is.True);Assert.That(link.ExplicitFriendlyLink,Is.EqualTo(!automatic));
        var chosen=ClientCombatRuntime.SelectAutomaticFriendlyLinkAction(actions);
        Assert.That(chosen?.ActionId==actionId,Is.EqualTo(automatic));
        Assert.That(ClientCombatRuntime.SelectAutomaticFriendlyLinkAction(actions.Select(a=>a with{Ready=false})),Is.Null);
        Assert.That(ClientCombatRuntime.SelectSupportProbeAction(actions,data.Action,key,actionId,90,false),Is.SameAs(link),"Manual and explicit native probe admissions retain actual recipient metadata.");
    }
}
