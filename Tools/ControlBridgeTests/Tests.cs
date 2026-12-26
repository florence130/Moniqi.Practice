using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Pipes;
using System.Text.Json;
using AnoMech.Control;
using Moniqi.Control.Protocol;
using NUnit.Framework;

namespace AnoMech.Tests;

public class ControlBridgeTests
{
    [TestCase("createRoom", true)]
    [TestCase("joinRoom", true)]
    [TestCase("createRoom", false)]
    [TestCase("joinRoom", false)]
    public void LanRoomCommandAndPrivateInviteSurviveTheDesktopBridge(string action, bool manualIp)
    {
        var invite = manualIp
            ? RoomLanKey.Encode(RoomOptions.LanKeyPrefix, new(System.Net.IPAddress.Loopback, 53421), new byte[16], new byte[32])
            : RoomOptions.LanInvitePrefix + "1A070809-96F6-" + new string('A', 32) + "-" + new string('B', 64);
        Assert.That(invite.Length, Is.EqualTo(manualIp ? 84 : RoomOptions.LanInviteLength));
        adapter.Room = new RoomSnapshot { state = "idle", invite = invite };
        adapter.Capabilities = [manualIp ? ControlContract.RoomKeyFeature : ControlContract.RoomLanFeature, "command." + action];
        runtime.Tick();
        var ordinary = connection.Process(new() { requestId = Guid.NewGuid().ToString(), operation = "status", session = hello.session });
        Assert.That(ordinary.snapshot.room, Is.Null);
        Assert.That(JsonSerializer.Serialize(ordinary, ControlJson.Options), Does.Not.Contain(invite));
        var desktop = runtime.OpenConnection();
        var greeting = desktop.Process(new() { requestId = Guid.NewGuid().ToString(), operation = "hello",
            queryCommandId = ControlContract.DesktopRoomsFeature });
        Assert.That(greeting.snapshot.room.invite, Is.EqualTo(invite));
        var request = Command(action);
        request.session = greeting.session;
        request.command.roomOptions = action == "createRoom"
            ? new() { address = RoomOptions.LanPrefix + (manualIp ? "127.0.0.1" : "26.7.8.9"), port = manualIp ? 0 : 38646 }
            : new() { invite = invite };
        Assert.That(desktop.Process(request).ok, Is.True);
        request.command.roomOptions.invite = "mutated";
        request.command.roomOptions.address = "mutated";
        runtime.Tick();
        var options = adapter.LastCommand!.roomOptions;
        Assert.That(options.portMapping, Is.Null);
        if (action == "joinRoom")
        {
            Assert.That(options.invite, Is.EqualTo(invite));
            Assert.That(options.address, Is.Null);
            Assert.That(options.port, Is.Zero);
        }
        else
        {
            Assert.That(options.address, Is.EqualTo(manualIp ? "lan/127.0.0.1" : "lan/26.7.8.9"));
            Assert.That(options.port, Is.EqualTo(manualIp ? 0 : 38646));
            Assert.That(options.invite, Is.Null);
        }
    }

    [Test]
    public void RoomMappingIsOptInAndKeepsTheListenerAndAdvertisedPortSeparate()
    {
        var legacy = new RoomOptions { address = "192.168.5.70", port = 38646 };
        Assert.That(JsonSerializer.Serialize(legacy, ControlJson.Options), Does.Not.Contain("portMapping"));
        Assert.That(JsonSerializer.Serialize(new RoomSnapshot(), ControlJson.Options), Does.Not.Contain("mappingDetail"));
        var options = legacy.Copy();
        options.portMapping = new() { mode = RoomPortMapping.Manual, publicAddress = "8.8.4.4", publicPort = 41012 };
        var command = new ControlCommand { action = "createRoom", roomOptions = options.Copy() };
        options.portMapping.publicPort = 1234;
        var decoded = ControlJson.Copy(command).roomOptions;
        Assert.That(decoded.port, Is.EqualTo(38646));
        Assert.That(decoded.portMapping.mode, Is.EqualTo(RoomPortMapping.Manual));
        Assert.That(decoded.portMapping.publicAddress, Is.EqualTo("8.8.4.4"));
        Assert.That(decoded.portMapping.publicPort, Is.EqualTo(41012));
        Assert.That(legacy.portMapping, Is.Null);
    }

    [Test]
    public void OnlyDesktopRoomSnapshotsExposeMappingDetails()
    {
        adapter.Room = new RoomSnapshot { mappingDetail = "Mapped TCP port", state = "lobby" };
        adapter.Capabilities = [ControlContract.RoomPortMappingFeature, "command.createRoom"];
        runtime.Tick();
        var status = connection.Process(new() { requestId = Guid.NewGuid().ToString(), operation = "status", session = hello.session });
        Assert.That(status.snapshot.room, Is.Null);
        var desktop = runtime.OpenConnection();
        var greeting = desktop.Process(new() { requestId = Guid.NewGuid().ToString(), operation = "hello",
            queryCommandId = ControlContract.DesktopRoomsFeature });
        Assert.That(greeting.snapshot.room.Copy().mappingDetail, Is.EqualTo("Mapped TCP port"));
        var request = Command("createRoom");
        request.session = greeting.session;
        request.command.roomOptions = new() { address = "192.168.5.70", port = 38646,
            portMapping = new() { mode = RoomPortMapping.Upnp, publicPort = 41012 } };
        Assert.That(desktop.Process(request).ok, Is.True);
        request.command.roomOptions.portMapping.publicPort = 7000;
        runtime.Tick();
        Assert.That(adapter.LastCommand!.roomOptions.portMapping.publicPort, Is.EqualTo(41012));
        Assert.That(adapter.LastCommand.roomOptions.portMapping.mode, Is.EqualTo(RoomPortMapping.Upnp));
    }

    [Test]
    public void RoomSelectionAndPersonalAutomationRoundTrip()
    {
        var room = new RoomSnapshot { selectedScenario = "fru.p4", selectedDuty = "伊甸 P4", host = false };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(room.Copy(), ControlJson.Options);
        var guest = JsonSerializer.Deserialize<RoomSnapshot>(bytes, ControlJson.Options)!;
        Assert.That(guest.selectedScenario, Is.EqualTo("fru.p4"));
        Assert.That(guest.host, Is.False);
        foreach (var command in new[] { new ControlCommand { action = "roomSelect", roomOptions = new RoomOptions { scenario = guest.selectedScenario } },
            new ControlCommand { action = "setPlayerAi", enabled = true } })
        {
            var copy = ControlJson.Copy(command);
            Assert.That(copy.action, Is.EqualTo(command.action));
            Assert.That(copy.roomOptions?.scenario, Is.EqualTo(command.roomOptions?.scenario));
            Assert.That(copy.enabled, Is.EqualTo(command.enabled));
        }
    }

    [TestCase("start",null,true)] [TestCase("jump",null,true)] [TestCase("restart",null,true)]
    [TestCase("start","training",true)] [TestCase("jump","training",true)] [TestCase("restart","training",true)]
    [TestCase("start","training",false)] [TestCase("jump","training",false)] [TestCase("restart","training",false)]
    public void DutySelectionCliPreservesDefaultAndRequiresActionCapability(string action,string? duty,bool available)
    {
        adapter.CompleteImmediately=true;adapter.Capabilities=available?["command."+action]:[];runtime.Tick();
        var name="Moniqi.Tests.DutyCli."+Guid.NewGuid().ToString("N");
        using var server=new ControlPipeServer(runtime,name);Assert.That(server.Ready.Wait(TimeSpan.FromSeconds(2)),Is.True);
        var args=new List<string>{"--"+action};
        if(action!="restart")args.Add("dummies1");
        if(duty!=null){args.Add("--duty");args.Add(duty);}
        args.AddRange(["--pipe",name]);
        var code=Pump(Task.Run(()=>ControlCli.Run(args.ToArray())));
        Assert.That(code,Is.EqualTo(available?0:2));Assert.That(adapter.Begins,Is.EqualTo(available?1:0));
        if(!available)return;
        Assert.That(adapter.LastCommand!.action,Is.EqualTo(action));
        Assert.That(adapter.LastCommand.dutyId,Is.EqualTo(duty??"dsr"));
        Assert.That(adapter.LastCommand.phaseId,Is.EqualTo(action=="restart"?"":"dummies1"));
        Assert.That(adapter.LastCommand.seed,Is.EqualTo(2026));
    }
    [TestCase("status","training")] [TestCase("--restart","")] [TestCase("--restart"," ")]
    public void DutySelectionCliRejectsInvalidOrUnrelatedSelectorBeforeConnecting(string action,string duty)=>
        Assert.That(ControlCli.Run([action,"--duty",duty]).GetAwaiter().GetResult(),Is.EqualTo(1));

    [TestCase(true,true)] [TestCase(true,false)] [TestCase(false,true)] [TestCase(false,false)]
    public void ActualPartyCliRequiresItsOwnCapabilityWithoutChangingTheOriginalSelection(bool configured,bool available)
    {
        var action=configured?"setActualDsrPartyAttributes":"setActualDsrAttributes";
        adapter.CompleteImmediately=true;adapter.Capabilities=available?["command."+action]:[];runtime.Tick();
        var name="Moniqi.Tests.ActualParty."+Guid.NewGuid().ToString("N");
        using var server=new ControlPipeServer(runtime,name);Assert.That(server.Ready.Wait(TimeSpan.FromSeconds(2)),Is.True);
        var code=Pump(Task.Run(()=>ControlCli.Run([configured?"--actual-dsr-party-attributes":"--actual-dsr-attributes","--pipe",name])));
        Assert.That(code,Is.EqualTo(available?0:2));Assert.That(adapter.Begins,Is.EqualTo(available?1:0));
        if(available)Assert.That(adapter.LastCommand!.action,Is.EqualTo(action));
    }
    [TestCase("buff",true)] [TestCase("buff",false)] [TestCase("shot",true)] [TestCase("shot",false)]
    public void BarrageCliUsesOnlyItsExplicitStepCapability(string step,bool available)
    {
        var action=step=="buff"?"validatePracticeBarrageBuff":"validatePracticeBarrageShot";
        adapter.CompleteImmediately=true;adapter.Capabilities=available?["command."+action]:[];runtime.Tick();
        var name="Moniqi.Tests.Barrage."+Guid.NewGuid().ToString("N");
        using var server=new ControlPipeServer(runtime,name);Assert.That(server.Ready.Wait(TimeSpan.FromSeconds(2)),Is.True);
        var code=Pump(Task.Run(()=>ControlCli.Run(["--validate-practice-barrage-"+step,"--pipe",name])));
        Assert.That(code,Is.EqualTo(available?0:2));Assert.That(adapter.Begins,Is.EqualTo(available?1:0));
        if(available)
        {
            Assert.That(adapter.LastCommand!.action,Is.EqualTo(action));
            Assert.That(adapter.LastCommand.playerActionId,Is.Zero);
            Assert.That(adapter.LastCommand.npc,Is.Null);
        }
    }
    private sealed class FakeAdapter : IRuntimeControlAdapter
    {
        public PracticeActPage? ActPage;
        public readonly List<(string? Pull, int Next)> ActRequests = [];
        public PracticeActPage? ReadActHits(string? pull, int next)
        {
            ActRequests.Add((pull, next));
            return ActPage?.Copy();
        }
        public RoomSnapshot? Room;
        public bool FailRevision;
        public long Revision { get => FailRevision ? throw new IOException("lost revision") : field; set; }
        public PracticeJobSnapshot PracticeJob = new();
        public string State = "ready";
        public TeachingFrame? Lesson;
        public bool CasterMobileCast = true; public LimitBreakSnapshot LimitBreak = new() { currentUnits = 20000, barUnits = 10000, barCount = 3, filledBars = 2, locked = false, reserveForPlayer = false, canAdjust = true };
        public AiBonusSettings AiBonuses = new() { damagePercent = 2, healingPercent = 15 };
        public PracticeOptionsSnapshot PracticeOptions = new() { slidecastWindow = 0.5f, tankMitigation = true, safeMode = true, openOnInn = true, lastSeed = 2026 };
        public int Begins;
        public int Captures, Ticks;
        public bool CompleteImmediately;
        public bool FailCapture, FailAfterBegin;
        public string CompletionMessage = "observed";
        public ControlCommand? LastCommand;
        public string[] Capabilities = ["command.enter", "command.start", "command.leave", "command.setSpeed"];
        public readonly List<string> Actions = [];
        public Action<ControlOutcome>? Complete;
        public readonly int OwnerThread = Environment.CurrentManagedThreadId;
        private void RequireOwner() => Assert.That(Environment.CurrentManagedThreadId, Is.EqualTo(OwnerThread));
        public RuntimeSnapshot Capture()
        {
            RequireOwner();
            Captures++;
            if (FailCapture || FailAfterBegin && Begins != 0) throw new InvalidOperationException("lost observation");
            return new() { state = State, practiceJob=PracticeJob, loggedIn = true, capabilities = Capabilities, room = Room,
                briefingEnabled = true, lastRun = new LastRunSnapshot { rows = [new LastRunRow { damage = 5000000000L }] },
                casterMobileCast = CasterMobileCast, limitBreak = LimitBreak.Copy(),
                practiceOptions = PracticeOptions.Copy(), aiBonuses = AiBonuses.Copy(),
                teachingEnabled = Lesson != null, teaching = Lesson, duties = Lesson == null ? [] :
                    [new DutyInfo { phases = [new PhaseInfo { id = "opening", strategy = "test strategy" }] }] };
        }
        public void Tick() { RequireOwner(); Ticks++; }
        public void Begin(ControlCommand command, Action<ControlOutcome> completed)
        { RequireOwner(); Begins++; Actions.Add(command.action); LastCommand=command; Complete = completed; if (CompleteImmediately) completed(new(true, CompletionMessage)); }
    }

    private FakeAdapter adapter = null!;
    private ControlRuntime runtime = null!;
    private ControlConnection connection = null!;
    private ControlResponse hello = null!;

    [Test]
    public void OnlyAnExplicitValidStatusCursorReadsDetachedPracticeHits()
    {
        string id = Guid.NewGuid().ToString("N");
        adapter.ActPage = new() { pull = id, jobs = [21, 19, 24, 28, 34, 22, 23, 25], count = 1, healed = 123,
            hits = [new PracticeActHit { seat = 3, target = 0, action = 802, amount = 123, ms = 1320 }] };
        adapter.Capabilities = [PracticeActPage.Feature];
        runtime.Tick();
        RuntimeSnapshot Status(string feature) => connection.Process(new() { requestId = Guid.NewGuid().ToString(),
            operation = "status", session = hello.session, queryCommandId = feature }).snapshot;
        Assert.That(JsonSerializer.Serialize(hello.snapshot, ControlJson.Options), Does.Not.Contain("\"actHits\""));
        Assert.That(Status(PracticeActPage.Feature + ".bad.-2").actHits, Is.Null);
        Assert.That(Status(ControlContract.CueFeature).actHits, Is.Null);
        Assert.That(adapter.ActRequests, Is.Empty);
        var view = Status(ControlContract.LastRunFeature + "+" + PracticeActPage.Feature);
        Assert.That(view.actHits.hits.Single().amount, Is.EqualTo(123));
        Assert.That(view.lastRun.rows.Single().damage, Is.EqualTo(5000000000L));
        view.actHits.hits[0].amount = 1;
        view.actHits.jobs[3] = 0;
        var replay = Status(PracticeActPage.Request(id, 1) + "+" + PracticeActPage.Feature);
        Assert.That(replay.actHits.hits[0].amount, Is.EqualTo(123));
        Assert.That(replay.actHits.jobs[3], Is.EqualTo(28));
        Assert.That(adapter.ActRequests, Is.EqualTo(new (string?, int)[] { (null, 0), (id, 1) }));
        Assert.That(Status(ControlContract.CueFeature).actHits, Is.Null, "Subscription is scoped to one status request.");
    }

    [SetUp]
    public void Setup()
    {
        adapter = new();
        runtime = new(adapter, () => Environment.CurrentManagedThreadId == adapter.OwnerThread);
        runtime.Tick();
        connection = runtime.OpenConnection();
        hello = connection.Process(new() { requestId = Guid.NewGuid().ToString(), operation = "hello" });
    }
    [TearDown] public void Close() => runtime.Dispose();
    private ControlRequest Command(string action = "setSpeed", string? id = null) => new()
    { requestId = id ?? Guid.NewGuid().ToString(), session = hello.session, operation = "command",
        command = new() { action = action, runtimeId = hello.snapshot.runtimeId, expectedGeneration = hello.snapshot.generation, speed = 2 } };
    private CommandReceipt Query(string id, ControlConnection? selected = null, string? session = null)
        => (selected ?? connection).Process(new() { requestId = Guid.NewGuid().ToString(), session = session ?? hello.session, operation = "receipt", queryCommandId = id }).receipt;

    [Test]
    public void BriefingAndLastRunNegotiateIndependently()
    {
        adapter.State = "running";
        adapter.CompleteImmediately = true;
        adapter.Capabilities = ["command.setBriefing"];
        runtime.Tick();
        RuntimeSnapshot Status(string feature) => connection.Process(new() { requestId = Guid.NewGuid().ToString(),
            operation = "status", session = hello.session, queryCommandId = feature }).snapshot;
        var legacy = JsonSerializer.Serialize(hello.snapshot, ControlJson.Options);
        Assert.That(legacy, Does.Not.Contain("briefingEnabled").And.Not.Contain("lastRun"));
        var brief = Status(ControlContract.BriefingFeature);
        Assert.That(brief.briefingEnabled, Is.True);
        Assert.That(brief.lastRun, Is.Null);
        var run = Status(ControlContract.LastRunFeature).lastRun;
        run.Copy().rows[0].damage = 0;
        Assert.That(run.rows.Single().damage, Is.EqualTo(5000000000L));
        var command = Command("setBriefing");
        command.command.enabled = true;
        Assert.That(connection.Process(command).ok, Is.True);
        runtime.Tick();
        Assert.That(adapter.LastCommand!.enabled, Is.True);
        runtime.Tick();
        Assert.That(Status("").busy, Is.False);
        Assert.That(Query(command.requestId).status, Is.EqualTo("completed"));
    }

    [Test]
    public void TeachingNegotiationPreservesOlderStrictClientsAndIsScopedToOneConnection()
    {
        adapter.Lesson = new TeachingFrame { title = "分摊", hasPoint = true, x = 6, z = -3 };
        runtime.Tick();
        var observer = runtime.OpenConnection();
        var guest = observer.Process(new() { requestId = Guid.NewGuid().ToString(), operation = "hello" });
        ControlResponse Status(ControlConnection link, string session, string feature = "") => link.Process(new()
            { requestId = Guid.NewGuid().ToString(), operation = "status", session = session, queryCommandId = feature });
        var teaching = Status(connection, hello.session, ControlContract.TeachingFeature).snapshot;
        Assert.That(teaching.teachingEnabled, Is.True);
        Assert.That(teaching.teaching.title, Is.EqualTo("分摊"));
        Assert.That(teaching.duties.Single().phases.Single().strategy, Is.EqualTo("test strategy"));
        var legacyJson = JsonSerializer.Serialize(Status(observer, guest.session).snapshot, ControlJson.Options);
        foreach (var field in new[] { "teaching", "teachingEnabled", "strategy", "casterMobileCast", "practiceOptions", "aiBonuses" })
            Assert.That(legacyJson, Does.Not.Contain("\"" + field + "\""));
        Assert.That(Status(connection, hello.session).snapshot.teaching.z, Is.EqualTo(-3));
    }

    [Test]
    public void AiBonusesAreNegotiatedSeparatelyFromFormationAndSupportExplicitZero()
    {
        adapter.Capabilities = [ControlContract.AiBonusesFeature, "command.setAiBonuses"];
        adapter.CompleteImmediately = true;
        runtime.Tick();
        var legacy = runtime.OpenConnection();
        var old = legacy.Process(new() { requestId = Guid.NewGuid().ToString(), operation = "hello" });
        Assert.That(old.snapshot.aiBonuses, Is.Null);
        var snapshot = connection.Process(new()
        {
            requestId = Guid.NewGuid().ToString(), session = hello.session, operation = "status",
            queryCommandId = ControlContract.FormationFeature + "+" + ControlContract.AiBonusesFeature
        }).snapshot;
        Assert.That(snapshot.aiBonuses.damagePercent, Is.EqualTo(2));
        Assert.That(snapshot.aiBonuses.healingPercent, Is.EqualTo(15));
        var request = Command("setAiBonuses");
        request.command.expectedGeneration = snapshot.generation;
        request.command.aiBonuses = new() { damagePercent = 0, healingPercent = 37 };
        Assert.That(connection.Process(request).receipt.status, Is.EqualTo("queued"));
        request.command.aiBonuses.damagePercent = 100;
        adapter.AiBonuses = new() { damagePercent = 0, healingPercent = 37 };
        runtime.Tick();
        Assert.That(adapter.LastCommand!.aiBonuses.damagePercent, Is.Zero);
        Assert.That(adapter.LastCommand.aiBonuses.healingPercent, Is.EqualTo(37));
        Assert.That(adapter.LastCommand.partyJobs, Is.Null);
        var saved = connection.Process(new() { requestId = Guid.NewGuid().ToString(), session = hello.session, operation = "status" });
        Assert.That(saved.snapshot.aiBonuses.damagePercent, Is.Zero);
        Assert.That(saved.snapshot.aiBonuses.healingPercent, Is.EqualTo(37));
        var previous = legacy.Process(new() { requestId = Guid.NewGuid().ToString(), session = old.session, operation = "status",
            queryCommandId = ControlContract.FormationFeature });
        Assert.That(previous.snapshot.aiBonuses, Is.Null);
    }

    [Test]
    public void OldSlidersPreserveLocalOptionsAndNewClientsCanSaveExplicitDefaults()
    {
        adapter.Capabilities = [ControlContract.AiBonusesFeature, ControlContract.AiSettingsFeature,
            "command.setAiBonuses", "command.setAiPresentation"];
        adapter.AiBonuses = new() { damagePercent = 4, healingPercent = 38, healingPriority = 4,
            muteVoices = true, autoStop = true, model = 2 };
        adapter.CompleteImmediately = true;
        runtime.Tick();
        ControlRequest Status(string feature) => new() { requestId = Guid.NewGuid().ToString(),
            session = hello.session, operation = "status", queryCommandId = feature };
        var legacy = connection.Process(Status(ControlContract.AiBonusesFeature)).snapshot;
        var request = Command("setAiBonuses");
        request.command.expectedGeneration = legacy.generation;
        request.command.aiBonuses = new() { damagePercent = 0, healingPercent = 20 };
        Assert.That(connection.Process(request).receipt.status, Is.EqualTo("queued"));
        runtime.Tick();
        Assert.That(adapter.LastCommand!.aiBonuses is { damagePercent: 0, healingPercent: 20,
            healingPriority: 4, muteVoices: true, autoStop: true, model: 2 }, Is.True);
        runtime.Tick();
        var modern = connection.Process(Status(ControlContract.AiSettingsFeature)).snapshot;
        Assert.That(modern.aiBonuses.healingPriority, Is.EqualTo(4));
        var reset = Command("setAiBonuses");
        reset.command.expectedGeneration = modern.generation;
        reset.command.aiBonuses = new() { damagePercent = 0, healingPercent = 1 };
        Assert.That(connection.Process(reset).receipt.status, Is.EqualTo("queued"));
        runtime.Tick();
        Assert.That(adapter.LastCommand!.aiBonuses is { healingPriority: 0, autoStop: false, model: 0, muteVoices: false }, Is.True);
    }

    [TestCase(-1, 0)]
    [TestCase(5, 0)]
    [TestCase(3, 3)]
    public void RejectMalformedAiSettingsBeforeDispatch(int priority, int model)
    {
        adapter.Capabilities = [ControlContract.AiSettingsFeature, "command.setAiBonuses"];
        runtime.Tick();
        var snapshot = connection.Process(new() { requestId = Guid.NewGuid().ToString(), operation = "status",
            session = hello.session, queryCommandId = ControlContract.AiSettingsFeature }).snapshot;
        var request = Command("setAiBonuses");
        request.command.expectedGeneration = snapshot.generation;
        request.command.aiBonuses = new() { damagePercent = 10, healingPercent = 30, healingPriority = priority, model = model };
        Assert.That(connection.Process(request).receipt.status, Is.EqualTo("rejected"));
        runtime.Tick();
        Assert.That(adapter.LastCommand, Is.Null);
    }

    [TestCase("setAiPresentation")]
    [TestCase("setAiBonuses")]
    public void ASharedPipeCanSendAdvancedSettingsImmediatelyAfterANewHello(string action)
    {
        adapter.Capabilities = [ControlContract.AiSettingsFeature, "command." + action];
        runtime.Tick();
        var fresh = runtime.OpenConnection();
        var greeting = fresh.Process(new() { requestId = Guid.NewGuid().ToString(), operation = "hello" });
        var request = Command(action);
        request.session = greeting.session;
        request.queryCommandId = ControlContract.AiSettingsFeature;
        request.command.expectedGeneration = greeting.snapshot.generation;
        request.command.aiBonuses = new() { damagePercent = 1, healingPercent = 20, healingPriority = 4,
            model = 2, muteVoices = true, autoStop = true };
        Assert.That(fresh.Process(request).receipt.status, Is.EqualTo("queued"));
        runtime.Tick();
        Assert.That(adapter.LastCommand!.aiBonuses is { healingPriority: 4, model: 2, muteVoices: true, autoStop: true }, Is.True);
    }

    [Test]
    public void AiBonusGuestCanReadRoomValuesWithoutWriteAccess()
    {
        adapter.Capabilities = [ControlContract.AiBonusesFeature];
        adapter.AiBonuses = new() { damagePercent = 0, healingPercent = 23 };
        runtime.Tick();
        var view = connection.Process(new()
        {
            requestId = Guid.NewGuid().ToString(), session = hello.session, operation = "status",
            queryCommandId = ControlContract.AiBonusesFeature
        }).snapshot;
        Assert.That(view.aiBonuses is { damagePercent: 0, healingPercent: 23 }, Is.True);
        Assert.That(view.capabilities, Does.Not.Contain("command.setAiBonuses"));
        var request = Command("setAiBonuses");
        request.command.expectedGeneration = view.generation;
        request.command.aiBonuses = new() { damagePercent = 40, healingPercent = 0 };
        Assert.That(connection.Process(request).receipt.status, Is.EqualTo("rejected"));
        runtime.Tick();
        Assert.That(adapter.LastCommand, Is.Null);
    }

    [Test]
    public void CasterMobileCastNegotiationAndCommandRoundTripOnlyOnNegotiatedConnection()
    {
        adapter.Capabilities = ["command.setCasterMobileCast"];
        adapter.CompleteImmediately = true;
        runtime.Tick();
        var legacy = runtime.OpenConnection();
        var legacyHello = legacy.Process(new() { requestId = Guid.NewGuid().ToString(), operation = "hello" });
        Assert.That(legacyHello.snapshot.casterMobileCast, Is.Null);
        var negotiated = connection.Process(new()
        {
            requestId = Guid.NewGuid().ToString(),
            operation = "status",
            session = hello.session,
            queryCommandId = ControlContract.TeachingFeature + "+" + ControlContract.CasterMobileCastFeature
        });
        Assert.That(negotiated.snapshot.casterMobileCast, Is.True);
        var toggleId = Guid.NewGuid().ToString();
        var queued = connection.Process(new()
        {
            requestId = toggleId,
            session = hello.session,
            operation = "command",
            command = new()
            {
                action = "setCasterMobileCast",
                enabled = false,
                runtimeId = negotiated.snapshot.runtimeId,
                expectedGeneration = negotiated.snapshot.generation
            }
        });
        Assert.That(queued.receipt.status, Is.EqualTo("queued"));
        adapter.CasterMobileCast = false;
        runtime.Tick();
        Assert.That(adapter.LastCommand!.action, Is.EqualTo("setCasterMobileCast"));
        Assert.That(adapter.LastCommand.enabled, Is.False);
        var updated = connection.Process(new() { requestId = Guid.NewGuid().ToString(), operation = "status", session = hello.session });
        Assert.That(updated.snapshot.casterMobileCast, Is.False);
        var legacyStatus = legacy.Process(new() { requestId = Guid.NewGuid().ToString(), operation = "status", session = legacyHello.session });
        Assert.That(legacyStatus.snapshot.casterMobileCast, Is.Null);
    }

    [TestCase("dragonsong", 987654)]
    [TestCase("fru", 0)]
    public void RetrySeedCommandPreservesTheRequestedDutyAndValue(string duty, int seed)
    {
        adapter.Capabilities = ["command.setRetrySeed"];
        adapter.CompleteImmediately = true;
        runtime.Tick();
        var snapshot = connection.Process(new() { requestId = Guid.NewGuid().ToString(),
            operation = "status", session = hello.session }).snapshot;
        var request = Command("setRetrySeed");
        request.command.expectedGeneration = snapshot.generation;
        request.command.dutyId = duty;
        request.command.seed = seed;
        Assert.That(connection.Process(request).receipt.status, Is.EqualTo("queued"));
        request.command.seed = 123;
        runtime.Tick();
        Assert.That(adapter.LastCommand!.action, Is.EqualTo("setRetrySeed"));
        Assert.That((adapter.LastCommand.dutyId, adapter.LastCommand.seed), Is.EqualTo((duty, seed)));
        runtime.Tick();
        Assert.That(Query(request.requestId).status, Is.EqualTo("completed"));
    }

    [Test]
    public void PracticeOptionsNegotiationAndCommandRoundTripOnlyOnNegotiatedConnection()
    {
        adapter.Capabilities = ["command.setPracticeOptions"];
        adapter.CompleteImmediately = true;
        runtime.Tick();
        var legacy = runtime.OpenConnection();
        var legacyHello = legacy.Process(new() { requestId = Guid.NewGuid().ToString(), operation = "hello" });
        Assert.That(legacyHello.snapshot.practiceOptions, Is.Null);
        var negotiated = connection.Process(new()
        {
            requestId = Guid.NewGuid().ToString(),
            operation = "status",
            session = hello.session,
            queryCommandId = ControlContract.TeachingFeature + "+" + ControlContract.CasterMobileCastFeature + "+" + ControlContract.PracticeOptionsFeature
        });
        Assert.That(negotiated.snapshot.practiceOptions, Is.Not.Null);
        Assert.That(negotiated.snapshot.practiceOptions.lastSeed, Is.EqualTo(2026));
        Assert.That(negotiated.snapshot.practiceOptions.slidecastWindow, Is.EqualTo(0.5f));
        var updateId = Guid.NewGuid().ToString();
        var queued = connection.Process(new()
        {
            requestId = updateId,
            session = hello.session,
            operation = "command",
            command = new()
            {
                action = "setPracticeOptions",
                practiceOptions = new() { suppressBgm = true, mechanicMarks = true, slidecastWindow = 0.25f, spectatorCamera = true, spectatorDistance = 40f, spectatorPitch = -0.8f },
                runtimeId = negotiated.snapshot.runtimeId,
                expectedGeneration = negotiated.snapshot.generation
            }
        });
        Assert.That(queued.receipt.status, Is.EqualTo("queued"));
        adapter.PracticeOptions = new() { suppressBgm = true, mechanicMarks = true, slidecastWindow = 0.25f, spectatorCamera = true, spectatorDistance = 40f, spectatorPitch = -0.8f, lastSeed = 2026 };
        runtime.Tick();
        Assert.That(adapter.LastCommand!.action, Is.EqualTo("setPracticeOptions"));
        Assert.That(adapter.LastCommand.practiceOptions.suppressBgm, Is.True);
        Assert.That(adapter.LastCommand.practiceOptions.slidecastWindow, Is.EqualTo(0.25f));
        Assert.That(adapter.LastCommand.practiceOptions.spectatorDistance, Is.EqualTo(40f));
        var updated = connection.Process(new() { requestId = Guid.NewGuid().ToString(), operation = "status", session = hello.session });
        Assert.That(updated.snapshot.practiceOptions.suppressBgm, Is.True);
        Assert.That(updated.snapshot.practiceOptions.spectatorCamera, Is.True);
        var legacyStatus = legacy.Process(new() { requestId = Guid.NewGuid().ToString(), operation = "status", session = legacyHello.session });
        Assert.That(legacyStatus.snapshot.practiceOptions, Is.Null);
    }

    [Test]
    public void BoundedSnapshotsKeepEveryFrameworkTickAndDoNotSerializeEveryDisplayFrame()
    {
        var fake = new FakeAdapter(); var now = TimeSpan.Zero;
        using var bounded = new ControlRuntime(fake, () => true, TimeSpan.FromMilliseconds(100), () => now);
        for (var frame = 0; frame <= 100; frame++)
        { now = TimeSpan.FromMilliseconds(frame); bounded.Tick(); }
        Assert.That(fake.Ticks, Is.EqualTo(101));
        Assert.That(fake.Captures, Is.EqualTo(2));
        Assert.That(bounded.SnapshotsCaptured, Is.EqualTo(2));
    }

    [Test]
    public void QueuedCommandRechecksActualCapabilitiesBeforeThePublicationDeadline()
    {
        var fake = new FakeAdapter();
        using var bounded = new ControlRuntime(fake, () => true, TimeSpan.FromSeconds(1), () => TimeSpan.Zero);
        bounded.Tick(); var link = bounded.OpenConnection();
        var greeting = link.Process(new() { requestId = Guid.NewGuid().ToString(), operation = "hello" });
        var id = Guid.NewGuid().ToString();
        Assert.That(link.Process(new() { requestId = id, session = greeting.session, operation = "command",
            command = new() { action = "setSpeed", speed = 2, runtimeId = greeting.snapshot.runtimeId,
                expectedGeneration = greeting.snapshot.generation } }).receipt.status, Is.EqualTo("queued"));
        fake.Capabilities = [];
        bounded.Tick();
        Assert.That(link.Process(new() { requestId = Guid.NewGuid().ToString(), session = greeting.session,
            operation = "receipt", queryCommandId = id }).receipt.status, Is.EqualTo("rejected"));
        Assert.That(fake.Begins, Is.Zero);
    }

    [Test]
    public void RevisionAndCompletionPublishImmediatelyWithoutReplayingTheCommand()
    {
        var fake = new FakeAdapter { CompleteImmediately = true };
        using var bounded = new ControlRuntime(fake, () => true, TimeSpan.FromSeconds(1), () => TimeSpan.Zero);
        bounded.Tick(); var link = bounded.OpenConnection();
        var greeting = link.Process(new() { requestId = Guid.NewGuid().ToString(), operation = "hello" });
        var id = Guid.NewGuid().ToString();
        link.Process(new() { requestId = id, session = greeting.session, operation = "command",
            command = new() { action = "enter", runtimeId = greeting.snapshot.runtimeId, expectedGeneration = greeting.snapshot.generation } });
        bounded.Tick(); bounded.Tick();
        Assert.That(link.Process(new() { requestId = Guid.NewGuid().ToString(), session = greeting.session,
            operation = "receipt", queryCommandId = id }).receipt.status, Is.EqualTo("completed"));
        Assert.That(fake.Begins, Is.EqualTo(1));
        fake.State = "paused"; fake.Revision++;
        bounded.Tick();
        Assert.That(link.Process(new() { requestId = Guid.NewGuid().ToString(), session = greeting.session,
            operation = "status" }).snapshot.state, Is.EqualTo("paused"));
    }

    [Test]
    public void ReceiptOnlyCompletesAfterFrameworkObservesCompletion()
    {
        var request = Command();
        Assert.That(connection.Process(request).receipt.status, Is.EqualTo("queued"));
        Assert.That(adapter.Begins, Is.Zero);
        runtime.Tick();
        Assert.That(Query(request.requestId).status, Is.EqualTo("executing"));
        adapter.Complete!(new(true, "actual completion"));
        Assert.That(Query(request.requestId).status, Is.EqualTo("executing"));
        runtime.Tick();
        Assert.That(Query(request.requestId).status, Is.EqualTo("completed"));
    }

    [Test]
    public void RepeatedCommandsAcrossReconnectCannotExecuteTwice()
    {
        var request = Command(); connection.Process(request); runtime.Tick();
        adapter.Complete!(new(true, "done")); runtime.Tick();
        Assert.That(connection.Process(request).receipt.status, Is.EqualTo("completed"));
        var reconnected = runtime.OpenConnection();
        var handshaken = reconnected.Process(new() { requestId = Guid.NewGuid().ToString(), operation = "hello" });
        request.session = handshaken.session;
        Assert.That(reconnected.Process(request).receipt.status, Is.EqualTo("completed"));
        Assert.That(Query(request.requestId, reconnected, handshaken.session).status, Is.EqualTo("completed"));
        Assert.That(adapter.Begins, Is.EqualTo(1));
    }

    [Test]
    public void CommandIdCannotBeRepurposed()
    {
        var request = Command(); connection.Process(request);
        request.command.speed = 3;
        Assert.That(connection.Process(request).code, Is.EqualTo("conflict"));
        runtime.Tick(); Assert.That(adapter.Begins, Is.EqualTo(1));
    }

    [Test]
    public void StaleRuntimeAndGenerationAreRecordedAsRejected()
    {
        var request = Command(); request.command.runtimeId = Guid.NewGuid().ToString();
        Assert.That(connection.Process(request).receipt.status, Is.EqualTo("rejected"));
        request = Command(); request.command.expectedGeneration--;
        Assert.That(connection.Process(request).receipt.status, Is.EqualTo("rejected"));
        runtime.Tick(); Assert.That(adapter.Begins, Is.Zero);
    }

    [Test]
    public void ExternalRuntimeMutationInvalidatesAlreadyQueuedCommand()
    {
        var request = Command(); connection.Process(request);
        adapter.Revision++;
        runtime.Tick();
        Assert.That(Query(request.requestId).status, Is.EqualTo("rejected"));
        Assert.That(adapter.Begins, Is.Zero);
    }

    [Test]
    public void RunMutationRejectsOtherCommandsFromOldSnapshot()
    {
        var first = Command("start"); var old = Command();
        connection.Process(first); connection.Process(old); runtime.Tick();
        adapter.Revision++; adapter.Complete!(new(true, "new run")); runtime.Tick();
        Assert.That(Query(first.requestId).status, Is.EqualTo("completed"));
        Assert.That(Query(old.requestId).status, Is.EqualTo("rejected"));
        Assert.That(adapter.Begins, Is.EqualTo(1));
    }

    [Test]
    public void WorkerCallbacksCannotPublishCompletionOrReadNativeAdapter()
    {
        var request = Command(); connection.Process(request); runtime.Tick();
        Task.Run(() => adapter.Complete!(new(true, "later"))).GetAwaiter().GetResult();
        Assert.That(Query(request.requestId).status, Is.EqualTo("executing"));
        Assert.Throws<InvalidOperationException>(() => Task.Run(runtime.Tick).GetAwaiter().GetResult());
        runtime.Tick(); Assert.That(Query(request.requestId).status, Is.EqualTo("completed"));
    }

    [Test]
    public void DuplicateCompletionCannotChangeTerminalReceipt()
    {
        var request = Command(); connection.Process(request); runtime.Tick();
        adapter.Complete!(new(true, "first")); adapter.Complete(new(false, "second")); runtime.Tick();
        Assert.That(Query(request.requestId).status, Is.EqualTo("completed"));
        Assert.That(Query(request.requestId).message, Is.EqualTo("first"));
    }

    [Test]
    public void ObservationFailureDoesNotExposeStaleReadySnapshot()
    {
        var request = Command(); connection.Process(request); runtime.Tick();
        adapter.FailCapture = true; runtime.Tick();
        Assert.That(Query(request.requestId).status, Is.EqualTo("failed"));
        var response = connection.Process(new() { requestId = Guid.NewGuid().ToString(), session = hello.session, operation = "status" });
        Assert.That(response.snapshot.state, Is.EqualTo("unavailable"));
        Assert.That(response.snapshot.capabilities, Is.Empty);
    }

    [Test]
    public void CaptureLossAfterSubmissionEndsReceiptsAndNeverReplaysThem()
    {
        adapter.FailAfterBegin = true;
        var first = Command();
        var next = Command();
        connection.Process(first);
        connection.Process(next);
        Assert.DoesNotThrow(runtime.Tick);
        var failed = Query(first.requestId);
        Assert.That(failed.status, Is.EqualTo("failed"));
        Assert.That(PracticeFault.Prefix(failed.message), Is.SameAs(PracticeFault.Observation));
        Assert.That(Query(next.requestId).status, Is.EqualTo("rejected"));
        ControlResponse Status() => connection.Process(new() { requestId = Guid.NewGuid().ToString(),
            session = hello.session, operation = "status", queryCommandId = ControlContract.DiagnosticsFeature });
        var blocked = Status().snapshot;
        Assert.That(blocked.pluginVersion, Is.Not.Empty);
        Assert.That(blocked.state, Is.EqualTo("unavailable"));
        Assert.That(blocked.capabilities, Is.Empty);
        Assert.That(blocked.diagnostic.code, Is.EqualTo(PracticeFault.Observation.Code));
        Assert.That(blocked.blockReason, Does.Not.Contain("lost observation"));
        runtime.Tick();
        Assert.That(Status().snapshot.generation, Is.EqualTo(blocked.generation));
        adapter.FailAfterBegin = false;
        adapter.Complete!(new(true, "late"));
        runtime.Tick();
        Assert.That(Status().snapshot.state, Is.EqualTo("ready"));
        Assert.That(Query(first.requestId).status, Is.EqualTo("failed"));
        Assert.That(adapter.Begins, Is.EqualTo(1));
    }

    [Test]
    public void RevisionLossAndAsyncRoomErrorsReachTheGamePanelWithoutPrivateDetails()
    {
        adapter.FailRevision = true;
        Assert.DoesNotThrow(runtime.Tick);
        Assert.That(runtime.LastFault?.code, Is.EqualTo(PracticeFault.Observation.Code));
        adapter.FailRevision = false;
        adapter.Room = new RoomSnapshot { mappingDetail = PracticeFault.Renewal.WithDetail("private router address") };
        runtime.Tick();
        var incident = runtime.LastFault!;
        Assert.That(incident.code, Is.EqualTo(PracticeFault.Renewal.Code));
        Assert.That(JsonSerializer.Serialize(incident, ControlJson.Options), Does.Not.Contain("private"));
        runtime.RecordFault(PracticeFault.Camera);
        runtime.Tick();
        Assert.That(runtime.LastFault?.code, Is.EqualTo(PracticeFault.Camera.Code));
    }

    [Test]
    public void DiagnosticSnapshotIsOptInImmutableAndBoundedAcrossRepeatedFrames()
    {
        Assert.That(runtime.RecordFault(PracticeFault.Simulation, new Exception("private")), Is.True);
        Assert.That(runtime.RecordFault(PracticeFault.Simulation), Is.False);
        Assert.That(runtime.RecordFault(PracticeFault.Camera), Is.True);
        Assert.That(runtime.RecordFault(PracticeFault.Simulation), Is.False);
        ControlResponse Status(string tokens) => connection.Process(new() { requestId = Guid.NewGuid().ToString(),
            session = hello.session, operation = "status", queryCommandId = tokens });
        var old = JsonSerializer.Serialize(Status(ControlContract.BriefingFeature), ControlJson.Options);
        Assert.That(old, Does.Not.Contain("\"diagnostic\":"));
        var current = Status(ControlContract.BriefingFeature + "+" + ControlContract.DiagnosticsFeature);
        Assert.That(current.snapshot.diagnostic.code, Is.EqualTo(PracticeFault.Camera.Code));
        Assert.That(current.snapshot.briefingEnabled, Is.True);
        current.snapshot.diagnostic.code = "changed";
        Assert.That(Status("").snapshot.diagnostic.code, Is.EqualTo(PracticeFault.Camera.Code));
        var legacy = runtime.OpenConnection().Process(new() { operation = "hello", requestId = Guid.NewGuid().ToString() });
        Assert.That(legacy.snapshot.diagnostic, Is.Null);
    }

    [Test]
    public void ReportsOnlyRenderKnownFieldsAndNeverCopyFreeText()
    {
        const string secret = @"C:\Users\sample\private.log MQ6-SECRET 192.0.2.2 user=secret";
        var incident = PracticeFault.Observation.Stamp(new InvalidOperationException(secret));
        var report = PracticeFault.Observation.Report(incident, "1.0.3.0", secret, secret, secret);
        Assert.That(report, Does.Contain(PracticeFault.Observation.Code).And.Contain("1.0.3.0").And.Contain("HRESULT").And.Contain("处理建议"));
        Assert.That(report, Does.Not.Contain("sample").And.Not.Contain("SECRET").And.Not.Contain("192.0.2.2").And.Not.Contain("user="));
        Assert.That(PracticeFault.Prefix("[MQ-Z999] " + secret), Is.Null);
        Assert.That(PracticeFault.Prefix(secret + PracticeFault.Observation.Message), Is.Null);
        var fields = typeof(PracticeFault).GetFields().Where(f => f.FieldType == typeof(PracticeFault)).ToArray();
        Assert.That(fields.Length, Is.GreaterThan(40));
        foreach (var field in fields)
        {
            var fault = (PracticeFault)field.GetValue(null)!;
            Assert.That(PracticeFault.Prefix(fault.Message), Is.SameAs(fault));
            Assert.That(fault.Code, Does.Match("^MQ-[PCDUR][0-9]{3}$"));
            Assert.That(fault.Advice, Is.Not.Empty);
        }
    }

    [Test]
    public void SessionHandshakeAndUnsupportedActionsAreEnforced()
    {
        var request = Command(); request.session = "old";
        Assert.That(connection.Process(request).code, Is.EqualTo("session"));
        request = Command("executeArbitraryNative");
        Assert.That(connection.Process(request).receipt.status, Is.EqualTo("rejected"));
        Assert.That(adapter.Begins, Is.Zero);
    }

    [Test]
    public void NpcOperationCapabilityIsRecheckedBeforeExecution()
    {
        adapter.Capabilities = ["command.setNpc", "npc.ai"];
        runtime.Tick();
        var request = Command("setNpc"); request.command.npc = new() { id = "actor:00000001", operation = "ai", enabled = false };
        Assert.That(connection.Process(request).receipt.status, Is.EqualTo("queued"));
        adapter.Capabilities = ["command.setNpc", "npc.move"];
        runtime.Tick();
        Assert.That(Query(request.requestId).status, Is.EqualTo("rejected"));
        Assert.That(adapter.Begins, Is.Zero);
    }

    [Test]
    public void NpcOperationWithoutMatchingCapabilityCannotQueue()
    {
        adapter.Capabilities = ["command.setNpc", "npc.move"];
        runtime.Tick();
        var request = Command("setNpc"); request.command.npc = new() { id = "actor:00000001", operation = "ai" };
        Assert.That(connection.Process(request).receipt.status, Is.EqualTo("rejected"));
        Assert.That(adapter.Begins, Is.Zero);
    }

    private static async Task<ControlResponse> Exchange(NamedPipeClientStream pipe, ControlRequest request)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var bytes = JsonSerializer.SerializeToUtf8Bytes(request, ControlJson.Options);
        var size = new byte[4]; BinaryPrimitives.WriteInt32LittleEndian(size, bytes.Length);
        await pipe.WriteAsync(size, timeout.Token); await pipe.WriteAsync(bytes, timeout.Token);
        await pipe.ReadExactlyAsync(size, timeout.Token);
        var length = BinaryPrimitives.ReadInt32LittleEndian(size);
        Assert.That(length, Is.InRange(1, ControlContract.MaxFrameBytes));
        var response = new byte[length]; await pipe.ReadExactlyAsync(response, timeout.Token);
        return JsonSerializer.Deserialize<ControlResponse>(response, ControlJson.Options)!;
    }

    private T Pump<T>(Task<T> task)
    {
        var timeout = Stopwatch.StartNew();
        while (!task.IsCompleted && timeout.Elapsed < TimeSpan.FromSeconds(8)) { runtime.Tick(); Thread.Sleep(2); }
        Assert.That(task.IsCompleted, Is.True, "Loopback did not finish.");
        return task.GetAwaiter().GetResult();
    }

    [Test]
    public void ActualPipeLoopbackCompletesCommandsAndDisconnectDoesNotLeave()
    {
        adapter.CompleteImmediately = true;
        var name = "Moniqi.Control.Test." + Guid.NewGuid().ToString("N");
        using var server = new ControlPipeServer(runtime, name);
        Assert.That(server.Ready.Wait(TimeSpan.FromSeconds(2)), Is.True);
        var requestId = Guid.NewGuid().ToString();
        var task = Task.Run(async () =>
        {
            using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
            await pipe.ConnectAsync(2000);
            var hi = await Exchange(pipe, new() { requestId = Guid.NewGuid().ToString(), operation = "hello" });
            var queued = await Exchange(pipe, new() { requestId = requestId, session = hi.session, operation = "command",
                command = new() { action = "setSpeed", speed = 2, runtimeId = hi.snapshot.runtimeId, expectedGeneration = hi.snapshot.generation } });
            Assert.That(queued.receipt.status, Is.EqualTo("queued"));
            ControlResponse receipt;
            do { await Task.Delay(5); receipt = await Exchange(pipe, new() { requestId = Guid.NewGuid().ToString(), session = hi.session, operation = "receipt", queryCommandId = requestId }); }
            while (receipt.receipt.status is "queued" or "executing");
            return receipt;
        });
        Assert.That(Pump(task).receipt.status, Is.EqualTo("completed"));
        runtime.Tick();
        Assert.That(adapter.Actions, Is.EqualTo(new[] { "setSpeed" }));
    }

    [Test]
    public void ListenerIsReleasedBeforeIdleReloadReusesSamePipe()
    {
        var name = "Moniqi.Control.Reload." + Guid.NewGuid().ToString("N");
        var first = new ControlPipeServer(runtime, name);
        Assert.That(first.Ready.Wait(TimeSpan.FromSeconds(2)), Is.True);
        first.Dispose();
        Assert.That(first.Completion.IsCompleted, Is.True);
        using var next = new ControlPipeServer(runtime, name);
        Assert.That(next.Ready.Wait(TimeSpan.FromSeconds(2)), Is.True);
        var task = Task.Run(async () => { using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous); await pipe.ConnectAsync(2000); return await Exchange(pipe, new() { requestId = Guid.NewGuid().ToString(), operation = "hello" }); });
        Assert.That(Pump(task).ok, Is.True);
        Assert.That(adapter.Begins, Is.Zero);
    }

    [TestCase("status", null)]
    [TestCase("--set-speed", "1.5")]
    public void StandaloneCliUsesActualFramingHandshakeAndReceipts(string action, string? value)
    {
        adapter.CompleteImmediately = true;
        var name = "Moniqi.Control.Cli." + Guid.NewGuid().ToString("N");
        using var server = new ControlPipeServer(runtime, name);
        Assert.That(server.Ready.Wait(TimeSpan.FromSeconds(2)), Is.True);
        var args = value == null ? new[] { action, "--pipe", name } : new[] { action, value, "--pipe", name };
        Assert.That(Pump(Task.Run(() => ControlCli.Run(args))), Is.Zero);
        Assert.That(adapter.Actions, Is.EqualTo(value == null ? Array.Empty<string>() : new[] { "setSpeed" }));
    }

    [Test]
    public void LeaveCliWaitsForVerifiedCompletionBeyondTheOldDeadlineWithoutResubmitting()
    {
        var name = "Moniqi.Control.SlowLeave." + Guid.NewGuid().ToString("N");
        using var server = new ControlPipeServer(runtime, name);
        Assert.That(server.Ready.Wait(TimeSpan.FromSeconds(2)), Is.True);
        var task = Task.Run(() => ControlCli.Run(["--leave", "--pipe", name]));
        var elapsed = Stopwatch.StartNew();
        var released = false;
        while (!task.IsCompleted && elapsed.Elapsed < TimeSpan.FromSeconds(24))
        {
            runtime.Tick();
            if (!released && elapsed.Elapsed.TotalSeconds >= 16.5 && adapter.Complete != null)
            {
                Assert.That(task.IsCompleted, Is.False, "A queued leave must wait for its terminal receipt.");
                adapter.State = "offline";
                adapter.Complete(new(true, "Native reload and original state verified."));
                released = true;
            }
            Thread.Sleep(2);
        }
        Assert.That(released, Is.True);
        Assert.That(task.IsCompleted, Is.True);
        Assert.That(task.GetAwaiter().GetResult(), Is.Zero);
        Assert.That(adapter.Actions, Is.EqualTo(new[] { "leave" }));
    }

    [TestCase("validateNpcHealing")]
    [TestCase("validateNpcDefense")]
    [TestCase("validateHealerBarrier")]
    [TestCase("validatePracticeAdlo")]
    [TestCase("validatePracticeAction")]
    public void FixedValidationRequiresCapabilityAndPreservesStructuredTerminalReceiptWithoutReexecution(string action)
    {
        var rejected=Command(action);
        Assert.That(connection.Process(rejected).receipt.status,Is.EqualTo("rejected"));
        Assert.That(adapter.Begins,Is.Zero);
        adapter.Capabilities=["command."+action];
        adapter.CompleteImmediately=true;
        adapter.CompletionMessage=JsonSerializer.Serialize(new {source="SYNTHETIC controlled "+action+" validation fixture",predicted=48204,confirmed=48204});
        runtime.Tick();
        var request=Command(action);
        Assert.That(connection.Process(request).receipt.status,Is.EqualTo("queued"));
        runtime.Tick();runtime.Tick();
        var receipt=Query(request.requestId);
        Assert.That(receipt.status,Is.EqualTo("completed"));
        using var result=JsonDocument.Parse(receipt.message);
        Assert.That(result.RootElement.GetProperty("source").GetString(),Does.StartWith("SYNTHETIC"));
        Assert.That(result.RootElement.GetProperty("confirmed").GetInt32(),Is.EqualTo(48204));
        Assert.That(connection.Process(request).receipt.status,Is.EqualTo("completed"));
        runtime.Tick();Assert.That(adapter.Begins,Is.EqualTo(1));
    }

    [TestCase("validateNpcHealing")]
    [TestCase("validateNpcDefense")]
    [TestCase("validateHealerBarrier")]
    [TestCase("validatePracticeAdlo")]
    [TestCase("validatePracticeAction")]
    public void FixedValidationCapabilityIsRecheckedBeforeFrameworkExecution(string action)
    {
        adapter.Capabilities=["command."+action];runtime.Tick();
        var request=Command(action);connection.Process(request);
        adapter.Capabilities=Array.Empty<string>();runtime.Tick();
        Assert.That(Query(request.requestId).status,Is.EqualTo("rejected"));
        Assert.That(adapter.Begins,Is.Zero);
    }

    [TestCase(false,"--validate-npc-healing","validateNpcHealing")]
    [TestCase(true,"--validate-npc-healing","validateNpcHealing")]
    [TestCase(false,"--validate-practice-action","validatePracticeAction")]
    [TestCase(true,"--validate-practice-action","validatePracticeAction")]
    [TestCase(false,"--validate-npc-defense","validateNpcDefense")]
    [TestCase(true,"--validate-npc-defense","validateNpcDefense")]
    [TestCase(false,"--validate-healer-barrier","validateHealerBarrier")]
    [TestCase(true,"--validate-healer-barrier","validateHealerBarrier")]
    [TestCase(false,"--validate-practice-adlo","validatePracticeAdlo")]
    [TestCase(true,"--validate-practice-adlo","validatePracticeAdlo")]
    public void FixedValidationCliUsesOneFixedCommandWithNoEditableDamageOrHealthParameter(bool available,string option,string action)
    {
        adapter.CompleteImmediately=true;
        adapter.Capabilities=available?["command."+action]:Array.Empty<string>();runtime.Tick();
        var name="Moniqi.Control.HealingCli."+Guid.NewGuid().ToString("N");
        using var server=new ControlPipeServer(runtime,name);
        Assert.That(server.Ready.Wait(TimeSpan.FromSeconds(2)),Is.True);
        var code=Pump(Task.Run(()=>ControlCli.Run(new[]{option,"--pipe",name})));
        Assert.That(code,Is.EqualTo(available?0:2));
        Assert.That(adapter.Begins,Is.EqualTo(available?1:0));
        if(available)
        {
            Assert.That(adapter.LastCommand!.action,Is.EqualTo(action));
            Assert.That(adapter.LastCommand.npc,Is.Null);
            Assert.That(adapter.LastCommand.dutyId,Is.Empty);Assert.That(adapter.LastCommand.phaseId,Is.Empty);
            Assert.That(adapter.LastCommand.seed,Is.Zero);
        }
    }

    [TestCase("--validate-npc-healing")]
    [TestCase("--validate-npc-defense")]
    [TestCase("--validate-practice-action")]
    public void FixedValidationCliRejectsUnexpectedScalarBeforeConnecting(string option) =>
        Assert.That(ControlCli.Run(new[]{option,"999999"}).GetAwaiter().GetResult(),Is.EqualTo(1));
    [TestCase(0,true,"ready")] [TestCase(24,true,"ready")] [TestCase(28,true,"ready")]
    [TestCase(19,true,"ready")] [TestCase(25,true,"ready")] [TestCase(30,true,"ready")] [TestCase(42,true,"ready")]
    [TestCase(28,false,"ready")] [TestCase(28,true,"running")]
    public void PracticeJobCliRequiresReadyAvailableOptionAndPreservesWire(int job,bool available,string state)
    {
        adapter.State=state;adapter.CompleteImmediately=true;adapter.Capabilities=["command.setPracticeJob"];
        adapter.PracticeJob=new(){supportedJobs=[new(){jobId=job,level=90,available=available}]};runtime.Tick();
        var name="Moniqi.Control.PracticeCli."+Guid.NewGuid().ToString("N");
        using var server=new ControlPipeServer(runtime,name);Assert.That(server.Ready.Wait(TimeSpan.FromSeconds(2)),Is.True);
        var code=Pump(Task.Run(()=>ControlCli.Run(["--practice-job",job.ToString(),"--pipe",name])));
        if(available&&state=="ready")
        {Assert.That(code,Is.Zero);Assert.That(adapter.LastCommand!.playerJob,Is.EqualTo(job));Assert.That(adapter.LastCommand.playerLevel,Is.EqualTo(90));Assert.That(adapter.Begins,Is.EqualTo(1));}
        else {Assert.That(code,Is.EqualTo(1));Assert.That(adapter.Begins,Is.Zero);}
    }
    [TestCase(100,true)][TestCase(90,true)][TestCase(100,false)]
    public void ActualMnk100CliRequiresTheExactAdvertisedLevel(int advertisedLevel,bool available)
    {
        adapter.State="ready";adapter.CompleteImmediately=true;adapter.Capabilities=["command.setPracticeJob"];
        adapter.PracticeJob=new(){supportedJobs=[new(){jobId=20,level=advertisedLevel,available=available}]};runtime.Tick();
        var name="Moniqi.Control.Mnk100Cli."+Guid.NewGuid().ToString("N");
        using var server=new ControlPipeServer(runtime,name);Assert.That(server.Ready.Wait(TimeSpan.FromSeconds(2)),Is.True);
        var code=Pump(Task.Run(()=>ControlCli.Run(["--practice-job","20","--practice-level","100","--pipe",name])));
        if(available&&advertisedLevel==100)
        {Assert.That(code,Is.Zero);Assert.That(adapter.LastCommand!.playerJob,Is.EqualTo(20));Assert.That(adapter.LastCommand.playerLevel,Is.EqualTo(100));Assert.That(adapter.Begins,Is.EqualTo(1));}
        else{Assert.That(code,Is.EqualTo(1));Assert.That(adapter.Begins,Is.Zero);}
    }
    [TestCase(22,100)][TestCase(20,99)][TestCase(0,100)]
    public void UnreviewedPracticeLevelsAreRejectedBeforeConnecting(int job,int level)=>
        Assert.That(ControlCli.Run(["--practice-job",job.ToString(),"--practice-level",level.ToString()]).GetAwaiter().GetResult(),Is.EqualTo(1));

    [TestCase(true)] [TestCase(false)]
    public void NpcMoveCliUsesExistingOwnedActorBoundaryAndExactCoordinates(bool available)
    {
        adapter.CompleteImmediately=true;
        adapter.Capabilities=available?["command.setNpc","npc.move"]:["command.setNpc","npc.ai"];runtime.Tick();
        var name="Moniqi.Control.MoveCli."+Guid.NewGuid().ToString("N");
        using var server=new ControlPipeServer(runtime,name);Assert.That(server.Ready.Wait(TimeSpan.FromSeconds(2)),Is.True);
        var code=Pump(Task.Run(()=>ControlCli.Run(["--npc-move","actor:4000FE08","1.25","0","-2","--pipe",name])));
        Assert.That(code,Is.EqualTo(available?0:2)); Assert.That(adapter.Begins,Is.EqualTo(available?1:0));
        if(available)
        {
            var npc=adapter.LastCommand!.npc;
            Assert.That(npc.id,Is.EqualTo("actor:4000FE08"));Assert.That(npc.operation,Is.EqualTo("move"));
            Assert.That(npc.x,Is.EqualTo(1.25f));Assert.That(npc.y,Is.Zero);Assert.That(npc.z,Is.EqualTo(-2f));
        }
    }
    [TestCase("NaN")] [TestCase("Infinity")] [TestCase("10001")]
    public void NpcMoveCliRejectsInvalidPositionBeforeConnection(string coordinate)
        =>Assert.That(ControlCli.Run(["--npc-move","actor:4000FE08",coordinate,"0","0"]).GetAwaiter().GetResult(),Is.EqualTo(1));
    [TestCase(true,true)] [TestCase(true,false)] [TestCase(false,false)]
    public void NpcAiCliRetainsOwnedActorAndCapabilityBoundary(bool available,bool enabled)
    {
        adapter.CompleteImmediately=true;adapter.Capabilities=available?["command.setNpc","npc.ai"]:["command.setNpc","npc.move"];runtime.Tick();
        var name="Moniqi.Control.AiCli."+Guid.NewGuid().ToString("N");
        using var server=new ControlPipeServer(runtime,name);Assert.That(server.Ready.Wait(TimeSpan.FromSeconds(2)),Is.True);
        var code=Pump(Task.Run(()=>ControlCli.Run(["--npc-ai","actor:4000FE08",enabled.ToString(),"--pipe",name])));
        Assert.That(code,Is.EqualTo(available?0:2));Assert.That(adapter.Begins,Is.EqualTo(available?1:0));
        if(available){Assert.That(adapter.LastCommand!.npc.operation,Is.EqualTo("ai"));Assert.That(adapter.LastCommand.npc.id,Is.EqualTo("actor:4000FE08"));Assert.That(adapter.LastCommand.npc.enabled,Is.EqualTo(enabled));}
    }
    [TestCase("bad","false")] [TestCase("actor:4000FE08","0")]
    public void NpcAiCliRejectsInvalidInputBeforeConnecting(string actor,string enabled)
        =>Assert.That(ControlCli.Run(["--npc-ai",actor,enabled]).GetAwaiter().GetResult(),Is.EqualTo(1));
    [TestCase("-1")] [TestCase("36")]
    public void PracticeJobCliRejectsUnsupportedJobBeforeConnection(string job)
        =>Assert.That(ControlCli.Run(["--practice-job",job]).GetAwaiter().GetResult(),Is.EqualTo(1));

    [TestCase(true,24305u)] [TestCase(true,24311u)] [TestCase(true,25758u)] [TestCase(true,140u)] [TestCase(false,24305u)]
    public void SourceSupportCliRequiresCapabilityAndPreservesOnlyActionIdentity(bool available,uint actionId)
    {
        adapter.CompleteImmediately=true;adapter.Capabilities=available?["command.validatePracticeJobSupport"]:[];runtime.Tick();
        var name="Moniqi.Control.SupportCli."+Guid.NewGuid().ToString("N");
        using var server=new ControlPipeServer(runtime,name);Assert.That(server.Ready.Wait(TimeSpan.FromSeconds(2)),Is.True);
        var code=Pump(Task.Run(()=>ControlCli.Run(["--validate-practice-job-support",actionId.ToString(),"--pipe",name])));
        Assert.That(code,Is.EqualTo(available?0:2));Assert.That(adapter.Begins,Is.EqualTo(available?1:0));
        if(available){Assert.That(adapter.LastCommand!.action,Is.EqualTo("validatePracticeJobSupport"));Assert.That(adapter.LastCommand.playerActionId,Is.EqualTo(actionId));Assert.That(adapter.LastCommand.npc,Is.Null);Assert.That(adapter.LastCommand.playerJob,Is.Zero);}
    }
    [TestCase("0")] [TestCase("-1")] [TestCase("NaN")] [TestCase("4294967296")]
    public void SourceSupportCliRejectsInvalidIdentityBeforeConnecting(string action)
        =>Assert.That(ControlCli.Run(["--validate-practice-job-support",action]).GetAwaiter().GetResult(),Is.EqualTo(1));
    [Test]
    public void SourceSupportCliPreservesExplicitPartyRecipientWithoutAnNpcMutation()
    {
        adapter.CompleteImmediately=true;adapter.Capabilities=["command.validatePracticeJobSupport"];runtime.Tick();
        var name="Moniqi.Control.PartySupportCli."+Guid.NewGuid().ToString("N");
        using var server=new ControlPipeServer(runtime,name);Assert.That(server.Ready.Wait(TimeSpan.FromSeconds(2)),Is.True);
        Assert.That(Pump(Task.Run(()=>ControlCli.Run(["--validate-practice-job-support","3541","--support-target","actor:10FFFE01","--pipe",name]))),Is.Zero);
        Assert.That(adapter.Begins,Is.EqualTo(1));Assert.That(adapter.LastCommand!.playerActionId,Is.EqualTo(3541));
        Assert.That(adapter.LastCommand.playerActionTarget,Is.EqualTo("actor:10FFFE01"));Assert.That(adapter.LastCommand.npc,Is.Null);
    }
    [TestCase(true)] [TestCase(false)]
    public void EncounterIncomingArmCliRequiresCapabilityAndSubmitsOnlyOneArm(bool available)
    {
        adapter.CompleteImmediately=true;adapter.Capabilities=available?["command.armEncounterIncomingReference"]:[];runtime.Tick();
        var name="Moniqi.Control.EncounterIncoming."+Guid.NewGuid().ToString("N");
        using var server=new ControlPipeServer(runtime,name);Assert.That(server.Ready.Wait(TimeSpan.FromSeconds(2)),Is.True);
        var code=Pump(Task.Run(()=>ControlCli.Run(["--arm-encounter-incoming-reference","--pipe",name])));
        Assert.That(code,Is.EqualTo(available?0:2));Assert.That(adapter.Begins,Is.EqualTo(available?1:0));
        if(available){Assert.That(adapter.LastCommand!.action,Is.EqualTo("armEncounterIncomingReference"));Assert.That(adapter.LastCommand.npc,Is.Null);Assert.That(adapter.LastCommand.playerActionId,Is.Zero);}
    }
    [TestCase(true,true)] [TestCase(true,false)] [TestCase(false,false)]
    public void NextRunNpcAiCliUsesOneExplicitCapabilityAndBoolean(bool available,bool enabled)
    {
        adapter.CompleteImmediately=true;adapter.Capabilities=available?["command.configureNextRunNpcAi"]:[];runtime.Tick();
        var name="Moniqi.Control.StartupAi."+Guid.NewGuid().ToString("N");
        using var server=new ControlPipeServer(runtime,name);Assert.That(server.Ready.Wait(TimeSpan.FromSeconds(2)),Is.True);
        var code=Pump(Task.Run(()=>ControlCli.Run(["--next-run-npc-ai",enabled.ToString(),"--pipe",name])));
        Assert.That(code,Is.EqualTo(available?0:2));Assert.That(adapter.Begins,Is.EqualTo(available?1:0));
        if(available){Assert.That(adapter.LastCommand!.action,Is.EqualTo("configureNextRunNpcAi"));Assert.That(adapter.LastCommand.enabled,Is.EqualTo(enabled));Assert.That(adapter.LastCommand.npc,Is.Null);}
    }
    [TestCase(true,true)] [TestCase(true,false)] [TestCase(false,true)]
    public void NextRunDirectHitsCliRequiresExplicitRuntimeCapability(bool available,bool enabled)
    {
        adapter.CompleteImmediately=true;adapter.Capabilities=available?["command.configureNextRunDirectHits"]:[];runtime.Tick();
        var name="Moniqi.Control.DirectHits."+Guid.NewGuid().ToString("N");
        using var server=new ControlPipeServer(runtime,name);Assert.That(server.Ready.Wait(TimeSpan.FromSeconds(2)),Is.True);
        var code=Pump(Task.Run(()=>ControlCli.Run(["--next-run-direct-hits",enabled.ToString(),"--pipe",name])));
        Assert.That(code,Is.EqualTo(available?0:2));Assert.That(adapter.Begins,Is.EqualTo(available?1:0));
        if(available){Assert.That(adapter.LastCommand!.action,Is.EqualTo("configureNextRunDirectHits"));Assert.That(adapter.LastCommand.enabled,Is.EqualTo(enabled));}
    }
    [TestCase(true)] [TestCase(false)]
    public void ActualDsrCliRequiresItsIndependentCapability(bool available)
    {
        adapter.CompleteImmediately=true;adapter.Capabilities=available?["command.setActualDsrAttributes"]:[];runtime.Tick();
        var name="Moniqi.Tests."+Guid.NewGuid().ToString("N");using var server=new ControlPipeServer(runtime,name);Assert.That(server.Ready.Wait(TimeSpan.FromSeconds(2)),Is.True);
        var code=Pump(Task.Run(()=>ControlCli.Run(["--actual-dsr-attributes","--pipe",name])));
        Assert.That(code,Is.EqualTo(available?0:2));Assert.That(adapter.Begins,Is.EqualTo(available?1:0));
        if(available)Assert.That(adapter.LastCommand!.action,Is.EqualTo("setActualDsrAttributes"));
    }
    [TestCase("bad",true)] [TestCase("actor:10FFFE01",false)]
    public void SourceSupportCliRejectsMalformedOrUnrelatedTargetsBeforeConnection(string target,bool support)
        =>Assert.That(ControlCli.Run(support?["--validate-practice-job-support","3541","--support-target",target]:["status","--support-target",target]).GetAwaiter().GetResult(),Is.EqualTo(1));

    [Test]
    public void LimitBreakControlNegotiationAndCommandRoundTripOnlyOnNegotiatedConnection()
    {
        adapter.Capabilities = [ControlContract.LimitBreakControlFeature, "command.setLimitBreak"];
        adapter.CompleteImmediately = true;
        runtime.Tick();
        var legacy = runtime.OpenConnection();
        var legacyHello = legacy.Process(new() { requestId = Guid.NewGuid().ToString(), operation = "hello" });
        Assert.That(legacyHello.snapshot.limitBreak.locked, Is.Null);
        Assert.That(legacyHello.snapshot.limitBreak.reserveForPlayer, Is.Null);
        Assert.That(legacyHello.snapshot.limitBreak.canAdjust, Is.Null);
        var negotiated = connection.Process(new()
        {
            requestId = Guid.NewGuid().ToString(),
            operation = "status",
            session = hello.session,
            queryCommandId = ControlContract.TeachingFeature + "+" + ControlContract.LimitBreakControlFeature
        });
        Assert.That(negotiated.snapshot.limitBreak.filledBars, Is.EqualTo(2));
        Assert.That(negotiated.snapshot.limitBreak.locked, Is.False);
        Assert.That(negotiated.snapshot.limitBreak.canAdjust, Is.True);
        var queued = connection.Process(new()
        {
            requestId = Guid.NewGuid().ToString(),
            session = hello.session,
            operation = "command",
            command = new()
            {
                action = "setLimitBreak",
                limitBreakControl = new() { bars = 3f, locked = true, reserveForPlayer = true },
                runtimeId = negotiated.snapshot.runtimeId,
                expectedGeneration = negotiated.snapshot.generation
            }
        });
        Assert.That(queued.receipt.status, Is.EqualTo("queued"));
        adapter.LimitBreak = new() { currentUnits = 30000, barUnits = 10000, barCount = 3, filledBars = 3, locked = true, reserveForPlayer = true, canAdjust = true };
        runtime.Tick();
        Assert.That(adapter.LastCommand!.action, Is.EqualTo("setLimitBreak"));
        Assert.That(adapter.LastCommand.limitBreakControl.bars, Is.EqualTo(3f));
        Assert.That(adapter.LastCommand.limitBreakControl.locked, Is.True);
        Assert.That(adapter.LastCommand.limitBreakControl.reserveForPlayer, Is.True);
        var updated = connection.Process(new() { requestId = Guid.NewGuid().ToString(), operation = "status", session = hello.session });
        Assert.That(updated.snapshot.limitBreak.filledBars, Is.EqualTo(3));
        Assert.That(updated.snapshot.limitBreak.locked, Is.True);
        Assert.That(updated.snapshot.limitBreak.reserveForPlayer, Is.True);
        var legacyStatus = legacy.Process(new() { requestId = Guid.NewGuid().ToString(), operation = "status", session = legacyHello.session });
        Assert.That(legacyStatus.snapshot.limitBreak.locked, Is.Null);
    }
}


