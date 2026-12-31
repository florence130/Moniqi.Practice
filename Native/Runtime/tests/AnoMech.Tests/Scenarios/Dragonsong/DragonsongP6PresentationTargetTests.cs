using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Dragonsong.P6Dragons;
using AnoMech.Scenarios.Dragonsong.P7DragonKing;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Tests;

public sealed class DragonsongP6PresentationTargetTests
{
    [Test]
    public void EstiniensNativeBattalionDoesNotMakeHimAnAiTargetOrAnOriginalDragon()
    {
        var fake = FakeGame.Install();
        using var game = new Game { GodMode = true };
        var run = new DragonsongRun([new DragonsongP6TouchdownScenario(), new DragonsongP7Scenario()]);
        fake.BattleCharas.Player.Mana = fake.BattleCharas.Player.MaxMana = 10000;
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
        DalamudServices.Install(nameof(Plugin.Game), game);
        game.ZoneIn(run.Phase.Zone, SessionMode.Local);
        game.StartScenario(new(run, new LocalPartyProvider(), null, 0, 2026));
        void Until(float at)
        {
            for (var i = 0; i < 1000 && game.Events.Elapsed + .001f < at && !game.Paused; i++)
                fake.Frame(.05f, game.Tick);
            Assert.That(game.Events.Elapsed, Is.GreaterThanOrEqualTo(at - .001f));
        }
        Until(5f);
        SimEnemy Actor(uint id) => game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.BNpcBaseId == id);
        var nidhogg = Actor(BNpcBaseId.NidhoggP6);
        var hraesvelgr = Actor(BNpcBaseId.HraesvelgrP6);
        Assert.That(PartyEnmity.Seats(game.World, nidhogg).First(), Is.EqualTo(0));
        Assert.That(PartyEnmity.Seats(game.World, hraesvelgr).First(), Is.EqualTo(1));
        var progression = DragonsongFight.Of(game.World)!.Progression!;
        nidhogg.Cast(DragonsongActions.Shown(ActionId.RevengeOfTheHordeP6));
        Assert.That(nidhogg.HealthFloor, Is.Zero);
        nidhogg.ApplyDamage(uint.MaxValue, 7, source: game.Player);
        Until(5.1f);
        Assert.That(PartyEnmity.Seats(game.World, nidhogg), Is.Empty);
        Assert.That(PartyEnmity.Seats(game.World, hraesvelgr).First(), Is.EqualTo(1));

        // The real interlude now waits for both kills. Exercise the friendly battalion
        // alongside the surviving dragon before checking the actual interlude actors.
        var ally = game.World.SpawnEnemy(new(0x333F, IsHostile: false, BattalionOverride: 4))!;
        Until(5.2f);
        Assert.That(PartyEnmity.Seats(game.World, ally), Is.Empty);
        Assert.That(DragonsongPartyCombat.Target(game.World), Is.SameAs(hraesvelgr));
        Assert.That(game.Player, Is.Not.Null);
        Assert.That(DragonsongPartyCombat.Target(game.World, game.Player), Is.SameAs(hraesvelgr));
        foreach (var member in game.World.Party.AllMembers())
            Assert.That(DragonsongPartyCombat.Target(game.World, member), Is.SameAs(hraesvelgr));
        ally.HealthFloor = 0;
        ally.ApplyDamage(uint.MaxValue, 7, source: game.Player);
        Until(5.3f);
        Assert.That(progression.Defeated, Is.False);
        Assert.That(progression.TryDefeat(ally.BNpcBaseId, out _, out _), Is.False);
        Assert.That(hraesvelgr.IsAlive(), Is.True);
        ally.Despawn();
        var beforeInterlude = fake.BattleCharas.Timeline.Rows.Count();
        hraesvelgr.Cast(DragonsongActions.Shown(ActionId.RevengeOfTheHordeP6));
        hraesvelgr.ApplyDamage(uint.MaxValue, 7, source: game.Player);
        Until(9.5f);
        var estinien = Actor(0x333F);
        Assert.Multiple(() =>
        {
            Assert.That(progression.Defeated, Is.True);
            Assert.That(PartyEnmity.Seats(game.World, estinien), Is.Empty);
            Assert.That(PartyEnmity.Seats(game.World, hraesvelgr), Is.Empty);
            Assert.That(estinien.SpawnConfig.IsHostile, Is.False);
            Assert.That(estinien.SpawnConfig.BattalionOverride, Is.EqualTo(4));
            Assert.That(estinien.Targetable, Is.False);
            Assert.That(estinien.SpawnConfig.EnemyList, Is.EqualTo(EnemyListMode.Never));
            Assert.That(Actor(0x35C9).SpawnConfig.BattalionOverride, Is.Null);
            Assert.That(DragonsongNumbers.MaxHealth(estinien.BNpcBaseId), Is.Null);
            Assert.That(progression.PermitsDeath(estinien.BNpcBaseId), Is.False);
        });
        var spawn = fake.BattleCharas.Timeline.Rows.Skip(beforeInterlude).Single(r => r["kind"] == "spawn"
            && r["actor"] == estinien.EntityId.ToString("X8"));
        Assert.That(spawn["detail"], Does.Contain("battalion=4"));
        Assert.That(progression.TryDefeat(estinien.BNpcBaseId, out _, out _), Is.False);
    }
}
