using System.IO.Pipes;
using System.Text.Json;
using Moniqi.Control.Protocol;
using Moniqi.Control.Transport;

var checks = new List<string>();
void Check(bool ok, string name) { if (!ok) throw new Exception(name); checks.Add(name); Console.WriteLine("PASS " + name); }
var json = new JsonSerializerOptions { IncludeFields = true };
string Encode<T>(T value) => JsonSerializer.Serialize(value, json);
async Task Until(Func<bool> condition) { for (var i = 0; i < 200; i++) { if (condition()) return; await Task.Delay(20); } throw new Exception("timed out waiting for test state"); }
var pipeName = "Moniqi.Control.Test." + Guid.NewGuid().ToString("N");
var roomKey = RoomLanKey.Encode(RoomOptions.LanKeyPrefix, new(System.Net.IPAddress.Loopback, 49761), new byte[16], new byte[32]);
int commandCount = 0, queryCount = 0;
string commandId = "";
ControlCommand received = null;
var operations = new List<string>();
var serverReady = new TaskCompletionSource();
RuntimeSnapshot Snapshot(long generation) => new RuntimeSnapshot { practiceFramework = "soil", diagnostic = PracticeFault.Music.Stamp(),
    actHits = new PracticeActPage { jobs = new[] { 21, 19, 24, 28 }, hits = new[] { new PracticeActHit { action = 802, amount = 123 } } },
    briefingEnabled = true, lastRun = new LastRunSnapshot { rows = new[] { new LastRunRow { damage = 5000000000L } } }, teachingEnabled = true, teaching = new TeachingFrame { x = 6 },
    duties = new[] { new DutyInfo { phases = new[] { new PhaseInfo { strategy = "sample" } } } }, runtimeId = "runtime-A", generation = generation, capabilities = new[] { "command.enter", "command.leave", "command.createRoom", "command.joinRoom" }, state = "ready" };
async Task Serve()
{
    for (var connection = 0; connection < 2; connection++)
    {
        using var pipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        serverReady.TrySetResult();
        await pipe.WaitForConnectionAsync();
        var session = Guid.NewGuid().ToString("D");
        try
        {
            while (pipe.IsConnected)
            {
                var request = JsonSerializer.Deserialize<ControlRequest>(await ControlFraming.ReadAsync(pipe, CancellationToken.None), json);
                lock (operations) operations.Add(request.operation);
                if (request.operation == "hello" && connection == 0) await Task.Delay(450);
                var response = new ControlResponse { requestId = request.requestId, session = session, ok = true, snapshot = Snapshot(connection == 0 ? 10 : 20) };
                if (request.operation == "command")
                {
                    Interlocked.Increment(ref commandCount); commandId = request.requestId; received = request.command;
                    await Task.Delay(600);
                    response.receipt = new CommandReceipt { commandId = commandId, action = "enter", status = "completed" };
                }
                if (request.operation == "receipt")
                {
                    Interlocked.Increment(ref queryCount);
                    response.snapshot = Snapshot(19);
                    response.receipt = new CommandReceipt { commandId = request.queryCommandId, action = "enter", status = queryCount == 1 ? "completed" : "queued", generation = 19 };
                }
                if (request.operation == "status" && connection == 1) response.snapshot = Snapshot(18);
                await ControlFraming.WriteAsync(pipe, Encode(response), CancellationToken.None);
            }
        }
        catch (IOException) { }
    }
}
// The 250 ms deadline below measures pipe traffic. Build the large snapshot's
// JSON metadata before timing the intentionally delayed acknowledgement.
_ = JsonSerializer.Deserialize<ControlResponse>(Encode(new ControlResponse { snapshot = Snapshot(1) }), json);
_ = JsonSerializer.Deserialize<ControlRequest>(Encode(new ControlRequest { operation = "hello" }), json);
var server = Serve();
await serverReady.Task;
using (var client = new ControlClient(Encode, s => JsonSerializer.Deserialize<ControlResponse>(s, json), pipeName, 250,
    initialHandshakeTimeoutMs: 1500))
{
    client.Connect(); await Until(() => client.View.State == "connected");
    Check(client.View.Diagnostic == null, "a slow initial hello can finish beyond the command deadline");
    Check(client.View.Can("enter") && !client.View.Can("start"), "capabilities determine enabled commands");
    var exposed = client.View.Snapshot; exposed.generation = -999; exposed.capabilities[0] = "command.start";
    exposed.diagnostic.code = "changed";
    Check(client.View.Snapshot.practiceFramework == "soil" && client.View.Snapshot.diagnostic.code == PracticeFault.Music.Code,
        "framework identity and independent diagnostic copy survive desktop polling");
    Check(client.View.Snapshot.generation == 10 && client.View.Can("enter") && !client.View.Can("start"), "view mutation cannot alter authoritative generation or capabilities");
    Check(client.Submit(new ControlCommand { action = "start" }) == null, "unsupported command never submitted");
    Check(client.View.Can("createRoom") && client.Submit(new ControlCommand { action = "createRoom",
        roomOptions = new RoomOptions { portMapping = new RoomPortMapping { mode = RoomPortMapping.Upnp, publicPort = 7890 } } }) == null,
        "Legacy hosting capability cannot authorize automatic port mapping");
    Check(client.Submit(new ControlCommand { action = "createRoom", roomOptions = new RoomOptions { address = RoomOptions.BuiltInRelay } }) == null &&
        client.Submit(new ControlCommand { action = "joinRoom", roomOptions = new RoomOptions { invite = " ABCD23 " } }) == null,
        "Short invitations require an updated room plugin");
    Check(client.Submit(new ControlCommand { action = "createRoom", roomOptions = new RoomOptions { address = "lan/26.7.8.9", port = 38646 } }) == null &&
        client.Submit(new ControlCommand { action = "joinRoom", roomOptions = new RoomOptions { invite = "  mql1-example" } }) == null,
        "LAN invitations require a compatible plugin");
    Check(client.Submit(new ControlCommand { action = "createRoom", roomOptions = new RoomOptions { address = "lan/127.0.0.1" } }) == null &&
        client.Submit(new ControlCommand { action = "joinRoom", roomOptions = new RoomOptions { invite = roomKey } }) == null,
        "Legacy plugins cannot host with port zero or join with a new room key");
    Check(client.Submit(new ControlCommand { action = "createRoom", roomOptions = new RoomOptions { address = "fd42::5", port = 38646 } }) == null &&
        client.Submit(new ControlCommand { action = "joinRoom", roomOptions = new RoomOptions { invite = "  mq6-example" } }) == null,
        "IPv6 hosting and joining require the advertised IPv6 capability");
    var display = client.View.Snapshot;
    display.actHits.jobs[3] = 0;
    display.actHits.hits[0].amount = 0;
    Check(client.View.Snapshot.actHits.jobs[3] == 28 && client.View.Snapshot.actHits.hits[0].amount == 123,
        "ACT jobs and individual healing settlements are independent across desktop reads");
    display.lastRun.rows[0].damage = 0;
    Check(client.View.Snapshot.briefingEnabled && client.View.Snapshot.lastRun.rows.Single().damage == 5000000000L, "last-run rows are independent across desktop reads");
    display.teaching.x = -90; display.duties[0].phases[0].strategy = "changed";
    Check(client.View.Snapshot.teaching.x == 6 && client.View.Snapshot.duties[0].phases[0].strategy == "sample", "teaching frame and phase strategy survive independent desktop reads");
    var caller = new ControlCommand { action = "enter", dutyId = "dsr", phaseId = "p1", strategy = "sample", runtimeId = "caller-stale", expectedGeneration = -1 };
    var id = client.Submit(caller); caller.dutyId = "mutated";
    await Until(() => client.View.State == "error");
    Check(client.View.Diagnostic?.code == PracticeFault.PipeTimeout.Code, "the longer startup allowance does not hide a command timeout");
    Check(client.View.TimeoutStage == ControlTimeoutStage.Command, "the diagnostic identifies a missing command acknowledgement");
    Check(client.View.Receipts.Single().status == "unknown", "lost acknowledgement becomes unknown instead of failed or completed");
    Check(client.View.Message.Contains(PracticeFault.Unconfirmed.Code) && client.View.Message.Contains("不会重复执行"),
        "uncertain delivery has its own code and preserves the no-retry warning");
    Check(commandCount == 1, "timeout does not retransmit command");
    Check(received.runtimeId == "runtime-A" && received.expectedGeneration == 10, "command uses latest authoritative runtime and generation");
    Check(received.strategy == "sample", "selected strategy survives command copy and framing");
    Check(received.dutyId == "dsr", "caller mutation cannot alter queued command");
    Check(commandId == id && Guid.TryParse(id, out _), "unique request GUID is the command identity");
    await Task.Delay(650);
    client.Connect(); await Until(() => client.View.State == "connected" && client.View.Receipts.Single().status == "completed");
    Check(queryCount == 1 && commandCount == 1, "reconnect queries receipt without resubmitting command");
    Check(client.View.TimeoutStage == ControlTimeoutStage.None, "reconnect clears the previous timeout stage");
    Check(client.View.Snapshot.generation == 20, "late lower-generation receipt snapshot cannot rewind runtime state");
    client.QueryReceipt(id); await Until(() => queryCount == 2); await Task.Delay(80);
    Check(client.View.Receipts.Single().status == "completed", "late queued receipt cannot regress terminal completion");
    Check(client.View.Snapshot.generation == 20, "late polling status cannot rewind runtime state");
    client.Disconnect(); await server;
    lock (operations) Check(!operations.Contains("leave") && !operations.Contains("clear") && operations.Count(o => o == "command") == 1, "disconnect closes transport without stopping native simulation");
}
{
    var copyPipe="Moniqi.Control.Test."+Guid.NewGuid().ToString("N");
    using var listener=new NamedPipeServerStream(copyPipe,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous);
    var wire=new List<ControlCommand>();
    var rich=new RuntimeSnapshot { runtimeId="copy-test", generation=1, state="ready",dutyId="fru",playerRoleOverride=6,dutyComplete=true,
        playerAiEnabled=true,playerAiStatus="automatic input active",aiBonuses=new() { damagePercent=2,healingPercent=15 },
        capabilities=new[]{"command.setPlayerRole","command.setPracticeJob","command.setNpc","npc.preset","command.setPlayerAi","command.setAiBonuses","command.start",ControlContract.DragonsongTargetsFeature,
            "command.createRoom", "command.joinRoom", ControlContract.RoomPortMappingFeature, ControlContract.RoomIPv6Feature, ControlContract.RoomRelayFeature, ControlContract.RoomLanFeature, ControlContract.RoomKeyFeature},
        room=new RoomSnapshot{state="idle",mappingDetail="Gateway status"},
        practiceJob=new PracticeJobSnapshot{selectedJob=28,effectiveJob=28,effectiveLevel=90,originalJob=24,originalLevel=100,state="active",reason="reference",restorationPending=true,supportedJobs=new[]{new PracticeJobOption{jobId=28,name="SCH",level=90,available=true},new PracticeJobOption{jobId=20,name="MNK100",level=100,available=true},new PracticeJobOption{jobId=22,name="Unreviewed100",level=100,available=true},new PracticeJobOption{jobId=24,name="WHM Eden",level=100,available=true}}},
        npcPresets=new[]{new NpcPresetInfo{id="pld-af1",name="Paladin",classJob=19,roleFamily="tank",appearance="AF1",selectedRoles=new[]{0,1}}},
        actors=new[]{new ActorSnapshot{id="player",role=6}},
        calibration=new CalibrationSnapshot{state="armed",armId="sample",samples=3,skipped=2,reason="waiting",evidenceDirectory="evidence"},
        limitBreak=new LimitBreakSnapshot{currentUnits=10220,barUnits=10000,barCount=3,filledBars=1,generationEnabled=true,sourceKind="reference",scope="reference"},
        combat=new CombatSnapshot{state="ready",profileScope="current",mainStat=2769,weaponDamage=122,reason="verified",
            level=90,criticalHit=2420,directHit=1400,determination=1800,tenacity=400,skillSpeed=400,spellSpeed=800,
            numericProfile="cn-2026.10.06-hit90-v1",healingProfile="cn-2026.10.06-healing90-v1",attributeCapture="matched",settledDirectHits=9,settledDirectHeals=3,
            periodicProfile="cn-2026.10.06-periodic90-v1",settledPeriodicDamage=6,settledPeriodicHealing=4,
            autoProfile="cn-2026.10.06-auto90-v1",settledAutoHits=8,
            petProfile="cn-2026.10.06-pet90-v1",settledPetHits=7,
            jobBridgeScope="source-owned",
            jobModels=new[]{new JobModelSnapshot{entityId=42,classJob=37,name="Gunbreaker",job="GNB",localPlayer=false,faulted=false,time=15,appliedEvents=7,cancelledTargets=1,deferredAutoAttacks=2,resources="POWDER_GAUGE=2",cooldowns="cd_GNASHING_FANG=10"}},
            events=new[]{new CombatEventSnapshot{executionId="hit",actionId=190,nominalAmount=10423,appliedDelta=20,healthBefore=80,healthAfter=100,shieldAbsorbed=40,shieldRemaining=60,calibration="sample",reason="cap",
                formulaRevision="healing90-v1",sourceEntityId=42,targetEntityId=43,hasNumericEvidence=true,critical=true,direct=false,
                sourceTime=1.25,snapshotTime=2.5,applicationTime=3.1,calculation=new[]{new CombatCalculationStep{name="variance",value=1.02},new CombatCalculationStep{name="effectivePotency",value=450}}}}}};
    var host=Task.Run(async()=>{
        await listener.WaitForConnectionAsync();
        try { while(listener.IsConnected) {
            var req=JsonSerializer.Deserialize<ControlRequest>(await ControlFraming.ReadAsync(listener,CancellationToken.None),json);
            var reply=new ControlResponse{ok=true,session="copy-session",requestId=req.requestId,snapshot=rich};
            if(req.operation=="command") {lock(wire)wire.Add(req.command);reply.receipt=new CommandReceipt{commandId=req.requestId,action=req.command.action,status="completed"};}
            await ControlFraming.WriteAsync(listener,Encode(reply),CancellationToken.None);
        }}catch(IOException){}
    });
    using var client=new ControlClient(Encode,s=>JsonSerializer.Deserialize<ControlResponse>(s,json),copyPipe,1000);
    client.Connect();await Until(()=>client.View.State=="connected");
    var view=client.View.Snapshot;
    view.room.mappingDetail = "mutated";
    Check(client.View.Snapshot.room.mappingDetail == "Gateway status", "Gateway status survives framing and independent UI reads");
    var edited = client.View.Snapshot.aiBonuses;
    edited.damagePercent = 0;
    edited.healingPercent = 41;
    edited.healingPriority = 4;
    edited.autoStop = edited.muteVoices = true;
    edited.model = 2;
    Check(client.View.Snapshot.aiBonuses is { damagePercent: 2, healingPercent: 15 }, "AI bonus drafts do not mutate the active party");
    var bonusId = client.Submit(new ControlCommand { action = "setAiBonuses", dutyId = "fru", aiBonuses = edited });
    edited.damagePercent = 90;
    await Until(() => client.View.Receipts.Any(r => r.commandId == bonusId && r.status == "completed"));
    lock (wire)
    {
        Check(wire.Single() is { action: "setAiBonuses", dutyId: "fru", aiBonuses: { damagePercent: 0, healingPercent: 41,
            healingPriority: 4, model: 2, autoStop: true, muteVoices: true }, partyJobs: null },
            "AI bonuses are copied independently and explicit zero survives the pipe");
        wire.Clear();
    }
    var create = new ControlCommand { action = "createRoom", roomOptions = new RoomOptions { address = "192.168.5.70", port = 38646,
        portMapping = new RoomPortMapping { mode = RoomPortMapping.Upnp, publicPort = 41012 } } };
    Check(client.Submit(new ControlCommand { action = "joinRoom", roomOptions = create.roomOptions }) == null,
        "Only the host creation command can request a port mapping");
    Check(client.Submit(new ControlCommand { action = "createRoom", roomOptions = new RoomOptions { address = "fd42::5",
        port = 38646, portMapping = create.roomOptions.portMapping } }) == null, "IPv6 never forwards an IPv4 mapping request");
    var createId = client.Submit(create);
    create.roomOptions.portMapping.mode = RoomPortMapping.Manual;
    create.roomOptions.portMapping.publicPort = 9;
    await Until(() => client.View.Receipts.Any(r => r.commandId == createId && r.status == "completed"));
    lock (wire)
    {
        Check(wire.Single().roomOptions is { port: 38646, portMapping: { mode: RoomPortMapping.Upnp, publicPort: 41012 } },
            "Queued port mapping and local TCP port survive caller mutation and framing");
        wire.Clear();
    }
    const string ipv6Invite = "MQ6-FD420000000000000000000000000005-96F6-ABCD23";
    var lanInvite = "MQL1-1A070809-96F6-" + new string('A', 32) + "-" + new string('B', 64);
    Check(lanInvite.Length == RoomOptions.LanInviteLength, "Full LAN ticket length");
    Check(client.Submit(new ControlCommand { action = "createRoom", roomOptions = new RoomOptions { address = "lan/26.7.8.9",
        port = 38646, portMapping = create.roomOptions.portMapping } }) == null, "LAN never opens a gateway mapping");
    Check(client.Submit(new ControlCommand { action = "createRoom", roomOptions = new RoomOptions { address = "lan/127.0.0.1",
        portMapping = create.roomOptions.portMapping } }) == null &&
        client.Submit(new ControlCommand { action = "joinRoom", roomOptions = new RoomOptions { invite = roomKey, port = 1234 } }) == null,
        "Key-based rooms reject mappings and unexpected guest ports");
    foreach (var options in new[] { new RoomOptions { address = "fd42::5", port = 38646 }, new RoomOptions { invite = ipv6Invite },
        new RoomOptions { address = "lan/127.0.0.1" }, new RoomOptions { invite = roomKey },
        new RoomOptions { address = "lan/26.7.8.9", port = 38646 }, new RoomOptions { invite = lanInvite },
        new RoomOptions { address = RoomOptions.BuiltInRelay }, new RoomOptions { invite = "ABCD23" } })
    {
        var action = options.invite == null ? "createRoom" : "joinRoom";
        var ipv6Id = client.Submit(new ControlCommand { action = action, roomOptions = options });
        await Until(() => client.View.Receipts.Any(r => r.commandId == ipv6Id && r.status == "completed"));
        lock (wire)
        {
            var actual = wire.Single().roomOptions;
            Check(actual.portMapping == null && actual.address == options.address && actual.port == options.port &&
                actual.invite == options.invite, $"Room {action} survives the framed wire without a mapping");
            wire.Clear();
        }
    }
    Check(view.playerAiEnabled&&view.playerAiStatus=="automatic input active"&&client.View.Can("setPlayerAi"),"player AI state and capability survive the framed wire and UI copy");
    view.playerAiEnabled=false;view.playerAiStatus="mutated";
    Check(client.View.Snapshot.playerAiEnabled&&client.View.Snapshot.playerAiStatus=="automatic input active","UI mutation cannot change authoritative player AI state");
    var aiCommand=new ControlCommand{action="setPlayerAi",enabled=false};
    var aiId=client.Submit(aiCommand);aiCommand.enabled=true;
    await Until(()=>client.View.Receipts.Any(r=>r.commandId==aiId&&r.status=="completed"));
    lock(wire){Check(wire.Single().action=="setPlayerAi"&&!wire.Single().enabled,"player AI disable preserves its exact enabled value over the framed wire");wire.Clear();}
    var start = new ControlCommand { action = "start", dutyId = "dragonsong", seed = 123, rerollOnRetry = true,
        dragonsongTargets = [new DragonsongTarget { mechanic = "p6.vow", seat = 6, choice = "yes" }] };
    var startId = client.Submit(start);
    start.rerollOnRetry = false;
    start.dragonsongTargets[0].seat = 4;
    start.dragonsongTargets[0] = null;
    await Until(() => client.View.Receipts.Any(r => r.commandId == startId && r.status == "completed"));
    lock (wire)
    {
        Check(wire.Single().rerollOnRetry, "Random retries survive framing and caller mutation");
        Check(wire.Single().dragonsongTargets.Single() is { mechanic: "p6.vow", seat: 6, choice: "yes" },
            "Dragonsong assignments survive framing and caller mutation");
        wire.Clear();
    }
    Check(view.practiceJob.effectiveJob==28&&view.practiceJob.originalLevel==100&&view.practiceJob.restorationPending,"practice job snapshot survives actual wire");
    view.practiceJob.supportedJobs[0].available=false;
    Check(client.View.CanPracticeJob(28)&&!client.View.CanPracticeJob(24),"practice options deep copy and availability gate");
    var practiceCommand=new ControlCommand{action="setPracticeJob",playerJob=28,playerLevel=90};
    var practiceId=client.Submit(practiceCommand);practiceCommand.playerJob=24;
    await Until(()=>client.View.Receipts.Any(r=>r.commandId==practiceId&&r.status=="completed"));
    lock(wire){Check(wire.Single().playerJob==28&&wire.Single().playerLevel==90,"practice job Submit survives framed wire and caller mutation");wire.Clear();}
    Check(client.View.CanPracticeJob(20,100)&&!client.View.CanPracticeJob(20)&&!client.View.CanPracticeJob(22,100),"MNK100 requires its exact advertised level without broadening other jobs");
    Check(client.Submit(new ControlCommand{action="setPracticeJob",playerJob=22,playerLevel=100})==null,"Unreviewed100 selection cannot reach the wire");
    var mnk100Command=new ControlCommand{action="setPracticeJob",playerJob=20,playerLevel=100};
    var mnk100Id=client.Submit(mnk100Command);mnk100Command.playerLevel=90;
    await Until(()=>client.View.Receipts.Any(r=>r.commandId==mnk100Id&&r.status=="completed"));
    lock(wire){Check(wire.Single().playerJob==20&&wire.Single().playerLevel==100,"MNK100 selection preserves exact level over framed wire and caller mutation");wire.Clear();}
    var edenId = client.Submit(new ControlCommand { action="setPracticeJob", dutyId="fru", playerJob=24, playerLevel=100 });
    await Until(() => client.View.Receipts.Any(r => r.commandId == edenId && r.status == "completed"));
    lock(wire){Check(wire.Single().playerJob==24 && wire.Single().playerLevel==100 && wire.Single().dutyId=="fru","Eden equipped job survives framed wire");wire.Clear();}
    var otherDuty = client.View;
    otherDuty.Snapshot.dutyId = "dragonsong";
    Check(!otherDuty.CanPracticeJob(24,100), "Eden equipped choice is exclusive to Eden");
    Check(view.limitBreak.currentUnits==10220 && view.limitBreak.IsValid(),"wire retains reference LB units and scope");
    view.limitBreak.currentUnits=30000;
    Check(client.View.Snapshot.limitBreak.currentUnits==10220,"LB snapshot deep copy cannot mutate wire state");
    Check(view.playerRoleOverride==6&&view.dutyComplete&&view.actors[0].role==6&&view.npcPresets[0].selectedRoles.SequenceEqual(new[]{0,1}),"wire snapshot retains player seat and NPC presets");
    Check(view.calibration.samples==3&&view.calibration.evidenceDirectory=="evidence"&&view.combat.mainStat==2769&&view.combat.events[0].appliedDelta==20,"wire snapshot retains calibration and combat result data");
    Check(view.combat.events[0].shieldAbsorbed==40&&view.combat.events[0].shieldRemaining==60,"wire snapshot retains exact shield consumption and remaining HP");
    Check(view.combat.level==90&&view.combat.criticalHit==2420&&view.combat.directHit==1400&&view.combat.spellSpeed==800&&view.combat.settledDirectHits==9&&view.combat.settledDirectHeals==3&&view.combat.numericProfile==rich.combat.numericProfile&&view.combat.healingProfile==rich.combat.healingProfile&&view.combat.attributeCapture=="matched","wire retains actual attributes and independently versioned settlement profiles");
    Check(view.combat.periodicProfile==rich.combat.periodicProfile&&view.combat.settledPeriodicDamage==6&&view.combat.settledPeriodicHealing==4,"wire retains periodic version and damage/healing counts");
    Check(view.combat.autoProfile==rich.combat.autoProfile&&view.combat.settledAutoHits==8,"wire retains auto version and independent count");
    Check(view.combat.petProfile==rich.combat.petProfile&&view.combat.settledPetHits==7,"wire retains pet version and independent count");
    var hit=view.combat.events[0];
    Check(hit.hasNumericEvidence&&hit.critical&&!hit.direct&&hit.sourceEntityId==42&&hit.targetEntityId==43&&hit.sourceTime==1.25&&hit.snapshotTime==2.5&&hit.applicationTime==3.1&&hit.calculation[0].value==1.02,"wire retains per-hit outcomes, snapshot timing and calculation steps");
    hit.calculation[0].value=99;hit.calculation[1].name="mutated";
    Check(client.View.Snapshot.combat.events[0].calculation[0].value==1.02&&client.View.Snapshot.combat.events[0].calculation[1].name=="effectivePotency","calculation steps are deeply copied across UI snapshots");
      Check(view.combat.jobBridgeScope=="source-owned"&&view.combat.jobModels[0].classJob==37&&view.combat.jobModels[0].appliedEvents==7&&view.combat.jobModels[0].resources=="POWDER_GAUGE=2"&&view.combat.jobModels[0].cooldowns=="cd_GNASHING_FANG=10","wire retains source job identity, resources, cooldowns and event counters");
      view.combat.jobModels[0].resources="mutated";view.combat.jobModels[0].faulted=true;
      Check(client.View.Snapshot.combat.jobModels[0].resources=="POWDER_GAUGE=2"&&!client.View.Snapshot.combat.jobModels[0].faulted,"source job rows are deeply copied");
    view.npcPresets[0].selectedRoles[0]=7;view.combat.events[0].appliedDelta=999;view.calibration.samples=999;
    Check(client.View.Snapshot.npcPresets[0].selectedRoles[0]==0&&client.View.Snapshot.combat.events[0].appliedDelta==20&&client.View.Snapshot.calibration.samples==3,"nested view changes cannot mutate stored wire snapshot");
    var id=client.Submit(new ControlCommand{action="setPlayerRole",role=5});
    await Until(()=>client.View.Receipts.Any(r=>r.commandId==id&&r.status=="completed"));
    var command=new ControlCommand{action="setNpc",npc=new NpcSettings{operation="preset",role=0,presetId="pld-af1",classJob=19}};
    var second=client.Submit(command);command.npc.role=7;command.npc.presetId="mutated";
    await Until(()=>client.View.Receipts.Any(r=>r.commandId==second&&r.status=="completed"));
    lock(wire)Check(wire.Count==2&&wire[0].role==5&&wire[1].npc.role==0&&wire[1].npc.presetId=="pld-af1"&&wire[1].npc.classJob==19,"actual framed commands retain selected player and NPC seat/preset despite caller mutation");
    client.Disconnect();await host;
}
foreach (var badField in new[] { "session", "requestId", "protocol", "limitBreak" })
{
    var badPipe = "Moniqi.Control.Test." + Guid.NewGuid().ToString("N");
    using var listener = new NamedPipeServerStream(badPipe, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
    var host = Task.Run(async () =>
    {
        await listener.WaitForConnectionAsync();
        for (var step = 0; step < 2; step++)
        {
            var req = JsonSerializer.Deserialize<ControlRequest>(await ControlFraming.ReadAsync(listener, CancellationToken.None), json);
            var reply = new ControlResponse { ok = true, session = "valid-session", requestId = req.requestId, snapshot = Snapshot(10) };
            if (step == 1) { if (badField == "session") reply.session = "stale-session"; if (badField == "requestId") reply.requestId = "wrong-request"; if (badField == "protocol") reply.protocol = 1; if (badField == "limitBreak") reply.snapshot.limitBreak = new LimitBreakSnapshot { barUnits=10000, barCount=3, currentUnits=1, filledBars=3 }; }
            await ControlFraming.WriteAsync(listener, Encode(reply), CancellationToken.None);
        }
    });
    using var testClient = new ControlClient(Encode, s => JsonSerializer.Deserialize<ControlResponse>(s, json), badPipe, 500);
    testClient.Connect(); await Until(() => testClient.View.State == "error"); await host;
    Check(testClient.View.Snapshot == null, "mismatched " + badField + " invalidates connection without accepting state");
    Check(testClient.View.Diagnostic?.code == PracticeFault.Protocol.Code, "invalid " + badField + " is a protocol fault");
}
await FramingChecks.Run(Check);
Check(JsonSerializer.Deserialize<RuntimeSnapshot>("{}",json).limitBreak==null,"missing LB field remains backward compatible");
Check(JsonSerializer.Deserialize<RuntimeSnapshot>("{\"limitBreak\":null}",json).limitBreak==null,"explicit null LB field remains backward compatible");
var validLb=new LimitBreakSnapshot{barUnits=10000,barCount=3,currentUnits=30000,filledBars=3,sourceKind="reference",generationEnabled=true};
Check(validLb.IsValid(),"full LB boundary accepted");
foreach(var invalid in new[]{validLb.Copy(),validLb.Copy(),validLb.Copy(),validLb.Copy(),validLb.Copy()}.Select((value,index)=>{if(index==0)value.currentUnits=30001;else if(index==1)value.currentUnits=-1;else if(index==2)value.barUnits=0;else if(index==3)value.filledBars=2;else value.sourceKind="server";return value;}))
    Check(!invalid.IsValid(),"invalid LB range consistency or source rejected");
Check(GameConnectionDiagnostics.Evaluate(0,0,false,false).Code == "game-missing", "absent game gets startup instructions");
Check(GameConnectionDiagnostics.Evaluate(2,0,false,false).Code == "multiple-games", "multiple games cannot trigger ambiguous framework loading");
var denied = GameConnectionDiagnostics.Evaluate(1,42,false,false);
Check(denied.CanElevate && !denied.CanLoadFramework && denied.Code == "inspection-denied", "denied inspection does not claim missing framework or permit blind injection");
var missingFramework = GameConnectionDiagnostics.Evaluate(1,42,true,false);
Check(missingFramework.CanLoadFramework && missingFramework.ProcessId == 42, "verified absent framework offers existing loader for exact process");
Check(!GameConnectionDiagnostics.Evaluate(1,42,true,true).CanLoadFramework, "loaded framework is not offered duplicate injection");
using (var absent = new ControlClient(Encode, s => JsonSerializer.Deserialize<ControlResponse>(s, json), "Moniqi.Absent."+Guid.NewGuid().ToString("N"), 100))
{
    absent.Connect(); await Until(() => absent.View.State == "error");
    Check(absent.View.Diagnostic?.code == PracticeFault.PipeTimeout.Code, "unanswered control pipe has a timeout diagnosis");
    Check(absent.View.TimeoutStage == ControlTimeoutStage.Connect, "a missing endpoint is distinct from a slow handshake");
    Check(!absent.View.Message.Contains("结果尚未确认") && absent.View.Receipts.Length == 0, "initial connection timeout does not invent an uncertain command");
}
{
    var name = "Moniqi.SlowHello." + Guid.NewGuid().ToString("N");
    using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
    using var slow = new ControlClient(Encode, s => JsonSerializer.Deserialize<ControlResponse>(s, json), name, 500, initialHandshakeTimeoutMs: 250);
    slow.Connect();
    using var deadline = new CancellationTokenSource(3000);
    await pipe.WaitForConnectionAsync(deadline.Token);
    await ControlFraming.ReadAsync(pipe, deadline.Token);
    await Until(() => slow.View.State == "error");
    Check(slow.View.Diagnostic?.code == PracticeFault.PipeTimeout.Code && slow.View.TimeoutStage == ControlTimeoutStage.Hello,
        "an unanswered hello is reported as a handshake timeout");
}
{
    var sharedPipe = "Moniqi.Control.Test." + Guid.NewGuid().ToString("N");
    using var stop = new CancellationTokenSource();
    var commandIds = new System.Collections.Concurrent.ConcurrentQueue<string>();
    var sessionCount = 0;
    var dropOneHello = 1;
    var advancedSent = 0;
    var restart = 0;
    var staleQueries = 0;
    var restartOnCommand = 0;
    async Task ServeShared()
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                using var pipe = new NamedPipeServerStream(sharedPipe, PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                await pipe.WaitForConnectionAsync(stop.Token);
                var session = Guid.NewGuid().ToString("D");
                var handshake = false;
                try
                {
                    while (pipe.IsConnected)
                    {
                        var request = JsonSerializer.Deserialize<ControlRequest>(await ControlFraming.ReadAsync(pipe, stop.Token), json);
                        var snapshot = Snapshot(10);
                        snapshot.capabilities = new[] { "command.enter", "command.setAiPresentation", ControlContract.BriefingFeature,
                            ControlContract.LastRunFeature, ControlContract.AiSettingsFeature };
                        if (request.operation == "command" && request.command.action == "setAiPresentation" &&
                            request.queryCommandId == ControlContract.AiSettingsFeature && request.command.aiBonuses is { muteVoices: true, model: 2 })
                            Interlocked.Increment(ref advancedSent);
                        if (request.operation != "status" || !request.queryCommandId.Split('+').Contains(ControlContract.LastRunFeature)) snapshot.lastRun = null;
                        if (Volatile.Read(ref restart) == 1)
                        {
                            snapshot.runtimeId = "runtime-B";
                            snapshot.pluginVersion = "1.1.0.0";
                            snapshot.pluginBuildId = "replacement";
                            snapshot.generation = 1;
                            snapshot.capabilities = new[] { "command.leave" };
                            snapshot.lastRun = null;
                            if (request.operation == "receipt") Interlocked.Increment(ref staleQueries);
                        }
                        var response = new ControlResponse { requestId = request.requestId, session = session, ok = true, snapshot = snapshot };
                        if (request.operation == "hello")
                        {
                            if (Interlocked.Exchange(ref dropOneHello, 0) == 1) break;
                            handshake = true;
                            Interlocked.Increment(ref sessionCount);
                        }
                        else
                        {
                            if (!handshake || request.session != session) throw new InvalidDataException("Wrong pipe session");
                            if (request.operation == "command")
                            {
                                commandIds.Enqueue(request.requestId);
                                if (Interlocked.Exchange(ref restartOnCommand, 0) == 1) Interlocked.Exchange(ref restart, 1);
                            }
                            var commandId = request.operation == "command" ? request.requestId : request.queryCommandId;
                            response.receipt = new CommandReceipt { commandId = commandId, action = "enter",
                                status = request.operation == "command" ? "queued" : "completed", generation = 10 };
                        }
                        await ControlFraming.WriteAsync(pipe, Encode(response), stop.Token);
                    }
                }
                catch (IOException) { }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
    }
    var serving = ServeShared();
    try
    {
        using var desktop = new ControlClient(Encode, s => JsonSerializer.Deserialize<ControlResponse>(s, json), sharedPipe, 1800, true);
        using var meter = new ControlClient(Encode, s => JsonSerializer.Deserialize<ControlResponse>(s, json), sharedPipe, 1800, true);
        desktop.Connect(); meter.Connect();
        await Until(() => desktop.View.StatusResponses >= 2 && meter.View.StatusResponses >= 2);
        Check(sessionCount >= 4, "two clients recover a lost handshake and both continue refreshing on a single listener");
        Check(desktop.View.Snapshot.lastRun?.rows.Single().damage == 5000000000L, "shared polls negotiate last-run data after each hello");
        var id = desktop.Submit(new ControlCommand { action = "enter" });
        await Until(() => desktop.View.Receipts.Any(r => r.commandId == id && r.status == "completed"));
        Check(commandIds.SequenceEqual(new[] { id }), "a shared-pipe command is sent once and its receipt survives a new handshake");
        var personal = desktop.Submit(new ControlCommand { action = "setAiPresentation",
            aiBonuses = new() { damagePercent = 0, healingPercent = 0, model = 2, muteVoices = true } });
        await Until(() => desktop.View.Receipts.Any(r => r.commandId == personal && r.status == "completed"));
        Check(advancedSent == 1, "an AI appearance command carries its version across a new handshake");
        Interlocked.Exchange(ref restartOnCommand, 1);
        var interrupted = desktop.Submit(new ControlCommand { action = "enter" });
        await Until(() => desktop.View.Snapshot?.runtimeId == "runtime-B" && meter.View.Snapshot?.runtimeId == "runtime-B" &&
            desktop.View.StatusResponses >= 2 && meter.View.StatusResponses >= 2);
        Check(desktop.View.State == "connected" && desktop.View.Snapshot is { generation: 1, pluginBuildId: "replacement", lastRun: null }
            && desktop.View.Can("leave") && !desktop.View.Can("enter"), "a replacement plugin starts with its own generation, report and command set");
        Check(!desktop.View.CommandPending && desktop.View.Receipts.Single(r => r.commandId == interrupted).status == "unknown" &&
            commandIds.SequenceEqual(new[] { id, personal, interrupted }) && staleQueries == 0,
            "a replaced runtime gets neither an old command nor a query for its receipt");
    }
    finally { stop.Cancel(); await serving; }
}
File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "control-client-test-report.json"), Encode(new { Passed = checks.Count, Checks = checks, Scope = "Real local named pipe with simulated server; no FF14 process" }));
Console.WriteLine("RESULT " + checks.Count + " passed");

