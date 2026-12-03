using AnoMech.Core.Game;
using System.Text.Json;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrRescueSuccessPresentationTests
{
    [TestCase("complete", 1)] [TestCase("complete", 4)] [TestCase("unavailable", 1)] [TestCase("jump", 1)]
    [TestCase("retry", 1)] [TestCase("leave", 1)]
    public void SuccessfulRescuePresentsTheOwnedAllyOnceAcrossNaturalTransitionAndRetiresByNativePlayback(string operation, float timeScale)
    {
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 24;
        void Frame() => fake.Frame(.025f, game.Tick);
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); Frame();
        var scenario = new DsrScenario(DsrStart.P4Rescue, () => true);
        game.StartScenario(new(scenario, new LocalPartyProvider(), null, 0, 7)); Frame();
        AdvanceTo(27); scenario.Encounter.TankLimitBreak(0);
        scenario.Encounter.DamageBoss("SerCharibert", 80);
        AdvanceTo(58);
        var ally = game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == 0x333D);
        var spear = game.World.Children.OfType<SimEnemy>().Single(actor => actor.BNpcBaseId == 0x2E22);
        var proxy = (FakeBattleChara)ally.Proxy!;
        var health = ally.Health;
        spear.ApplyDamage(spear.Health, 3571, "rescue success native target readback"); Frame();
        Assert.That(scenario.Encounter.Phase, Is.EqualTo(Rules.Phase.P5Thordan));
        Assert.That(scenario.Encounter.Time, Is.LessThan(.05f), "Presentation must not postpone the natural phase transition.");
        Assert.That(scenario.FriendlyCombatActors, Is.Empty);
        Assert.That(scenario.Encounter.FindActor("Haurchefant"), Is.Null);
        Assert.That(ally.IsActive, Is.True); Assert.That(ally.Targetable, Is.False);
        var release = fake.Timeline.Rows.Single(row => row["kind"] == "ability" && row["id"] == "25367");
        Assert.That(release["actor"], Is.EqualTo(ally.EntityId.ToString("X8")));
        Assert.That(release["target"], Is.EqualTo(release["actor"]));
        Assert.That(release["targets"], Is.EqualTo(release["actor"]));
        Assert.That(ally.Health, Is.EqualTo(health));
        Assert.That(game.World.Party.AllMembers(), Does.Not.Contain(ally));
        game.EventTimeScale = timeScale;
        var initial = Capture().GetProperty("Actors").EnumerateArray().Single();
        Assert.That(initial.GetProperty("EntityId").GetUInt32(), Is.EqualTo(ally.EntityId));
        Assert.That(initial.GetProperty("Active").GetBoolean(), Is.True);
        foreach (var field in new[] { "Targetable", "ObservedStart", "Present", "InCombatActors", "InFriendlyCombatActors" })
            Assert.That(initial.GetProperty(field).GetBoolean(), Is.False, field);

        for (var frame = 0; frame < 120; frame++) Frame();
        Assert.That(ally.IsActive, Is.True, "An unobserved animation cannot be retired by a guessed timeout.");
        proxy.PlayingTimelines[DsrRescuePresentation.SuccessTimeline] = 0;
        proxy.TimelineReadbackAvailable = operation != "unavailable";
        var beforeTick = Capture().GetProperty("Actors").EnumerateArray().Single();
        Assert.That(beforeTick.GetProperty("ObservedStart").GetBoolean(), Is.False, "Reading telemetry must not advance presentation state.");
        Assert.That(beforeTick.GetProperty("Readable").GetBoolean(), Is.EqualTo(operation != "unavailable"));
        Assert.That(beforeTick.GetProperty("Present").ValueKind, Is.EqualTo(operation == "unavailable" ? JsonValueKind.Null : JsonValueKind.True));
        Frame();
        proxy.PlayingTimelines[DsrRescuePresentation.SuccessTimeline] = 5000;
        for (var frame = 0; frame < 120; frame++) Frame();
        Assert.That(ally.IsActive, Is.True, "An opaque playback timestamp must not be interpreted as invented seconds or frames.");
        var playing = Capture().GetProperty("Actors").EnumerateArray().Single();
        Assert.That(playing.GetProperty("ObservedStart").GetBoolean(), Is.EqualTo(operation != "unavailable"));
        Assert.That(playing.GetProperty("Timestamp").ValueKind, Is.EqualTo(operation == "unavailable" ? JsonValueKind.Null : JsonValueKind.Number));
        if (operation is "complete" or "unavailable")
        {
            proxy.PlayingTimelines.Clear(); Frame();
            Assert.That(ally.IsActive, Is.EqualTo(operation == "unavailable"));
            if (operation == "unavailable")
            {
                proxy.TimelineReadbackAvailable = true; Frame();
                Assert.That(ally.IsActive, Is.True, "Unknown history cannot imply that a clip has already completed.");
                proxy.PlayingTimelines[DsrRescuePresentation.SuccessTimeline] = 20; Frame();
                proxy.PlayingTimelines.Clear(); Frame();
                Assert.That(ally.IsActive, Is.False);
            }
        }
        else if (operation == "leave") { game.Leave(); Frame(); Assert.That(ally.IsActive, Is.False); }
        else
        {
            var next = operation == "retry" ? DsrStart.P4Rescue : DsrStart.P3Nidhogg;
            game.StartScenario(new(new DsrScenario(next, () => true), new LocalPartyProvider(), null, 0, 19)); Frame();
            Assert.That(ally.IsActive, Is.False);
        }
        Assert.That(fake.Timeline.Rows.Count(row => row["kind"] == "ability" && row["id"] == "25367"), Is.EqualTo(1));
        Assert.That(Capture().GetProperty("Actors").GetArrayLength(), Is.Zero);

        JsonElement Capture() => JsonSerializer.SerializeToElement(scenario.RescuePresentation);

        void AdvanceTo(float at)
        {
            for (var frame = 0; frame < 3000 && scenario.Encounter.Time < at; frame++) Frame();
            Assert.That(scenario.Encounter.Time, Is.GreaterThanOrEqualTo(at));
        }
    }
}
