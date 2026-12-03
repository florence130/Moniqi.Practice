using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class DsrHyperdimensionalTargetTests
{
    [Test]
    public void HyperdimensionalHelpersAnimateOnTheirOwnSourceAndRetainActualRecipients()
    {
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        void Frame() => fake.Frame(.025f, game.Tick);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); Frame();
        var scenario = new DsrScenario(DsrStart.P1Knights, () => true);
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 19)); Frame();
        while (scenario.Encounter.Time < 53f) Frame();
        var cones = scenario.Encounter.Cues.Where(c => c.ActionId is (25303 or 25582) && c.Kind == "Resolve").ToArray();
        var packets = fake.Timeline.Rows.Where(r => r["kind"] == "ability" && r["id"] is ("25303" or "25582")).ToArray();
        Assert.That(cones, Has.Length.EqualTo(10));
        Assert.That(packets, Has.Length.EqualTo(10));
        Assert.That(cones.Select(c => c.ActionId).Distinct(), Is.EquivalentTo(new[] { 25303, 25582 }));
        Assert.That(cones.Select(c => c.AssociatedHazard.Resolve), Is.EqualTo(Enumerable.Repeat(44f, 5).Concat(Enumerable.Repeat(51.1f, 5))).Within(.001f));
        for (var i = 0; i < packets.Length; ++i)
        {
            var packet = packets[i];
            Assert.That(packet["target"], Is.EqualTo(packet["actor"]));
            var source = game.World.Children.OfType<SimEnemy>().Single(a => a.EntityId.ToString("X8") == packet["actor"]);
            Assert.That(source.BNpcBaseId, Is.EqualTo(0x233C));
            Assert.That(packet["targets"].Split(' ', StringSplitOptions.RemoveEmptyEntries),
                Is.EquivalentTo(cones[i].ResolvedHitSlots.Select(slot => game.World.Party.Get(slot)!.EntityId.ToString("X8"))));
        }
    }
}
