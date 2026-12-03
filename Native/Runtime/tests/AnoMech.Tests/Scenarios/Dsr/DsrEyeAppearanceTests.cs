using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;

namespace AnoMech.Tests;

public sealed class DsrEyeAppearanceTests
{
    [TestCase("complete")] [TestCase("left-dead")] [TestCase("right-dead")] [TestCase("estinien-dead")]
    [TestCase("jump")] [TestCase("restart")] [TestCase("leave")]
    public void EyeAppearanceTimelineUsesOnlyEachOriginalLivingActorOnce(string operation)
    {
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        fake.Timeline.Clock = () => game.Events.Elapsed;
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        void Frame() => fake.Frame(.01f, game.Tick);
        void Frames(int count) { for (var index = 0; index < count; index++) Frame(); }
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); Frame();
        var scenario = new DsrScenario(DsrStart.P4Eyes, () => true);
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 7)); Frame();
        while (scenario.Encounter.Time < 5.05f) Frame();
        var original = game.World.Children.OfType<SimEnemy>().Where(actor => actor.BNpcBaseId is 0x3141 or 0x3142 or 0x333F).ToArray();
        Assert.That(original, Has.Length.EqualTo(3));
        var positions = original.Select(actor => actor.Position).ToArray();
        var health = original.Select(actor => actor.Health).ToArray();
        Assert.That(Appearances(), Is.Empty);
        var deadOid = operation == "left-dead" ? 0x3141u : operation == "right-dead" ? 0x3142u : operation == "estinien-dead" ? 0x333Fu : 0;
        if (deadOid != 0)
        {
            var victim = original.Single(actor => actor.BNpcBaseId == deadOid);
            victim.ApplyDamage(victim.Health, 7, "appearance source lifetime");
        }
        if (operation is "jump" or "restart")
            game.StartScenario(new(new DsrScenario(operation == "jump" ? DsrStart.P3Nidhogg : DsrStart.P4Eyes, () => true), new LocalPartyProvider(), null, 0, 19));
        else if (operation == "leave") game.Leave();
        Frames(75);
        if (operation is "jump" or "restart" or "leave")
        {
            Assert.That(Appearances(), Is.Empty);
            Assert.That(original.Any(actor => actor.IsActive), Is.False);
            return;
        }
        var expected = original.Where(actor => actor.BNpcBaseId != deadOid).ToArray();
        Assert.That(Appearances().Select(row => row["actor"]), Is.EquivalentTo(expected.Select(actor => actor.EntityId.ToString("X8"))));
        Assert.That(Appearances().All(row => float.Parse(row["t"], System.Globalization.CultureInfo.InvariantCulture) >= 5.17f), Is.True);
        var beforeSnapshot = fake.Timeline.Rows.Count;
        _ = scenario.EyeSceneSnapshot;
        Assert.That(fake.Timeline.Rows.Count, Is.EqualTo(beforeSnapshot));
        Frames(1400);
        Assert.That(Appearances(), Has.Length.EqualTo(expected.Length), "Later update/snapshot calls cannot replay the appearance.");
        Assert.That(scenario.Encounter.Actors.All(actor => actor.Targetable), Is.True);
        for (var index = 0; index < original.Length; index++)
            if (original[index].BNpcBaseId != deadOid)
            {
                Assert.That(original[index].Position, Is.EqualTo(positions[index]));
                Assert.That(original[index].Health, Is.EqualTo(health[index]));
            }
        Assert.That(fake.Timeline.Rows.Any(row => row["kind"] == "ability" && row["id"] == "7750"), Is.False,
            "The original ActionTimeline is not submitted as an invented combat action.");
        Dictionary<string, string>[] Appearances() => fake.Timeline.Rows.Where(row => row["kind"] == "ac" && row["id"] == "0x197" &&
            row["p"].Split(',')[0] == "0x1E46").ToArray();
    }
}
