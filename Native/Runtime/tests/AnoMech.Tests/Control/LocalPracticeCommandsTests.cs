using System.Text.Json;
using AnoMech.Cn;
using AnoMech.Control;
using AnoMech.Core.Game;
using AnoMech.Multiplayer;
using AnoMech.Scenarios.Ucob.P5Exaflares;

namespace AnoMech.Tests;

public sealed class LocalPracticeCommandsTests
{
    [Test]
    public void ObservationWritesAllTransitionsAndSurvivesRestartWithoutReplay()
    {
        using var client = new LocalClient();
        string report = new('界', 4096);
        client.OnObserve = () => report;
        var request = client.Send("observe");
        Assert.That(client.States(request), Is.EqualTo(new[] { "consumed", "queued", "executing", "executed" }));
        Assert.That(client.Receipt.Nonce, Is.EqualTo(request.Nonce));
        Assert.That(ExternalControl.ResolvePayload(client.Ledger, client.Receipt).Message, Is.EqualTo(report));

        client.RestartInbox();
        client.Publish(request);
        client.Poll();
        Assert.That(client.Receipt.Status, Is.EqualTo("error"));
        Assert.That(client.Observations, Is.EqualTo(1));
        Assert.That(client.States(request), Has.Length.EqualTo(4));
    }

    [Test]
    public void BusyConsumesOnceAndDoesNotRunTheCommandWhenTheMapBecomesReady()
    {
        using var client = new LocalClient();
        var busy = client.Send("observe", busy: true);
        Assert.That(client.States(busy), Is.EqualTo(new[] { "consumed" }));
        Assert.That(client.Receipt.Status, Is.EqualTo("error"));
        client.Poll();
        Assert.That(client.Observations, Is.Zero);
        client.Send("observe");
        Assert.That(client.Observations, Is.EqualTo(1));
    }

    [Test]
    public void ObservationFailureReleasesTheCommandSlot()
    {
        using var client = new LocalClient();
        client.OnObserve = () => throw new InvalidOperationException("snapshot failed");
        var failed = client.Send("observe");
        Assert.That(client.Receipt.Message, Is.EqualTo("snapshot failed"));
        Assert.That(client.States(failed).Last(), Is.EqualTo("error"));
        client.OnObserve = () => "ready";
        client.Send("observe");
        Assert.That(client.Receipt.Message, Is.EqualTo("ready"));
        Assert.That(client.Receipt.Status, Is.EqualTo("executed"));
    }

    [Test]
    public void EnterKeepsTheSlotUntilMapCompletionAndDoesNotStartTheEncounter()
    {
        using var client = new LocalClient();
        client.Native.Zone.DelayLoad = true;
        var entry = client.Send("enter");
        client.Frame();
        var pending = client.Send("observe");
        Assert.That(client.Receipt.Nonce, Is.EqualTo(entry.Nonce));
        Assert.That(client.Receipt.Status, Is.EqualTo("executing"));
        Assert.That(client.States(pending), Is.Empty);
        client.Native.Zone.DelayLoad = false;
        client.Frame();
        Assert.That(client.Receipt.Status, Is.EqualTo("executed"));
        Assert.That(client.Game.Zone, Is.EqualTo(client.Selection.Scenario.Phase.Zone));
        Assert.That(client.Game.Mode, Is.EqualTo(SessionMode.Local));
        Assert.That(client.Game.ActiveScenario, Is.Null);
        client.Poll();
        Assert.That(client.Receipt.Nonce, Is.EqualTo(pending.Nonce));
        Assert.That(client.Observations, Is.EqualTo(1));
    }

    [Test]
    public void RunOnlyStartsFromTheRequestedLocalZoneAndReportsTheZoneGate()
    {
        using var client = new LocalClient();
        client.Send("run");
        Assert.That(client.Receipt.Status, Is.EqualTo("error"));
        Assert.That(client.Native.Zone.IsActive, Is.False);
        client.Send("enter");
        client.Frame();
        client.Native.Zone.EntryBlock = "unavailable";
        client.Send("run");
        Assert.That(client.Receipt.Status, Is.EqualTo("error"));
        Assert.That(client.Receipt.Message, Does.Contain("unavailable"));
        Assert.That(client.Game.ActiveScenario, Is.Null);
        client.Native.Zone.EntryBlock = null;
        client.Send("run");
        Assert.That(client.Receipt.Status, Is.EqualTo("executed"));
        for (int i = 0; i < 100; i++) client.Frame();
        Assert.That(client.Game.ActiveScenario, Is.EqualTo(client.Selection.Scenario));
        client.Send("reset");
        client.Frame();
        Assert.That(client.Game.ActiveScenario, Is.Null);
        client.Send("leave");
        client.Frame();
        Assert.That(client.Game.Zone, Is.Null);
    }

    [Test]
    public void NewPermanentRefusalDuringBuffRemovalIsReportedBeforeStarting()
    {
        using var client = new LocalClient();
        client.Native.Zone.EndingSpeedBuffs = () => client.Native.Zone.EntryBlock = "zone changed";
        Assert.That(client.Runs.TryStart(client.Selection, false), Does.Contain("zone changed"));
        Assert.That(client.Runs.StartWaitingOn, Is.Null);
        client.Frame();
        Assert.That(client.Game.Zone, Is.Null);
    }

    [TestCase("reset")]
    [TestCase("leave")]
    public void PendingStartCannotSurviveCancellation(string command)
    {
        using var client = new LocalClient();
        client.Native.Zone.EntryBlock = "wait for movement";
        client.Native.Zone.Settling = "movement";
        Assert.That(client.Runs.TryStart(client.Selection, false), Is.Null);
        Assert.That(client.Runs.StartWaitingOn, Is.EqualTo("movement"));
        client.Send(command);
        client.Native.Zone.Settling = client.Native.Zone.EntryBlock = null;
        client.Runs.Tick();
        client.Frame();
        Assert.That(client.Runs.StartWaitingOn, Is.Null);
        Assert.That(client.Game.Zone, Is.Null);
    }

    private sealed class LocalClient : IDisposable
    {
        private readonly TestClient.RoomScope scope = new();
        private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory();
        private readonly MultiplayerManager room;
        private LocalPracticeCommands commands = null!;
        private DateTimeOffset now = DateTimeOffset.UtcNow;
        internal readonly FakeGame Native = FakeGame.Install();
        internal readonly Game Game;
        internal readonly RunController Runs;
        internal readonly ScenarioSelection Selection;
        internal int Observations { get; private set; }
        internal Func<string> OnObserve { get; set; } = () => "ok";
        internal string Ledger => Path.Combine(directory.FullName, ExternalControl.LedgerName);
        internal PracticeControlReceipt Receipt => JsonSerializer.Deserialize<PracticeControlReceipt>(
            File.ReadAllBytes(Path.Combine(directory.FullName, ExternalControl.ReceiptName)))!;

        internal LocalClient()
        {
            Native.BattleCharas.Player.ClassJob = 35;
            Game = new Game();
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration());
            DalamudServices.Install(nameof(Plugin.Game), Game);
            room = new MultiplayerManager();
            DalamudServices.Install(nameof(Plugin.Multiplayer), room);
            Runs = new RunController(Game, room);
            Selection = new(Game.Catalog.Scenarios.OfType<UcobP5ExaflaresScenario>().Single(), 0, 0, 1, null);
            RestartInbox();
        }

        internal void RestartInbox()
        {
            var inbox = new ExternalControl(directory.FullName, 42, 123, _ => { });
            commands = new(inbox, Game, room, Runs, () =>
            {
                Observations++;
                return OnObserve();
            });
        }

        internal void Frame() => Native.Frame(.04f, Game.Tick);
        internal void Poll(bool busy = false) => commands.Tick(now = now.AddMilliseconds(101), busy);
        internal void Publish(PracticeControlCommand request) => File.WriteAllBytes(
            Path.Combine(directory.FullName, ExternalControl.InboxName), JsonSerializer.SerializeToUtf8Bytes(request));
        internal string[] States(PracticeControlCommand request) => ExternalControl.ReadLedger(Ledger, false)
            .Where(entry => entry.Nonce == request.Nonce).Select(entry => entry.Status).ToArray();

        internal PracticeControlCommand Send(string action, bool busy = false)
        {
            var issued = DateTimeOffset.UtcNow.AddSeconds(-1);
            var request = new PracticeControlCommand(1, 42, 123, issued, issued.AddMinutes(1), Guid.NewGuid(), action);
            Publish(request);
            Poll(busy);
            return request;
        }

        public void Dispose()
        {
            using (scope)
            using (Game)
            using (room)
                directory.Delete(recursive: true);
        }
    }
}
