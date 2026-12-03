using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests.Control;

public sealed class CombatPlayerPetTargetTests
{
    [Test]
    public void SelectedPetCommandKeepsActualPartyTargetAndNeverFallsBackToOwner()
    {
        var fake=FakeGame.Install();using var game=new Game();
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        var player=game.Player!;var party=game.World.Party.AllMembers().ToArray();var npc=party.OfType<SimPartyNpc>().First();
        var rule=CombatPetCommandRules.Embedded.FindAction("SCH",7437,90)!;
        var metadata=CombatJobNativeData.LoadEmbedded().Action(7437)!;
        Assert.That(rule.InputTarget,Is.EqualTo("selected"));Assert.That(rule.PartyArea,Is.False);
        SimCharacter? Select(ulong target,CombatJobActionMetadata? row=null)=>ClientCombatRuntime.SelectPlayerPetCommandRecipient(player,party,target,rule,row??metadata);
        Assert.That(Select(npc.GameObjectId.Id),Is.SameAs(npc));
        Assert.That(Select(player.GameObjectId.Id),Is.SameAs(player));
        Assert.That(Select(0xDEADBEEFu),Is.Null);
        Assert.That(Select(game.World.Children.OfType<SimEnemy>().First().GameObjectId.Id),Is.Null);
        Assert.That(Select(npc.GameObjectId.Id,metadata with{CanTargetParty=false}),Is.Null);
        Assert.That(Select(player.GameObjectId.Id,metadata with{CanTargetSelf=false}),Is.Null);
        Assert.That(Select(npc.GameObjectId.Id,metadata with{HasTargetPermissions=false}),Is.Null);
        npc.OnKilled(false);Assert.That(Select(npc.GameObjectId.Id),Is.Null);
    }

    [Test]
    public void AreaPetOwnerCommandRetainsSelfOnlyInputDespitePartyEffect()
    {
        var fake=FakeGame.Install();using var game=new Game();
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        var player=game.Player!;var party=game.World.Party.AllMembers().ToArray();var npc=party.OfType<SimPartyNpc>().First();
        var rule=CombatPetCommandRules.Embedded.FindAction("SCH",16546,90)!;
        var metadata=CombatJobNativeData.LoadEmbedded().Action(16546)!;
        Assert.That(rule.InputTarget,Is.EqualTo("self"));Assert.That(rule.PartyArea,Is.True);
        Assert.That(ClientCombatRuntime.SelectPlayerPetCommandRecipient(player,party,player.GameObjectId.Id,rule,metadata),Is.SameAs(player));
        Assert.That(ClientCombatRuntime.SelectPlayerPetCommandRecipient(player,party,npc.GameObjectId.Id,rule,metadata with{CanTargetParty=true}),Is.Null);
        Assert.That(ClientCombatRuntime.SelectPlayerPetCommandRecipient(player,party,player.GameObjectId.Id,rule,metadata with{Range=30}),Is.Null);
    }
}
