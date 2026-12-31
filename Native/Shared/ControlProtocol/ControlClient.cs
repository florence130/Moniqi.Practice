using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Moniqi.Control.Protocol;

namespace Moniqi.Control.Transport
{
    public sealed partial class ControlClient : IDisposable
    {
        sealed class PipeOwnerException : IOException { }
        sealed class Connection
        {
            public readonly CancellationTokenSource Stop = new CancellationTokenSource();
            public NamedPipeClientStream Pipe;
            public string Session, Runtime;
            public ControlRequest Pending;
            public string InFlight;
            public bool HandshakeCompleted;
            public LastRunSnapshot CachedReport;
            public ControlTimeoutStage Stage;
        }
        readonly object gate = new object();
        readonly Func<ControlRequest, string> serialize;
        readonly Func<string, ControlResponse> deserialize;
        readonly string pipeName;
        readonly Func<NamedPipeClientStream, bool> verifyServer;
        readonly int timeoutMs, initialHandshakeTimeoutMs;
        readonly bool sharePipeBetweenPolls;
        readonly List<CommandReceipt> receipts = new List<CommandReceipt>();
        readonly Dictionary<string, string> commandRuntimes = new Dictionary<string, string>();
        Connection current;
        RuntimeSnapshot snapshot;
        DiagnosticSnapshot diagnostic;
        ControlTimeoutStage timeoutStage;
        string state = "disconnected", message = "尚未连接客户端";
        string queryId;
        bool disposed;
        int statusResponses;

        public ControlClient(Func<ControlRequest, string> serializer, Func<string, ControlResponse> deserializer,
            string localPipeName = ControlContract.PipeName, int exchangeTimeoutMs = 2500, bool sharePipeBetweenPolls = false,
            Func<NamedPipeClientStream, bool> verifyServer = null, int? initialHandshakeTimeoutMs = null)
        {
            serialize = serializer; deserialize = deserializer; pipeName = localPipeName; timeoutMs = exchangeTimeoutMs;
            this.initialHandshakeTimeoutMs = initialHandshakeTimeoutMs ?? exchangeTimeoutMs;
            this.verifyServer = verifyServer;
            this.sharePipeBetweenPolls = sharePipeBetweenPolls;
        }
        public ControlClientView View
        {
            get { lock (gate) return new ControlClientView { State = state, Message = message, Diagnostic = diagnostic?.Copy(), TimeoutStage = timeoutStage, StatusResponses = statusResponses, Snapshot = CopySnapshot(snapshot),
                Receipts = receipts.Select(Copy).ToArray(), CommandPending = current != null && (current.Pending != null || current.InFlight != null || receipts.Any(r => r.status == "queued" || r.status == "executing")) }; }
        }
        static CommandReceipt Copy(CommandReceipt r) => new CommandReceipt { commandId = r.commandId, action = r.action, status = r.status, message = r.message, generation = r.generation };
        static RuntimeSnapshot CopySnapshot(RuntimeSnapshot s)
        {
            if (s == null) return null;
            return new RuntimeSnapshot { runtimeId = s.runtimeId, generation = s.generation, pluginVersion = s.pluginVersion, pluginBuildId = s.pluginBuildId,
                practiceFramework = s.practiceFramework, diagnostic = s.diagnostic?.Copy(),
                loggedIn = s.loggedIn, busy = s.busy, state = s.state, blockReason = s.blockReason, dutyComplete = s.dutyComplete,
                calibration = s.calibration == null ? null : new CalibrationSnapshot { state = s.calibration.state, armId = s.calibration.armId,
                    samples = s.calibration.samples, skipped = s.calibration.skipped, reason = s.calibration.reason, evidenceDirectory = s.calibration.evidenceDirectory },
                practiceJob = s.practiceJob == null ? new PracticeJobSnapshot() : new PracticeJobSnapshot {
                    selectedJob=s.practiceJob.selectedJob,effectiveJob=s.practiceJob.effectiveJob,effectiveLevel=s.practiceJob.effectiveLevel,
                    originalJob=s.practiceJob.originalJob,originalLevel=s.practiceJob.originalLevel,state=s.practiceJob.state,reason=s.practiceJob.reason,
                    restorationPending=s.practiceJob.restorationPending,supportedJobs=(s.practiceJob.supportedJobs??new PracticeJobOption[0]).Where(p=>p!=null).Select(p=>new PracticeJobOption{jobId=p.jobId,name=p.name,level=p.level,available=p.available,reason=p.reason}).ToArray()},
                limitBreak = s.limitBreak?.Copy(), damageMeter = s.damageMeter?.Copy(), actHits = s.actHits?.Copy(),
                aiBonuses = s.aiBonuses?.Copy(), dancePartnerSeat = s.dancePartnerSeat, partySetup = s.partySetup?.Select(seat => new PracticePartySeat {
                    job = seat.job, player = seat.player, choices = seat.choices?.ToArray() }).ToArray(),
                room = s.room?.Copy(), playerAlias = s.playerAlias, jobOutfit = s.jobOutfit, outfitStatus = s.outfitStatus,
                combat = s.combat == null ? null : new CombatSnapshot { state = s.combat.state, profileScope = s.combat.profileScope,
                    reason = s.combat.reason, mainStat = s.combat.mainStat, weaponDamage = s.combat.weaponDamage,
                    level=s.combat.level,criticalHit=s.combat.criticalHit,directHit=s.combat.directHit,determination=s.combat.determination,
                    tenacity=s.combat.tenacity,skillSpeed=s.combat.skillSpeed,spellSpeed=s.combat.spellSpeed,
                    numericProfile=s.combat.numericProfile,healingProfile=s.combat.healingProfile,attributeCapture=s.combat.attributeCapture,
                    settledDirectHits=s.combat.settledDirectHits,settledDirectHeals=s.combat.settledDirectHeals,
                    periodicProfile=s.combat.periodicProfile,settledPeriodicDamage=s.combat.settledPeriodicDamage,settledPeriodicHealing=s.combat.settledPeriodicHealing,
                    autoProfile=s.combat.autoProfile,settledAutoHits=s.combat.settledAutoHits,
                    petProfile=s.combat.petProfile,settledPetHits=s.combat.settledPetHits,
                    jobBridgeScope = s.combat.jobBridgeScope,
                    jobModels = (s.combat.jobModels ?? new JobModelSnapshot[0]).Where(m => m != null).Select(m => new JobModelSnapshot {
                        entityId=m.entityId,classJob=m.classJob,name=m.name,job=m.job,localPlayer=m.localPlayer,faulted=m.faulted,
                        failure=m.failure,time=m.time,appliedEvents=m.appliedEvents,cancelledTargets=m.cancelledTargets,
                        deferredAutoAttacks=m.deferredAutoAttacks,resources=m.resources,cooldowns=m.cooldowns }).ToArray(),
                    events = (s.combat.events ?? new CombatEventSnapshot[0]).Where(e => e != null).Select(e => new CombatEventSnapshot {
                        executionId = e.executionId, actionId = e.actionId, action = e.action, source = e.source, target = e.target, state = e.state,
                        nominalAmount = e.nominalAmount, appliedDelta = e.appliedDelta, healthBefore = e.healthBefore, healthAfter = e.healthAfter,
                        shieldAbsorbed = e.shieldAbsorbed, shieldRemaining = e.shieldRemaining,
                        formulaRevision=e.formulaRevision,sourceEntityId=e.sourceEntityId,targetEntityId=e.targetEntityId,
                        hasNumericEvidence=e.hasNumericEvidence,critical=e.critical,direct=e.direct,
                        sourceTime=e.sourceTime,snapshotTime=e.snapshotTime,applicationTime=e.applicationTime,
                        calculation=(e.calculation??new CombatCalculationStep[0]).Where(v=>v!=null).Select(v=>new CombatCalculationStep{name=v.name,value=v.value}).ToArray(),
                        calibration = e.calibration, reason = e.reason }).ToArray() },
                dutyId = s.dutyId, phaseId = s.phaseId, elapsed = s.elapsed, invincible = s.invincible, speed = s.speed, playerRoleOverride = s.playerRoleOverride,
                raidboss = s.raidboss?.Copy(), cues = s.cues?.Copy(), teaching = s.teaching?.Copy(), teachingEnabled = s.teachingEnabled,
                playerAiEnabled = s.playerAiEnabled, playerAiStatus = s.playerAiStatus, casterMobileCast = s.casterMobileCast,
                automaticMarks = s.automaticMarks,
                briefingEnabled = s.briefingEnabled, lastRun = s.lastRun?.Copy(), practiceOptions = s.practiceOptions?.Copy(),
                capabilities = (s.capabilities ?? new string[0]).ToArray(), issues = (s.issues ?? new string[0]).ToArray(),
                npcPresets = (s.npcPresets ?? new NpcPresetInfo[0]).Where(p => p != null).Select(p => new NpcPresetInfo {
                    id = p.id, name = p.name, classJob = p.classJob, roleFamily = p.roleFamily, appearance = p.appearance,
                    selectedRoles = (p.selectedRoles ?? new int[0]).ToArray() }).ToArray(),
                duties = (s.duties ?? new DutyInfo[0]).Where(d => d != null).Select(d => new DutyInfo {
                    id = d.id, name = d.name, available = d.available, validation = d.validation,
                    phases = (d.phases ?? new PhaseInfo[0]).Where(p => p != null).Select(p => new PhaseInfo {
                        id = p.id, name = p.name, available = p.available, strategy = p.strategy, validation = p.validation,
                        resumePhaseId = p.resumePhaseId }).ToArray() }).ToArray(),
                actors = (s.actors ?? new ActorSnapshot[0]).Where(a => a != null).Select(a => new ActorSnapshot {
                    id = a.id, name = a.name, kind = a.kind, classJob = a.classJob, role = a.role, x = a.x, y = a.y, z = a.z,
                    rotation = a.rotation, hp = a.hp, maxHp = a.maxHp, alive = a.alive, castActionId = a.castActionId, aiEnabled = a.aiEnabled,
                    shieldHp = a.shieldHp, shieldPercent = a.shieldPercent, targetSignMask = a.targetSignMask,
                    statusIds = a.statusIds?.ToArray() }).ToArray() };
        }
        static bool Terminal(string status) => status == "completed" || status == "rejected" || status == "failed";

        public void Connect()
        {
            lock (gate)
            {
                if (disposed || current != null) return;
                var connection = current = new Connection();
                state = "connecting"; message = "正在连接 FF14 客户端…"; snapshot = null; diagnostic = null; statusResponses = 0;
                timeoutStage = ControlTimeoutStage.None;
                Task.Run(() => Run(connection));
            }
        }
        public string Submit(ControlCommand command)
        {
            lock (gate)
            {
                var view = View;
                if (command == null || !view.Can(command.action) || (command.action == "setPracticeJob" && !view.CanPracticeJob(command.playerJob,command.playerLevel)) || (command.action == "setNpc" && (command.npc == null || !view.CanNpc(command.npc.operation)))) return null;
                if (command.roomOptions?.portMapping != null && (command.action != "createRoom" ||
                    !view.Snapshot.capabilities.Contains(ControlContract.RoomPortMappingFeature))) return null;
                var lanHost = command.action == "createRoom" && command.roomOptions?.address?.StartsWith(RoomOptions.LanPrefix, StringComparison.Ordinal) == true;
                var keyGuest = command.action == "joinRoom" && command.roomOptions?.invite?.TrimStart().StartsWith(RoomOptions.LanKeyPrefix, StringComparison.OrdinalIgnoreCase) == true;
                var legacyGuest = command.action == "joinRoom" && command.roomOptions?.invite?.TrimStart().StartsWith(RoomOptions.LanInvitePrefix, StringComparison.OrdinalIgnoreCase) == true;
                if (lanHost || keyGuest || legacyGuest)
                {
                    var required = keyGuest || lanHost && command.roomOptions.port == 0 ? ControlContract.RoomKeyFeature : ControlContract.RoomLanFeature;
                    if (command.roomOptions.portMapping != null || !lanHost && command.roomOptions.port != 0 ||
                        !view.Snapshot.capabilities.Contains(required)) return null;
                }
                var relayHost = command.action == "createRoom" && command.roomOptions?.address == RoomOptions.BuiltInRelay;
                var relayGuest = command.action == "joinRoom" && command.roomOptions?.invite?.Trim().Length == 6;
                if ((relayHost || relayGuest) && (command.roomOptions.portMapping != null || command.roomOptions.port != 0 ||
                    !view.Snapshot.capabilities.Contains(ControlContract.RoomRelayFeature))) return null;
                var ipv6Host = command.action == "createRoom" && command.roomOptions?.address?.Contains(":") == true;
                var ipv6Guest = command.action == "joinRoom" &&
                    command.roomOptions?.invite?.TrimStart().StartsWith("MQ6-", StringComparison.OrdinalIgnoreCase) == true;
                if ((ipv6Host || ipv6Guest) && (command.roomOptions.portMapping != null ||
                    !view.Snapshot.capabilities.Contains(ControlContract.RoomIPv6Feature))) return null;
                var id = Guid.NewGuid().ToString("D");
                var npc = command.npc;
                var copy = new ControlCommand { runtimeId = snapshot.runtimeId, expectedGeneration = snapshot.generation,
                    action = command.action, dutyId = command.dutyId, phaseId = command.phaseId, seed = command.seed, strategy = command.strategy,
                    rerollOnRetry = command.rerollOnRetry,
                    dragonsongTargets = command.dragonsongTargets?.Select(target => target?.Copy()).ToArray(),
                    fruTargets = command.fruTargets?.Select(target => target?.Copy()).ToArray(),
                    partyJobs = command.partyJobs?.ToArray(), dancePartnerSeat = command.dancePartnerSeat, aiBonuses = command.aiBonuses?.Copy(),
                    roomOptions = command.roomOptions?.Copy(), practiceOptions = command.practiceOptions?.Copy(), limitBreakControl = command.limitBreakControl?.Copy(), enabled = command.enabled, speed = command.speed, role = command.role, playerAlias = command.playerAlias, playerJob=command.playerJob, playerLevel=command.playerLevel,
                    npc = npc == null ? null : new NpcSettings { id = npc.id, operation = npc.operation, enabled = npc.enabled, role = npc.role, presetId = npc.presetId,
                        classJob = npc.classJob, modelId = npc.modelId, x = npc.x, y = npc.y, z = npc.z, rotation = npc.rotation,
                        hp = npc.hp, targetId = npc.targetId, actionId = npc.actionId } };
                if (receipts.Count >= 64) { commandRuntimes.Remove(receipts[0].commandId); receipts.RemoveAt(0); }
                receipts.Add(new CommandReceipt { commandId = id, action = copy.action, status = "sending", message = "等待客户端接收；尚未确认执行" });
                commandRuntimes[id] = snapshot.runtimeId;
                current.Pending = new ControlRequest { requestId = id, operation = "command", command = copy };
                // A shared pipe opens a fresh connection for the command, so
                // its preceding status negotiation is no longer in scope.
                if ((copy.action == "setAiBonuses" || copy.action == "setAiPresentation") &&
                    snapshot.capabilities.Contains(ControlContract.AiSettingsFeature))
                    current.Pending.queryCommandId = ControlContract.AiSettingsFeature;
                message = "命令已提交一次；等待回执";
                return id;
            }
        }
        public void QueryReceipt(string id)
        {
            lock (gate)
            {
                if (current == null || state != "connected" || !commandRuntimes.ContainsKey(id)) return;
                if (commandRuntimes[id] != current.Runtime) { message = "该命令属于先前客户端运行时，当前连接无法确认其结果。"; return; }
                queryId = id;
            }
        }
        public void Disconnect()
        {
            lock (gate)
            {
                CloseCurrent("已断开；客户端运行继续。未确认命令可在重连后查询");
                state = "disconnected";
            }
        }
        public void Dispose() { lock (gate) { disposed = true; Disconnect(); } }
        void Unknown(string id, string reason)
        {
            var receipt = receipts.FirstOrDefault(r => r.commandId == id);
            if (receipt != null && !Terminal(receipt.status)) { receipt.status = "unknown"; receipt.message = reason; }
        }
        void EndRuntime(Connection connection, string reason)
        {
            Unknown(connection.Pending?.requestId, reason); Unknown(connection.InFlight, reason);
            foreach (var receipt in receipts.Where(r => r.status == "queued" || r.status == "executing")) { receipt.status = "unknown"; receipt.message = reason; }
            connection.Pending = null;
            connection.InFlight = queryId = null;
            connection.CachedReport = null;
        }
        void CloseCurrent(string reason)
        {
            var connection = current; current = null; snapshot = null; message = reason;
            if (connection == null) return;
            EndRuntime(connection, reason);
            connection.Stop.Cancel();
            try { connection.Pipe?.Dispose(); } catch (IOException) { }
        }
        async Task<ControlResponse> OpenSession(Connection connection)
        {
            try { return await OpenPipe(connection).ConfigureAwait(false); }
            catch (Exception error) when (sharePipeBetweenPolls && !connection.Stop.IsCancellationRequested &&
                (error is IOException || error is TimeoutException || error is OperationCanceledException))
            {
                lock (gate) { connection.Pipe?.Dispose(); connection.Pipe = null; }
                await Task.Delay(100, connection.Stop.Token).ConfigureAwait(false);
                return await OpenPipe(connection).ConfigureAwait(false);
            }
        }
        async Task<ControlResponse> OpenPipe(Connection connection)
        {
            var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            lock (gate)
            {
                if (current != connection) { pipe.Dispose(); throw new OperationCanceledException(); }
                connection.Pipe = pipe;
            }
            connection.Stage = ControlTimeoutStage.Connect;
            await pipe.ConnectAsync(timeoutMs, connection.Stop.Token).ConfigureAwait(false);
            if (verifyServer != null && !verifyServer(pipe)) throw new PipeOwnerException();
            var hello = await Exchange(connection, new ControlRequest { requestId = Guid.NewGuid().ToString("D"), operation = "hello" }).ConfigureAwait(false);
            if (hello.snapshot?.limitBreak != null && !hello.snapshot.limitBreak.IsValid()) throw new InvalidDataException("Invalid limit break snapshot.");
            if (!hello.ok || string.IsNullOrEmpty(hello.session) || string.IsNullOrEmpty(hello.snapshot?.runtimeId)) throw new InvalidDataException("客户端握手未返回有效运行时");
            lock (gate)
            {
                if (current != connection) throw new OperationCanceledException();
                // A new, validated hello can replace the runtime between shared polls.
                // No command, query, generation or report cache may cross that boundary.
                if (connection.HandshakeCompleted && hello.snapshot.runtimeId != connection.Runtime)
                {
                    EndRuntime(connection, "插件已重载，旧命令结果未知，不会自动重发。");
                    connection.HandshakeCompleted = false;
                    statusResponses = 0;
                }
                connection.Session = hello.session;
                if (!connection.HandshakeCompleted)
                {
                    connection.Runtime = hello.snapshot.runtimeId;
                    connection.HandshakeCompleted = true;
                    snapshot = hello.snapshot; state = "connected"; message = hello.message;
                    queryId = receipts.LastOrDefault(r => r.status == "unknown" && commandRuntimes[r.commandId] == connection.Runtime)?.commandId;
                }
            }
            return hello;
        }
        async Task Run(Connection connection)
        {
            try
            {
                var hello = await OpenSession(connection).ConfigureAwait(false);
                while (!connection.Stop.IsCancellationRequested)
                {
                    if (connection.Pipe == null) hello = await OpenSession(connection).ConfigureAwait(false);
                    ControlRequest request;
                    lock (gate)
                    {
                        if (current != connection) return;
                        request = connection.Pending; connection.Pending = null;
                        if (request != null) connection.InFlight = request.requestId;
                        else
                        {
                            var pending = queryId ?? receipts.LastOrDefault(r => r.status == "queued" || r.status == "executing")?.commandId;
                            queryId = null;
                            request = new ControlRequest { requestId = Guid.NewGuid().ToString("D"), operation = pending == null ? "status" : "receipt", queryCommandId = pending ?? (ControlContract.BriefingFeature + "+" + ControlContract.LastRunFeature + ControlContract.KnownRunToken(connection.CachedReport)) };
                        }
                        request.session = connection.Session;
                    }
                    // A fresh shared connection has no negotiated fields in its hello snapshot.
                    var needsStatus = hello.snapshot.capabilities?.Any(c => c == ControlContract.BriefingFeature || c == ControlContract.LastRunFeature ||
                        c == ControlContract.RaidbossFeature || c == ControlContract.CueFeature || c == ControlContract.AiSettingsFeature ||
                        c == ControlContract.AiBonusesFeature) == true;
                    var response = sharePipeBetweenPolls && !needsStatus && request.operation == "status"
                        ? hello : await Exchange(connection, request).ConfigureAwait(false);
                    lock (gate)
                    {
                        if (current != connection) return;
                        if (response.snapshot?.limitBreak != null && !response.snapshot.limitBreak.IsValid()) throw new InvalidDataException("Invalid limit break snapshot.");
                        if (request.operation == "status" && response.ok && response.snapshot != null) statusResponses++;
                        if (response.snapshot != null && response.snapshot.runtimeId == connection.Runtime && (snapshot == null || response.snapshot.generation >= snapshot.generation))
                        {
                            var report = response.snapshot.lastRun;
                            if (report != null && !string.IsNullOrEmpty(report.runId))
                            {
                                var cached = connection.CachedReport;
                                if (cached != null && cached.runId == report.runId &&
                                    (cached.logs?.Length ?? 0) > (report.logs?.Length ?? 0))
                                {
                                    report.logs = cached.Copy().logs;
                                    report.logsTruncated = cached.logsTruncated;
                                }
                                connection.CachedReport = report;
                            }
                            snapshot = response.snapshot;
                        }
                        if (request.operation == "command" || request.operation == "receipt")
                        {
                            var id = request.operation == "command" ? request.requestId : request.queryCommandId;
                            if (response.receipt != null && response.receipt.commandId == id)
                            {
                                var old = receipts.FirstOrDefault(r => r.commandId == id);
                                if (old != null && !Terminal(old.status))
                                {
                                    var incoming = response.receipt;
                                    if (incoming.status != "queued" && incoming.status != "executing" && !Terminal(incoming.status)) throw new InvalidDataException("未知命令回执状态");
                                    if (!(old.status == "executing" && incoming.status == "queued")) receipts[receipts.IndexOf(old)] = Copy(incoming);
                                }
                            }
                            else Unknown(id, response.message ?? "未取得命令回执；结果未知，不会自动重发");
                            connection.InFlight = null;
                            message = response.message;
                        }
                        else if (!response.ok) message = response.message;
                    }
                    if (sharePipeBetweenPolls)
                    {
                        lock (gate) { connection.Pipe.Dispose(); connection.Pipe = null; }
                    }
                    await Task.Delay(250, connection.Stop.Token).ConfigureAwait(false);
                }
            }
            catch (Exception error)
            {
                lock (gate)
                {
                    if (current == connection)
                    {
                        var uncertain = connection.InFlight != null || receipts.Any(r => r.status == "queued" || r.status == "executing");
                        var fault = error is PipeOwnerException ? PracticeFault.PipeOwner
                            : error is UnauthorizedAccessException ? PracticeFault.PipeAccess
                            : error is InvalidDataException ? PracticeFault.Protocol
                            : error is TimeoutException || error is OperationCanceledException ? PracticeFault.PipeTimeout
                            : connection.HandshakeCompleted ? PracticeFault.PipeLost : PracticeFault.PipeOpen;
                        diagnostic = fault.Stamp(error);
                        timeoutStage = fault == PracticeFault.PipeTimeout ? connection.Stage : ControlTimeoutStage.None;
                        var reason = fault.Message;
                        if (uncertain) reason += " " + PracticeFault.Unconfirmed.Message;
                        CloseCurrent(reason); state = "error";
                    }
                }
            }
            finally { connection.Pipe?.Dispose(); connection.Stop.Dispose(); }
        }
        async Task<ControlResponse> Exchange(Connection connection, ControlRequest request)
        {
            connection.Stage = request.operation switch
            {
                "hello" => ControlTimeoutStage.Hello,
                "status" => ControlTimeoutStage.Status,
                "command" => ControlTimeoutStage.Command,
                "receipt" => ControlTimeoutStage.Receipt,
                _ => ControlTimeoutStage.None
            };
            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(connection.Stop.Token))
            {
                // Loading the plugin can delay the first hello. Commands and subsequent
                // shared-pipe polls must retain their normal response deadline.
                deadline.CancelAfter(request.operation == "hello" && !connection.HandshakeCompleted ? initialHandshakeTimeoutMs : timeoutMs);
                using (deadline.Token.Register(() => { try { connection.Pipe.Dispose(); } catch (IOException) { } }))
                {
                    try
                    {
                        await ControlFraming.WriteAsync(connection.Pipe, serialize(request), deadline.Token).ConfigureAwait(false);
                        var text = await ControlFraming.ReadAsync(connection.Pipe, deadline.Token).ConfigureAwait(false);
                        ControlResponse response;
                        try { response = deserialize(text); }
                        catch (Exception e) { throw new InvalidDataException("客户端控制数据格式错误。", e); }
                        if (response == null || response.protocol != ControlContract.Version || response.requestId != request.requestId || (request.operation != "hello" && response.session != connection.Session)) throw new InvalidDataException("客户端回执会话或请求标识不匹配");
                        return response;
                    }
                    catch (Exception e) when (deadline.IsCancellationRequested && !connection.Stop.IsCancellationRequested)
                    { throw new TimeoutException("等待控制连接响应超时。", e); }
                }
            }
        }
    }
}
