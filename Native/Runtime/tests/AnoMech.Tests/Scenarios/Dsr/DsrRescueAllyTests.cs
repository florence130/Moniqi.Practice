using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class DsrRescueAllyTests
{
    [Test]
    public void AppearanceOpensOnlyTheLivingRescueAllyAndPresentsItsOwnTimelineOnce()
    {
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        void Frame() => fake.Frame(.1f, game.Tick);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); Frame();
        var scenario = new DsrScenario(DsrStart.P4Rescue, () => true);
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 7)); Frame();
        while (scenario.Encounter.Time < 26.4f) Frame();
        var ally = game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == 0x333D);
        Assert.That(ally.Targetable, Is.False);
        Assert.That(scenario.FriendlyCombatActors, Is.Empty);
        while (scenario.Encounter.Time < 27) Frame();
        Assert.That(scenario.FriendlyCombatActors, Is.EquivalentTo(new[] { ally }));
        Assert.That(DsrNpcCombat.SelectTarget(scenario.Encounter, 0), Is.EqualTo("SerCharibert"));
        Assert.That(ally.SpawnConfig.IsHostile, Is.False);
        Assert.That(game.World.Party.AllMembers(), Does.Not.Contain(ally));
        Assert.That(scenario.Encounter.Cues.Count(cue => cue.Kind == "ActionTimeline" && cue.TimelineId == 0x11D3), Is.EqualTo(1));
        Assert.That(fake.Timeline.Rows.Count(row => row["kind"] == "ac" && row["id"] == "0x197" &&
            row["actor"] == ally.Proxy!.EntityId.ToString("X8") && row["p"] == "0x11D3"), Is.EqualTo(1));
        while (scenario.Encounter.Time < 58) Frame();
        Assert.That(DsrNpcCombat.SelectTarget(scenario.Encounter, 0), Is.EqualTo("Spear"));
        ally.ApplyDamage(ally.Health, 26971, "rescue ally lifecycle"); Frame();
        Assert.That(scenario.FriendlyCombatActors, Is.Empty);
        game.StartScenario(new(new DsrScenario(DsrStart.P7DragonKing), new LocalPartyProvider(), null, 0, 8)); Frame();
        Assert.That(ally.IsActive, Is.False);
        Assert.That(scenario.FriendlyCombatActors, Is.Empty);
    }

    [TestCase(DsrStart.P1PureHeart, 19.8f)]
    [TestCase(DsrStart.P4Rescue, 35.6f)]
    public void SkyblindRetainsItsOriginalHelperCastBeforeTheExistingPuddleResolution(DsrStart start, float at)
    {
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        void Frame() => fake.Frame(.05f, game.Tick);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); Frame();
        var scenario = new DsrScenario(start, () => true);
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 7)); Frame();
        for (var slot = 0; slot < 8; slot++)
            game.World.Party.Get(slot)!.SetPosition(slot < 2
                ? new System.Numerics.Vector3(-9, 0, slot == 0 ? 4 : -4)
                : new System.Numerics.Vector3(10, 0, 10));
        while (scenario.Encounter.Time < at) Frame();
        var puddles = scenario.Encounter.Hazards.Where(hazard => hazard.ActionId == 25370 && !hazard.Resolved).ToArray();
        var helpers = game.World.Children.OfType<SimEnemy>().Where(actor => actor.Proxy is { IsCasting: true, CastActionId: 25370 }).ToArray();
        Assert.That(puddles, Has.Length.EqualTo(2));
        Assert.That(puddles.All(hazard => hazard.NativeCastAlreadyPresented), Is.True);
        Assert.That(helpers, Has.Length.EqualTo(2));
        Assert.That(helpers.All(actor => actor.BNpcBaseId == 0x233C && actor.Proxy!.TotalCastTime > 2.1f), Is.True);
        Assert.That(fake.Timeline.Rows.Any(row => row["kind"] == "ability" && row["id"] == "25370"), Is.False);
        while (scenario.Encounter.Time < at + 3) Frame();
        Assert.That(fake.Timeline.Rows.Count(row => row["kind"] == "ability" && row["id"] == "25370"), Is.EqualTo(2));
    }
}
