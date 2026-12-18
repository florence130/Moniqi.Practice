using AnoMech.Control;
using AnoMech.Core.Combat;
using AnoMech.Core.Combat.Player;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests.Control;

public sealed class CombatPlayerResurrectionTargetTests
{
    private sealed class PartyWithPeer : IPartyProvider
    {
        public IReadOnlyList<PartySlot?> Roster(uint playerJob)
        {
            var slots = new LocalPartyProvider().Roster(playerJob).ToArray();
            var index = Array.FindIndex(slots, slot => slot is BotSlot);
            slots[index] = new PuppetSlot(((BotSlot)slots[index]!).Preset);
            return slots;
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ManualRaiseKeepsOnlyTheBoundPlayerCorpse(bool remote)
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local);
        fake.Frame(.1f, game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights), new PartyWithPeer(), null, 0, 7));
        fake.Frame(.1f, game.Tick);
        var party = game.World.Party.AllMembers().ToArray();
        var caster = party.OfType<SimPartyNpc>().First();
        fake.BattleCharas.Find(caster.EntityId)!.ClassJob = 24;
        SimCharacter target = remote ? party.OfType<SimNetworkPuppet>().Single() : game.Player!;
        caster.SetPosition(target.Position);
        var row = CombatJobNativeData.LoadEmbedded().Action(125)!;
        var spell = new CombatJobModelAction("RAISE", 125, true, 8, 2.5f, 2400, default, Resurrection: true);
        long generation = 1;
        var world = new OwnedWorldCombatTransport(game.World, Guid.NewGuid(), () => generation, () => true, () => true);
        SimCharacter? Select(OwnedWorldCombatTransport? transport) => ClientCombatRuntime.SelectPlayerResurrectionRecipient(
            caster, party, target.GameObjectId.Id, row, "WHM", 90, transport);
        Assert.That(Select(world), Is.Null);
        if (target is SimNetworkPuppet peer) peer.OnKilled(false);
        else game.Player!.OnKilled(false);
        Assert.That(Select(null), Is.Null);
        Assert.That(Select(world), Is.SameAs(target));
        var resolved = PlayerTargeting.ResolveManual(caster, spell, row, target, false, null);
        Assert.That(resolved?.Actor, Is.SameAs(target));
        Assert.That(resolved?.Offensive, Is.False);
        Assert.That(world.TryBind(target, out var chosen), Is.True);
        (CombatActorToken[] Targets, CombatActorToken[] Friends) Effects() =>
            PlayerTargeting.PartyEffects(world, party, caster, target, chosen!, spell, row, false, false);
        var effects = Effects();
        Assert.That(effects.Targets, Is.EqualTo(new[] { chosen }));
        Assert.That(effects.Friends, Is.EqualTo(new[] { chosen }));
        generation++;
        Assert.That(Effects().Targets, Is.Empty);
        Assert.That(Effects().Friends, Is.Empty);
    }

    [TestCase(24u,"WHM",125u,12)]
    [TestCase(28u,"SCH",173u,12)]
    [TestCase(33u,"AST",3603u,12)]
    [TestCase(40u,"SGE",24287u,12)]
    [TestCase(27u,"SMN",173u,12)]
    [TestCase(35u,"RDM",7523u,64)]
    public void OriginalDeadTargetPermissionSelectsOnlyExactOwnedDeadNpc(uint jobId,string job,uint actionId,int minimumLevel)
    {
        var fake=FakeGame.Install();using var game=new Game();
        DalamudServices.Install(nameof(Plugin.Log),TraceLog.Create(()=>game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config),new Configuration());DalamudServices.Install(nameof(Plugin.Game),game);
        game.ZoneIn(DsrZone.Instance,SessionMode.Local);fake.Frame(.1f,game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights),new LocalPartyProvider(),null,0,7));fake.Frame(.1f,game.Tick);
        var player=game.Player!;fake.BattleCharas.Player.ClassJob=(byte)jobId;
        var candidates=game.World.Party.AllMembers().Concat(game.World.Children.OfType<SimCharacter>()).Distinct().ToArray();
        var target=candidates.OfType<SimPartyNpc>().First();
        var enemy=candidates.OfType<SimEnemy>().First(e=>e.Targetable&&e.SpawnConfig.IsHostile);
        var metadata=CombatJobNativeData.LoadEmbedded().Action(actionId)!;
        SimCharacter? Select(ulong id,CombatJobActionMetadata? row=null,int level=90,string? key=null)=>
            ClientCombatRuntime.SelectPlayerResurrectionRecipient(player,candidates,id,row??metadata,key??job,level);
        Assert.That(metadata.DeadTargetBehaviour,Is.EqualTo(1));
        Assert.That(Select(target.GameObjectId.Id),Is.Null);
        target.OnKilled(false);
        Assert.That(Select(target.GameObjectId.Id),Is.SameAs(target));
        Assert.That(Select(target.GameObjectId.Id,level:minimumLevel),Is.SameAs(target));
        Assert.That(Select(target.GameObjectId.Id,level:minimumLevel-1),Is.Null);
        foreach(var id in new ulong[]{0,0xE0000000,0xDEADBEEF,player.GameObjectId.Id})Assert.That(Select(id),Is.Null);
        Assert.That(Select(enemy.GameObjectId.Id),Is.Null);enemy.ApplyDamage(enemy.Health,100);Assert.That(Select(enemy.GameObjectId.Id),Is.Null);
        Assert.That(Select(target.GameObjectId.Id,metadata with{DeadTargetBehaviour=0}),Is.Null);
        Assert.That(Select(target.GameObjectId.Id,metadata with{HasTargetPermissions=false}),Is.Null);
        Assert.That(Select(target.GameObjectId.Id,metadata with{CanTargetParty=false}),Is.Null);
        Assert.That(Select(target.GameObjectId.Id,key:"WAR"),Is.Null);
        fake.BattleCharas.Player.ClassJob=21;Assert.That(Select(target.GameObjectId.Id),Is.Null);
        fake.BattleCharas.Player.ClassJob=(byte)jobId;
        target.ClearRunState();Assert.That(Select(target.GameObjectId.Id),Is.Null);
        target.OnKilled(false);Assert.That(Select(target.GameObjectId.Id),Is.SameAs(target));
        player.OnKilled(false);Assert.That(Select(target.GameObjectId.Id),Is.Null);
        target.Despawn();Assert.That(Select(target.GameObjectId.Id),Is.Null);
    }
}
