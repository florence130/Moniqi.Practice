using AnoMech.Core.Combat;
using AnoMech.Core.Combat.Player;
using AnoMech.Core.Combat.Player.Kits;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;

namespace AnoMech.Tests;

public sealed class DragoonBattleLitanyTests
{
    private static readonly DragoonKit Kit = new();

    private static Game Start(int level, out FakeGame fake)
    {
        fake = FakeGame.Install();
        fake.BattleCharas.Player.ClassJob = 22;
        fake.BattleCharas.Player.Level = (byte)level;
        var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        return game;
    }

    [TestCase(70)]
    [TestCase(80)]
    [TestCase(90)]
    [TestCase(100)]
    public void ReceivedLitanyCountsOnceAcrossSourcesRefreshAndExpiry(int level)
    {
        using var game = Start(level, out _);
        var player = new SimPlayer(game.World.Coordinates, game.World.Obstacles);
        var state = new KitState(game.World, player) { Level = level };
        var other = new FakeCharacter(0x10000002, "DRG") { ClassJob = 22, Level = (byte)level };
        var grant = Kit.Find(3557, level)!.Grants.Single(g => g.Party);
        Assert.That(grant.StatusId, Is.EqualTo(786));
        Assert.That(player.GameObjectId.Id, Is.Not.Zero);
        Assert.That(other.GameObjectId.Id, Is.Not.EqualTo(player.GameObjectId.Id));
        SimStatus Apply(bool self) => player.GrantFrom(grant.StatusId, grant.Duration, grant.Param2,
            self ? player.GameObjectId : other.GameObjectId)!;

        player.GrantFrom(1864, 20, 0, player.GameObjectId);
        Assert.That(Kit.CritRateBonus(state), Is.Zero);
        var own = Apply(true);
        Assert.That(player.FindStatus(786, player.GameObjectId), Is.SameAs(own));
        Assert.That(Kit.CritRateBonus(state), Is.EqualTo(.1));
        own.Tick(5);
        Assert.That(Apply(true), Is.SameAs(own));
        Assert.That(own.RemainingTime, Is.EqualTo(grant.Duration));
        var peer = Apply(false);
        Assert.That(Kit.CritRateBonus(state), Is.EqualTo(.1));
        own.Tick(grant.Duration);
        Assert.That(Kit.CritRateBonus(state), Is.EqualTo(.1), "Only the other Dragoon remains.");
        peer.Despawn();
        Assert.That(Kit.CritRateBonus(state), Is.Zero);
        Apply(false).Tick(grant.Duration);
        Assert.That(Kit.CritRateBonus(state), Is.Zero);
        player.GrantFrom(grant.StatusId, 0, grant.Param2, player.GameObjectId);
        Assert.That(Kit.CritRateBonus(state), Is.Zero);
    }

    [Test]
    public void EdenCountsLitanyOnceForWeaponskillSpringSwingAndLifeSurge()
    {
        using var game = Start(100, out var fake);
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        var scenario = new FruEncounterScenario();
        game.StartScenario(scenario.CreateRun(1079));
        for (int i = 0; i < 700 && scenario.DamageTargets.Count == 0; ++i) fake.Frame(.04f, game.Tick);
        var boss = scenario.DamageTargets.Single();
        var party = FruPartyCombat.Of(game)!;
        var player = game.World.Party.Player!;
        Assert.That(PlayerTargeting.PartyAround(game.World, player, 30), Does.Contain(player));
        var state = new KitState(game.World, player) { Level = 100 };
        var grant = Kit.Find(3557, 100)!.Grants.Single(g => g.Party);
        CombatHitInput[] Snapshots()
        {
            var bonus = Kit.CritRateBonus(state);
            CombatHitInput Party(CombatHitInput hit) => party.SnapshotDragoonPartyEffects(hit, player, boss);
            return [Party(FruDragoonPlayer.AttackSnapshot(1, 460, 1, 1, bonus, false)),
                Party(FruDragoonPlayer.SpringSnapshot(1, 1, bonus)), Party(FruDragoonPlayer.SwingSnapshot(1, 1, bonus)),
                Party(FruDragoonPlayer.AttackSnapshot(1, 460, 1, 1, bonus, true))];
        }

        var before = Snapshots();
        var litany = player.GrantFrom(grant.StatusId, grant.Duration, grant.Param2, player.GameObjectId)!;
        var during = Snapshots();
        litany.Tick(grant.Duration);
        var after = Snapshots();
        for (int i = 0; i < before.Length; ++i)
        {
            Assert.That(during[i].CriticalRateBonus, Is.EqualTo(before[i].CriticalRateBonus + .1m));
            Assert.That(after[i].CriticalRateBonus, Is.EqualTo(before[i].CriticalRateBonus));
        }
        var rolls = new CombatHitRolls(.99m, .99m, 1m);
        Assert.That(FruDragoonPlayer.DirectDamage(during[3], rolls).Amount,
            Is.GreaterThan(FruDragoonPlayer.DirectDamage(before[3], rolls).Amount));
    }
}
