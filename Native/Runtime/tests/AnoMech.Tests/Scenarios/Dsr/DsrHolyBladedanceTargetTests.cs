using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class DsrHolyBladedanceTargetTests
{
    [Test]
    public void SixHelperConesAnimateOnTheirOwnSourceAndRetainActualRecipients()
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
        while (scenario.Encounter.Time < 28.3f) Frame();
        var cones = scenario.Encounter.Cues.Where(c => c.ActionId == 25299 && c.Kind == "Resolve").ToArray();
        var packets = fake.Timeline.Rows.Where(r => r["kind"] == "ability" && r["id"] == "25299").ToArray();
        Assert.That(cones, Has.Length.EqualTo(6));
        Assert.That(packets, Has.Length.EqualTo(6));
        for (var i = 0; i < packets.Length; ++i)
        {
            var packet = packets[i];
            Assert.That(packet["target"], Is.EqualTo(packet["actor"]));
            var source = game.World.Children.OfType<SimEnemy>().Single(a => a.EntityId.ToString("X8") == packet["actor"]);
            Assert.That(source.BNpcBaseId, Is.EqualTo(0x233C));
            Assert.That(packet["targets"].Split(' ', StringSplitOptions.RemoveEmptyEntries),
                Is.EquivalentTo(cones[i].ResolvedHitSlots.Select(slot => game.World.Party.Get(slot)!.EntityId.ToString("X8"))));
        }
        Assert.That(cones.Select(c => c.AssociatedHazard.Resolve), Is.EqualTo(new[] { 23.2f, 24f, 24.8f, 25.6f, 26.4f, 27.2f }).Within(.001f));
    }
}
