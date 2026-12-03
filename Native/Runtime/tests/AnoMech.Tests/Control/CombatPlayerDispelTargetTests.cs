using AnoMech.Control;using AnoMech.Core.Combat;using AnoMech.Core.Game;using AnoMech.Core.Game.Party;using AnoMech.Core.SimObjects;using AnoMech.Scenarios.Dsr;
namespace AnoMech.Tests.Control;
public sealed class CombatPlayerDispelTargetTests
{
    [Test]public void ActualNativeDispelRecipientRequiresItsExactLivingFriendlyPermission()
    {
        var fake=FakeGame.Install();using var game=new Game();DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        var player=game.Player!;var candidates=game.World.Party.AllMembers().Concat(game.World.Children.OfType<SimCharacter>()).Distinct().ToArray();var friend=candidates.OfType<SimPartyNpc>().First();var enemy=candidates.OfType<SimEnemy>().First(e=>e.SpawnConfig.IsHostile);var metadata=CombatJobNativeData.LoadEmbedded().Action(7568)!;
        SimCharacter? Select(ulong id,CombatJobActionMetadata? row=null)=>ClientCombatRuntime.SelectPlayerDispelRecipient(player,candidates,id,row??metadata);
        Assert.That(Select(friend.GameObjectId.Id),Is.SameAs(friend));Assert.That(Select(player.GameObjectId.Id),Is.SameAs(player));Assert.That(Select(0xDEADBEEF),Is.Null);Assert.That(Select(enemy.GameObjectId.Id),Is.Null);
        Assert.That(Select(friend.GameObjectId.Id,metadata with{CanTargetParty=false}),Is.Null);Assert.That(Select(player.GameObjectId.Id,metadata with{CanTargetSelf=false}),Is.Null);Assert.That(Select(friend.GameObjectId.Id,metadata with{HasTargetPermissions=false}),Is.Null);
        friend.OnKilled(false);Assert.That(Select(friend.GameObjectId.Id),Is.Null);
    }
}
