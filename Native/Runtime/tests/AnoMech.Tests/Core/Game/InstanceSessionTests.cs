using AnoMech.Control;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Scenarios.Fru;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Ucob.P5Exaflares;

namespace AnoMech.Tests;

public class InstanceSessionTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void EdenOpeningHoldsTheQueuedCountdownAndLeaveCancelsIt(bool leaveDuringScene)
    {
        using var game = InstallGame(out var native);
        var run = new AnoMech.Scenarios.Fru.Encounter.FruEncounterScenario().CreateRun(1079);
        bool playing = false;
        int entries = 0;
        game.InstanceEntered += (zone, mode) => { entries++; playing = zone == FruZone.Instance && mode == SessionMode.Local; };
        game.InstanceExited += () => playing = false;
        game.EncounterScenePlaying = () => playing;
        var results = new List<string?>();
        game.EnterAndStart(run, SessionMode.Local, results.Add);
        for (int i = 0; i < 80; i++) native.Frame(.04f, game.Tick);
        Assert.That(entries, Is.EqualTo(1));
        Assert.That(playing, Is.True);
        Assert.That(game.ActiveScenario, Is.Null);
        Assert.That(results, Is.Empty);
        if (leaveDuringScene) game.Leave();
        else playing = false;
        for (int i = 0; i < 80; i++) native.Frame(.04f, game.Tick);
        Assert.That(playing, Is.False);
        Assert.That(results, Has.Count.EqualTo(1));
        if (leaveDuringScene)
        {
            Assert.That(game.Zone, Is.Null);
            Assert.That(game.ActiveScenario, Is.Null);
            Assert.That(results[0], Is.Not.Null);
        }
        else
        {
            Assert.That(game.ActiveScenario, Is.SameAs(run.Scenario));
            Assert.That(results[0], Is.Null);
        }
    }

    [Test]
    public void EdenConsoleStartDuringMovieHoldsCombatClockUntilPlaybackEnds()
    {
        using var game = InstallGame(out var native);
        var run = new AnoMech.Scenarios.Fru.Encounter.FruEncounterScenario().CreateRun(1079);
        bool playing = false;
        game.InstanceEntered += (_, _) => playing = true;
        game.ResetRequested += () => playing = false;
        game.EncounterScenePlaying = () => playing;
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        native.Frame(.04f, game.Tick);
        var results = new List<string?>();
        game.StartScenario(run, results.Add);
        for (int i = 0; i < 80; i++) native.Frame(.04f, game.Tick);
        Assert.That(results, Is.EqualTo(new string?[] { null }));
        Assert.That(playing, Is.True);
        Assert.That(game.LastRun!.ElapsedSeconds, Is.Zero);
        playing = false;
        native.Frame(.04f, game.Tick);
        Assert.That(game.LastRun.ElapsedSeconds, Is.GreaterThan(0));
    }

    [Test]
    public void EdenCatalogAndEntryUseTheSelectedZoneService()
    {
        var native = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var registry = new DutyRegistry();
        registry.Register(new FruControlDuty(game, developmentEntry: true));
        var duty = registry.Find("fru")!;
        Assert.That(duty.Describe().phases.Any(p => p.available && p.id == "FruEncounterScenario"), Is.True);
        var origin = new Vector3(3, 0, -7);
        native.BattleCharas.Player.Position = origin;
        using var unavailable = new UnavailablePracticeZone("legacy adapter unavailable", () => true);
        Natives.Zone = unavailable;
        try
        {
            ControlOutcome? result = null;
            duty.Enter(outcome => result = outcome);
            native.Frame(1f / 60f, game.Tick);
            Assert.That(result, Is.EqualTo(new ControlOutcome(false, unavailable.Reason)));
            Assert.That(game.Zone, Is.Null);
            Assert.That(native.UserActions.SessionStarts, Is.Zero);
            Assert.That(native.BattleCharas.Player.Position, Is.EqualTo(origin));
        }
        finally { Natives.Zone = native.Zone; }

        duty.Enter(outcome => Assert.That(outcome.Succeeded, Is.True));
        native.Frame(1f / 60f, game.Tick);
        Assert.That(duty.OwnsCurrentSession, Is.True);
        Assert.That(native.Zone.IsReady(FruZone.Instance.TerritoryId), Is.True);
        Assert.That(native.Zone.IsReady(968), Is.False);
        game.Leave();
        native.Frame(1f / 60f, game.Tick);
        Assert.That(native.Zone.IsReady(FruZone.Instance.TerritoryId), Is.False);
        Assert.That(native.BattleCharas.Player.Position, Is.EqualTo(origin));
    }

    private static Game InstallGame(out FakeGame native)
    {
        native = FakeGame.Install();
        native.BattleCharas.Player.ClassJob = 35;
        var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        return game;
    }

    [TestCase(SessionMode.Local)]
    [TestCase(SessionMode.Host)]
    [TestCase(SessionMode.Peer)]
    public void LoadingWaitsForTheFieldBeforeReportingOrStaging(SessionMode mode)
    {
        using var game = InstallGame(out var native);
        native.Zone.DelayLoad = true;
        var scenario = game.Catalog.Scenarios.First(s => s.Phase.Zone == FruZone.Instance);
        var run = new RunScenarioParams(scenario, new LocalPartyProvider(), 0, 0, 33);
        var entry = new List<string?>();
        var refusals = new List<string?>();
        game.ZoneIn(FruZone.Instance, mode, entry.Add);
        native.Frame(.04f, game.Tick);
        game.PrepareRun(run, refusals.Add);
        game.StartScenario(run, refusals.Add);
        var duty = new FruControlDuty(game, developmentEntry: true);
        duty.Enter(outcome => refusals.Add(outcome.Succeeded ? null : outcome.Message));
        native.Frame(5f, game.Tick);
        Assert.That(entry, Is.Empty);
        Assert.That(refusals, Has.Count.EqualTo(3));
        Assert.That(refusals, Is.All.Contains("loading"));
        Assert.That(native.UserActions.SessionStarts, Is.Zero);
        Assert.That(native.EventObjects.Live, Is.Zero);
        Assert.That(game.World.Map.IsInInstance, Is.False);
        Assert.That(game.ActiveScenario, Is.Null);
        native.Zone.DelayLoad = false;
        native.Frame(.04f, game.Tick);
        native.Frame(.04f, game.Tick);
        Assert.That(entry, Is.EqualTo(new string?[] { null }));
        Assert.That(native.UserActions.SessionStarts, Is.EqualTo(1));
        Assert.That(native.EventObjects.Live, Is.EqualTo(1));
        Assert.That(game.World.Map.TerritoryId, Is.EqualTo(FruZone.Instance.TerritoryId));
    }

    [Test]
    public void EdenWaitsForItsDirectorAndArenaSlotsAfterTheTerritoryIdMatches()
    {
        using var game = InstallGame(out var native);
        native.Zone.DirectorReady = false;
        native.Zone.MapEffectsReady = false;
        var results = new List<string?>();
        game.ZoneIn(FruZone.Instance, SessionMode.Local, results.Add);
        native.Frame(.04f, game.Tick);
        Assert.That(native.Zone.IsReady(1238), Is.True);
        Assert.That(game.ZoneReady, Is.False);
        native.Zone.DirectorReady = true;
        native.Frame(1, game.Tick);
        Assert.That(results, Is.Empty);
        Assert.That(native.EventObjects.Live, Is.Zero);
        native.Zone.MapEffectsReady = true;
        native.Frame(.04f, game.Tick);
        Assert.That(results, Is.EqualTo(new string?[] { null }));
        Assert.That(game.ZoneReady, Is.True);
    }

    [Test]
    public void SlowEdenLoadTimesOutAndTheNextEntryCanStartSevenBots()
    {
        using var game = InstallGame(out var native);
        var origin = new Vector3(1, 4, 7);
        native.BattleCharas.Player.Position = origin;
        native.BattleCharas.Player.Rotation = .7f;
        var duty = new FruControlDuty(game, developmentEntry: true);
        var results = new List<ControlOutcome>();
        native.Zone.DelayLoad = true;
        duty.Enter(results.Add);
        native.Frame(14, game.Tick);
        Assert.That(results, Is.Empty);
        native.Frame(1, game.Tick);
        Assert.That(results.Single().Succeeded, Is.False);
        Assert.That(results[0].Message, Does.Contain("15 seconds"));
        Assert.That(native.BattleCharas.Player.Position, Is.EqualTo(origin));
        Assert.That(native.BattleCharas.Player.Rotation, Is.EqualTo(.7f));
        Assert.That(native.Zone.IsActive, Is.False);
        Assert.That(game.Zone, Is.Null);
        Assert.That(native.UserActions.SessionEnds, Is.Zero);
        native.Zone.DelayLoad = false;
        duty.Enter(results.Add);
        native.Frame(.04f, game.Tick);
        duty.Start("FruEncounterScenario", 1079, results.Add);
        native.Frame(.04f, game.Tick);
        Assert.That(results.Select(outcome => outcome.Succeeded), Is.EqualTo(new[] { false, true, true }));
        Assert.That(game.World.Party.AllMembers().OfType<SimPartyNpc>().Count(), Is.EqualTo(7));
        game.Leave();
        native.Frame(.04f, game.Tick);
        Assert.That(native.BattleCharas.Player.Position, Is.EqualTo(origin));
        Assert.That(native.UserActions.SessionEnds, Is.EqualTo(1));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void LeavingBeforeAutoStartCannotStartANewStayInTheSameZone(bool leaveWhileLoading)
    {
        using var game = InstallGame(out var native);
        var scenario = game.Catalog.Scenarios.First(s => s.Phase.Zone == FruZone.Instance);
        var run = new RunScenarioParams(scenario, new LocalPartyProvider(), 0, 0, 34);
        var old = new List<string?>();
        native.Zone.DelayLoad = leaveWhileLoading;
        game.EnterAndStart(run, SessionMode.Local, old.Add);
        native.Frame(.04f, game.Tick);
        Assert.That(old, Is.Empty);
        game.Leave();
        game.ZoneIn(FruZone.Instance, SessionMode.Local);
        native.Zone.DelayLoad = false;
        native.Frame(.04f, game.Tick);
        native.Frame(5, game.Tick);
        Assert.That(game.ZoneReady, Is.True);
        Assert.That(old, Has.Count.EqualTo(1));
        Assert.That(old[0], Is.Not.Null);
        Assert.That(native.UserActions.ScenarioStarts, Is.Zero);
        Assert.That(game.ActiveScenario, Is.Null);
    }

    [Test]
    public void DisposingLoadingStayResolvesOnceAndDropsQueuedStart()
    {
        using var game = InstallGame(out var native);
        native.Zone.DelayLoad = true;
        var entry = new List<string?>();
        game.ZoneIn(FruZone.Instance, SessionMode.Local, entry.Add);
        native.Frame(.04f, game.Tick);
        var scenario = game.Catalog.Scenarios.First(s => s.Phase.Zone == FruZone.Instance);
        var start = new List<string?>();
        game.StartScenario(new(scenario, new LocalPartyProvider(), 0, 0, 35), start.Add);
        game.Dispose();
        native.Zone.DelayLoad = false;
        native.Frame(1, game.Tick);
        Assert.That(entry.Single(), Does.Contain("unloaded"));
        Assert.That(start.Single(), Does.Contain("unloaded"));
        Assert.That(native.UserActions.SessionStarts, Is.Zero);
        Assert.That(native.EventObjects.Live, Is.Zero);
    }

    [Test]
    public void TwoRunsResetInsideOneStayAndLeaveRestoresTheOriginalPose()
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Game), game);
        var origin = new Vector3(12, 3, -8);
        fake.BattleCharas.Player.Position = origin;
        fake.BattleCharas.Player.Rotation = 1.2f;
        fake.BattleCharas.Player.ClassJob = PartyPresets.Standard[(int)PartyRole.RegenHealer].ClassJob;
        var scenario = game.Catalog.Scenarios.Single(s => s is UcobP5ExaflaresScenario);
        var exits = 0;
        game.InstanceExited += () => exits++;
        void Frame() => fake.Frame(1f / 60f, game.Tick);

        game.ZoneIn(scenario.Phase.Zone, SessionMode.Local);
        Frame();
        for (var iteration = 0; iteration < 2; iteration++)
        {
            game.StartScenario(new RunScenarioParams(scenario,
                new LocalPartyProvider { RoleOverride = PartyRole.RegenHealer }, 0, 0, iteration + 1));
            Frame();
            Assert.That(game.ActiveScenario, Is.SameAs(scenario));
            Assert.That(fake.UserActions.ScenarioStarts, Is.EqualTo(iteration + 1));
            game.Reset();
            Frame();
            Assert.Multiple(() =>
            {
                Assert.That(game.ActiveScenario, Is.Null);
                Assert.That(game.Status, Is.EqualTo(SessionStatus.InZone));
                Assert.That(fake.Zone.IsActive, Is.True);
                Assert.That(game.Events.IsEmpty, Is.True);
                Assert.That(fake.UserActions.SessionStarts, Is.EqualTo(1));
                Assert.That(fake.UserActions.SessionEnds, Is.Zero);
                Assert.That(exits, Is.Zero);
            });
        }
        game.Leave();
        Frame();
        Assert.Multiple(() =>
        {
            Assert.That(game.Status, Is.EqualTo(SessionStatus.Offline));
            Assert.That(fake.Zone.IsActive, Is.False);
            Assert.That(game.World.Map.IsInInstance, Is.False);
            Assert.That(fake.UserActions.SessionEnds, Is.EqualTo(1));
            Assert.That(exits, Is.EqualTo(1));
            Assert.That(fake.BattleCharas.Player.Position, Is.EqualTo(origin));
            Assert.That(fake.BattleCharas.Player.Rotation, Is.EqualTo(1.2f));
        });
        game.Leave();
        Frame();
        Assert.That(fake.UserActions.SessionEnds, Is.EqualTo(1));
    }
}
