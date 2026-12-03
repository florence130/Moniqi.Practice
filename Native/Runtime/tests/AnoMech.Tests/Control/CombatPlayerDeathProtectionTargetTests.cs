using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests.Control;

public sealed class CombatPlayerDeathProtectionTargetTests
{
    [Test]
    public void HolmgangRetainsOnlyItsReviewedSelfOrExactLivingHostileBinding()
    {
        var fake=FakeGame.Install();using var game=new Game();
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        var player=game.Player!;
        var candidates=game.World.Party.AllMembers().Concat(game.World.Children.OfType<SimCharacter>()).Distinct().ToArray();
        var enemy=candidates.OfType<SimEnemy>().First(e=>e.Targetable&&e.SpawnConfig.IsHostile);
        var metadata=CombatJobNativeData.LoadEmbedded().Action(43)!;
        SimCharacter? Select(ulong id,CombatJobActionMetadata? row=null,int level=90)=>
            ClientCombatRuntime.SelectPlayerDeathProtectionRecipient(player,candidates,id,row??metadata,"WAR",level);
        Assert.That(Select(player.GameObjectId.Id),Is.SameAs(player));
        Assert.That(Select(enemy.GameObjectId.Id),Is.SameAs(enemy));
        foreach(var friend in candidates.OfType<SimPartyNpc>())Assert.That(Select(friend.GameObjectId.Id),Is.Null);
        foreach(var unknown in new ulong[]{0,0xE0000000,0xDEADBEEF})Assert.That(Select(unknown),Is.Null);
        Assert.That(Select(enemy.GameObjectId.Id,metadata with{CanTargetHostile=false}),Is.Null);
        Assert.That(Select(enemy.GameObjectId.Id,metadata with{HasTargetPermissions=false}),Is.Null);
        Assert.That(Select(player.GameObjectId.Id,metadata with{CanTargetSelf=false}),Is.Null);
        Assert.That(Select(enemy.GameObjectId.Id,level:41),Is.Null);
        enemy.SetTargetable(false);Assert.That(Select(enemy.GameObjectId.Id),Is.Null);
        enemy.SetTargetable(true);enemy.ApplyDamage(enemy.Health,100);Assert.That(Select(enemy.GameObjectId.Id),Is.Null);
        player.OnKilled(false);Assert.That(Select(player.GameObjectId.Id),Is.Null);
    }
    [TestCase("DRK",3638u)]
    [TestCase("PLD",30u)]
    public void SelfProtectionPreservesItsExactSelfIdentityAndVersionedNativePermissions(string job,uint actionId)
    {
        var fake=FakeGame.Install();using var game=new Game();
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        var player=game.Player!;
        var candidates=game.World.Party.AllMembers().Concat(game.World.Children.OfType<SimCharacter>()).Distinct().ToArray();
        var metadata=CombatJobNativeData.LoadEmbedded().Action(actionId)!;
        SimCharacter? Select(ulong id,CombatJobActionMetadata? row=null,string? selectedJob=null,int level=90)=>
            ClientCombatRuntime.SelectPlayerDeathProtectionRecipient(player,candidates,id,row??metadata,selectedJob??job,level);
        Assert.That(Select(player.GameObjectId.Id),Is.SameAs(player));
        foreach(var candidate in candidates.Where(c=>!ReferenceEquals(c,player)))Assert.That(Select(candidate.GameObjectId.Id),Is.Null);
        foreach(var unknown in new ulong[]{0,0xE0000000,0xDEADBEEF})Assert.That(Select(unknown),Is.Null);
        Assert.That(Select(player.GameObjectId.Id,metadata with{CanTargetSelf=false}),Is.Null);
        Assert.That(Select(player.GameObjectId.Id,metadata with{HasTargetPermissions=false}),Is.Null);
        Assert.That(Select(player.GameObjectId.Id,metadata with{ActionId=40}),Is.Null);
        Assert.That(Select(player.GameObjectId.Id,selectedJob:"WAR"),Is.Null);
        Assert.That(Select(player.GameObjectId.Id,level:49),Is.Null);
        player.OnKilled(false);Assert.That(Select(player.GameObjectId.Id),Is.Null);
    }
}
