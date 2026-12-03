using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dsr;
using Rules = AnoMech.Scenarios.Dsr.Rules;

namespace AnoMech.Tests;

public sealed class DsrPhaseEnvironmentTests
{
    [TestCase(DsrStart.P1Knights, 2, 920)]
    [TestCase(DsrStart.P2Thordan, 45, 921)]
    [TestCase(DsrStart.P3Nidhogg, 3, 922)]
    [TestCase(DsrStart.P4Eyes, 3, 923)]
    [TestCase(DsrStart.P5Thordan, 46, 925)]
    [TestCase(DsrStart.P6Dragons, 3, 926)]
    public void InitialPhaseCarriesTheReferenceWeatherAndMusic(DsrStart start, int weather, int bgm)
    {
        var scenario = new DsrScenario(start);
        Assert.That(scenario.Phase.Weather, Is.EqualTo(weather));
        Assert.That(scenario.Phase.Bgm, Is.EqualTo(bgm));
    }

    [Test]
    public void ChangingPhaseCancelsOldScheduledAndAlreadyQueuedDirectorCalls()
    {
        var fake = FakeGame.Install();
        using var world = new SimWorld(new EventScheduler());
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => world.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { SuppressBgm = false });
        world.Map.Enter(968);
        var environment = new DsrPhaseEnvironment();
        environment.Begin(world, Rules.Phase.P2Thordan, false);
        world.Events.Tick(.1f);
        Assert.That(fake.Timeline.Rows.Any(row => row["kind"] == "director"), Is.False);
        environment.Begin(world, Rules.Phase.P3Nidhogg, true);
        fake.Zone.Enter(968, default);
        world.Events.Tick(.1f); world.Map.Tick();
        var calls = fake.Timeline.Rows.Where(row => row["kind"] == "director").ToArray();
        Assert.That(calls.Length, Is.EqualTo(1));
        Assert.That(calls[0]["p"], Is.EqualTo("0x80000016,0x0,0x48"));
        Assert.That(fake.Timeline.Rows.Last(row => row["kind"] == "weather")["id"], Is.EqualTo("3"));
        Assert.That(fake.Timeline.Rows.Last(row => row["kind"] == "bgm")["id"], Is.EqualTo("922"));
        environment.End(world);
        world.Events.Tick(200); world.Map.Tick();
        Assert.That(fake.Timeline.Rows.Count(row => row["kind"] == "director"), Is.EqualTo(1));
    }

    [Test]
    public void ReferenceMapTimingsAndUnknownStartsRemainExplicit()
    {
        var p3 = DsrPhaseEnvironment.Preset(Rules.Phase.P3Nidhogg);
        Assert.That(p3.Cues.Single(c => c.Category == DsrPhaseEnvironment.MapChange).At, Is.EqualTo(4.10f));
        Assert.That(DsrPhaseEnvironment.Preset(Rules.Phase.P4Eyes).Limitation, Does.Contain("unverified"));
        foreach (var phase in new[] { Rules.Phase.P4Rescue, Rules.Phase.P7DragonKing })
        {
            var preset = DsrPhaseEnvironment.Preset(phase);
            Assert.That(preset.Weather, Is.Null);
            Assert.That(preset.Bgm, Is.EqualTo(phase == Rules.Phase.P4Rescue ? 924 : 907));
            Assert.That(preset.Cues, Is.Empty);
        }
    }

    [TestCase(DsrStart.P4Rescue, 924)] [TestCase(DsrStart.P7DragonKing, 907)]
    public void RescueAndFinalBossPlayTheirIndependentlyMappedMusicOnJump(DsrStart start, int bgm)
    {
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { SuppressBgm = false });
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 28;
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); fake.Frame(.1f, game.Tick);
        game.StartScenario(new(new DsrScenario(start), new LocalPartyProvider(), null, 0, 7));
        fake.Frame(.1f, game.Tick);
        Assert.That(fake.Timeline.Rows.Last(row => row["kind"] == "bgm")["id"], Is.EqualTo(bgm.ToString()));
        Assert.That(fake.Timeline.Rows.Any(row => row["kind"] == "bgm" && row["id"] == "927"), Is.False);
    }

    [Test]
    public void NaturalP7TransitionChangesTheTrackAndMuteStillSuppressesPlayback()
    {
        var fake = FakeGame.Install(); using var world = new SimWorld(new EventScheduler());
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { SuppressBgm = false });
        var environment = new DsrPhaseEnvironment();
        environment.Begin(world, Rules.Phase.P6Dragons, false);
        environment.Begin(world, Rules.Phase.P7DragonKing, true);
        Assert.That(fake.Timeline.Rows.Last(row => row["kind"] == "bgm")["id"], Is.EqualTo("907"));
        Plugin.Config.SuppressBgm = true;
        environment.Begin(world, Rules.Phase.P4Rescue, true);
        Assert.That(fake.Timeline.Rows.Count(row => row["kind"] == "bgm"), Is.EqualTo(1));
    }

    [Test]
    public void NaturalPhaseKeepsGaugeAndClockWhileExplicitJumpStartsAZeroGauge()
    {
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 28;
        var duty = new DsrControlDuty(game, () => true, () => true);
        void Frame(float delta = 1f / 60f) => fake.Frame(delta, game.Tick);
        duty.Enter(_ => { }); Frame();
        duty.Start("P3Nidhogg", 7, _ => { }); Frame();
        Frame(6.1f);
        var gauge = game.World.Party.LimitBreak;
        Assert.That(gauge.CurrentUnits, Is.EqualTo(440));
        var epoch = gauge.ObservationEpoch;
        var scenario = (DsrScenario)game.ActiveScenario!;
        scenario.Encounter.FindActor("BossP3").Targetable = true;
        scenario.Encounter.DamageBoss("BossP3", 100);
        Frame();
        Assert.That(scenario.CurrentPhaseId, Is.EqualTo("P4Eyes"));
        Assert.That(gauge.CurrentUnits, Is.EqualTo(440));
        Assert.That(gauge.ObservationEpoch, Is.EqualTo(epoch));
        Frame(3);
        Assert.That(gauge.CurrentUnits, Is.EqualTo(660));
        duty.Jump("P5Thordan", 8, _ => { }); Frame();
        Assert.That(gauge.CurrentUnits, Is.Zero);
        Assert.That(gauge.ObservationEpoch, Is.Not.EqualTo(epoch));
        game.Leave(); Frame();
    }

    [Test]
    public void SuppressedMusicKeepsTheIndependentInstanceCountdown()
    {
        var fake = FakeGame.Install(); using var world = new SimWorld(new EventScheduler());
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => world.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { SuppressBgm = true });
        fake.Zone.Enter(968, default); world.Map.Enter(968);
        var environment = new DsrPhaseEnvironment();
        environment.Begin(world, Rules.Phase.P2Thordan, true);
        world.Events.Tick(.1f);
        Assert.That(fake.Timeline.Rows.Any(row => row["kind"] == "bgm"), Is.False);
        Assert.That(fake.Timeline.Rows.Any(row => row["kind"] == "director" && row["id"] == "0x80000004"), Is.True);
    }

    [Test]
    public void NaturalPureHeartTransitionDoesNotRestartTheSameMusicTrack()
    {
        var fake = FakeGame.Install(); using var world = new SimWorld(new EventScheduler());
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { SuppressBgm = false });
        var environment = new DsrPhaseEnvironment();
        environment.Begin(world, Rules.Phase.P1Knights, false);
        environment.Begin(world, Rules.Phase.P1PureHeart, true);
        Assert.That(fake.Timeline.Rows.Any(row => row["kind"] == "bgm"), Is.False);
        environment.Begin(world, Rules.Phase.P2Thordan, true);
        Assert.That(fake.Timeline.Rows.Count(row => row["kind"] == "bgm"), Is.EqualTo(1));
        Assert.That(fake.Timeline.Rows.Last(row => row["kind"] == "bgm")["id"], Is.EqualTo("921"));
    }

    [Test]
    public void DsrStartupUsesItsOwnLayoutAndDoesNotIssueTheSharedTopCommence()
    {
        var fake = FakeGame.Install(); using var game = new Game { GodMode = true };
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        fake.BattleCharas.Player.ClassJob = 28;
        game.ZoneIn(DsrZone.Instance, SessionMode.Local); fake.Frame(.1f, game.Tick);
        game.StartScenario(new(new DsrScenario(DsrStart.P1Knights), new LocalPartyProvider(), null, 0, 7));
        fake.Frame(.1f, game.Tick);
        Assert.That(fake.Timeline.Rows.Any(row => row["kind"] == "commence"), Is.False);
        Assert.That(fake.Timeline.Rows.Any(row => row["kind"] == "director" && row["p"] == "0x40000001,0x1C20"), Is.True);
        Assert.That(fake.Timeline.Rows.Any(row => row["kind"] == "director" && row["p"] == "0x80000016,0x0,0x1"), Is.True);
        Assert.That(fake.Timeline.Rows.Any(row => row["kind"] == "director" && row["p"] == "0x8000001F,0x2F6"), Is.True);
    }
}
