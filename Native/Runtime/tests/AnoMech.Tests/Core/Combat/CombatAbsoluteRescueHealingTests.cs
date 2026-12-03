using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class CombatAbsoluteRescueHealingTests
{
    [TestCase(true)] [TestCase(false)]public void BenedictionUsesActualRescueActorAndNativeAllyPermission(bool allyPermission)
    {
        var fake=FakeGame.Install();using var game=new Game{GodMode=true};
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        void Frame()=>fake.Frame(.1f,game.Tick);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);Frame();var scenario=new DsrScenario(DsrStart.P4Rescue,()=>true);
        game.StartScenario(new(scenario,new LocalPartyProvider(),null,0,7));Frame();
        foreach(var npc in game.World.Party.AllMembers().OfType<SimPartyNpc>())npc.AiEnabled=false;
        while(scenario.Encounter.Time<27)Frame();var ally=scenario.FriendlyCombatActors.Single();
        var caster=game.World.Party.AllMembers().OfType<SimPartyNpc>().First();var proxy=fake.BattleCharas.ActorAt(caster.Proxy!.Slot)!;
        proxy.ClassJob=24;proxy.Position=ally.Proxy!.Position;
        var recipient=fake.BattleCharas.ActorAt(ally.Proxy.Slot)!;recipient.MaxHealth=200000;recipient.Health=2000;
        var transport=new OwnedWorldCombatTransport(game.World,Guid.NewGuid(),()=>1,()=>true,()=>true);
        transport.TryBind(caster,out var source);transport.TryBind(ally,out var target);var data=CombatJobNativeData.LoadEmbedded();
        Assert.That(data.Action(140)!.CanTargetAlly,Is.True);Assert.That(game.World.Party.AllMembers().Contains(ally),Is.False);
        var results=new List<CombatResolutionResult>();NpcCombatPresets.TryGet(24,out var preset);using var engine=new EmbeddedJobEngine();
        using var model=new CombatJobModelBridge(engine.Dispatch,transport,id=>data.Action(id) is{} action?action with{CanTargetAlly=allyPermission}:null,
            results.Add,"absolute-rescue","WHM",source!,preset!.Profile,preset.Action.Formula);
        model.SetFriendlyParty([source!]);
        if(!allyPermission)
        {
            Assert.Throws<InvalidOperationException>(()=>model.Press("BENEDICTION","rescue",[target!],true,true));
            Assert.That(recipient.Health,Is.EqualTo(2000));Assert.That(results,Is.Empty);return;
        }
        Assert.That(model.Press("BENEDICTION","rescue",[target!],true,true),Is.True);Assert.That(model.CompleteInput("rescue"),Is.True);
        Assert.That(recipient.Health,Is.EqualTo(2000));model.Advance(.621);Assert.That(model.Faulted,Is.False,model.Failure);
        Assert.That(recipient.Health,Is.EqualTo(200000));Assert.That(results.Single().AppliedDelta,Is.EqualTo(198000));
        Assert.That(results.Single().TargetEntityId,Is.EqualTo(ally.EntityId));
    }
}
