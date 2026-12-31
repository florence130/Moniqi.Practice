#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Moniqi.Control.Protocol;

namespace AnoMech.Control;

public interface IRuntimeControlAdapter
{
    long Revision { get; }
    RuntimeSnapshot Capture();
    void RequestRaidbossEvents() { }
    PracticeActPage? ReadActHits(string? pull, int next) => null;
    void Tick();
    void Begin(ControlCommand command, Action<ControlOutcome> completed);
}

internal static class ControlJson
{
    public static readonly JsonSerializerOptions Options = new()
    { IncludeFields = true, MaxDepth = 32, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
    public static T Copy<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.SerializeToUtf8Bytes(value, Options), Options)!;
}

public sealed class ControlRuntime : IDisposable
{
    private sealed class Entry(string id, ControlCommand command, string fingerprint, long generation)
    {
        public readonly string Id = id;
        public readonly ControlCommand Command = command;
        public readonly string Fingerprint = fingerprint;
        public bool LegacyAiSliders { get; init; }
        public CommandReceipt Receipt = new() { commandId = id, action = command.action, status = "queued", generation = generation };
    }
    private readonly object gate = new();
    private IRuntimeControlAdapter? adapter;
    private readonly Func<bool> onFramework;
    private readonly TimeSpan snapshotInterval;
    private readonly Func<TimeSpan> clock = () => Stopwatch.GetElapsedTime(0);
    private TimeSpan? nextSnapshot;
    public long SnapshotsCaptured { get; private set; }
    public double LastSnapshotMilliseconds { get; private set; }
    private readonly Dictionary<string, Entry> receipts = new(StringComparer.Ordinal);
    private readonly Queue<Entry> queue = new();
    private readonly Queue<(Entry Entry, ControlOutcome Outcome)> completions = new();
    private static readonly string BuildId = typeof(ControlRuntime).Assembly.ManifestModule.ModuleVersionId.ToString("D");
    private static readonly string PluginVersion = typeof(ControlRuntime).Assembly.GetName().Version!.ToString();
    private readonly Dictionary<PracticeFault, long> nextFaultAt = new();
    private DiagnosticSnapshot? lastFault;
    private PracticeFault? roomFault;
    internal DiagnosticSnapshot? LastFault { get { lock (gate) return lastFault; } }
    private readonly string runtimeId = Guid.NewGuid().ToString("D");
    private RuntimeSnapshot published = new()
    {
        state = "starting", blockReason = "正在初始化练习功能。",
        pluginVersion = PluginVersion,
    };
    private Entry? active;
    private long generation = 1;
    private long adapterRevision;
    private bool disposed;
    public const int MaximumReceipts = 4096;
    public const int MaximumQueue = 64;

    public ControlRuntime(IRuntimeControlAdapter adapter, Func<bool> onFramework, TimeSpan snapshotInterval = default, Func<TimeSpan>? clock = null)
        : this(onFramework, snapshotInterval, clock) => Attach(adapter);

    internal ControlRuntime(Func<bool> onFramework, TimeSpan snapshotInterval = default, Func<TimeSpan>? clock = null)
    {
        if (snapshotInterval < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(snapshotInterval));
        this.onFramework = onFramework ?? throw new ArgumentNullException(nameof(onFramework));
        this.snapshotInterval = snapshotInterval;
        if (clock != null) this.clock = clock;
        published.runtimeId = runtimeId;
        published.pluginBuildId = BuildId;
        published.generation = generation;
    }

    internal void Attach(IRuntimeControlAdapter readyAdapter)
    {
        ArgumentNullException.ThrowIfNull(readyAdapter);
        lock (gate)
        {
            RequireStarting();
            adapter = readyAdapter;
        }
    }

    internal void ReportCompatibilityFailure(string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        lock (gate)
        {
            RequireStarting();
            published.state = "compatibility";
            published.blockReason = reason;
            published.generation = ++generation;
            if (lastFault == null) RecordFault(PracticeFault.Compatibility);
        }
    }

    // A failing frame can recur many times before a player opens either panel.
    internal bool RecordFault(PracticeFault fault, Exception? error = null)
    {
        lock (gate)
        {
            var now = Environment.TickCount64;
            if (disposed || (nextFaultAt.TryGetValue(fault, out var due) && now < due)) return false;
            nextFaultAt[fault] = now + 10000;
            lastFault = fault.Stamp(error);
            return true;
        }
    }

    internal void ObservationLost(Exception error, PracticeFault? cause = null)
    {
        lock (gate)
        {
            if (disposed) return;
            cause ??= PracticeFault.Observation;
            RecordFault(cause, error);
            nextSnapshot = null;
            if (active != null)
            {
                active.Receipt = Receipt(active, "failed", PracticeFault.Observation.Message);
                active = null;
            }
            while (queue.TryDequeue(out var waiting))
                waiting.Receipt = Receipt(waiting, "rejected", PracticeFault.Stale.Message);
            completions.Clear();
            if (published.state == "unavailable") return;
            published = new RuntimeSnapshot { runtimeId = runtimeId, pluginBuildId = BuildId, pluginVersion = PluginVersion,
                practiceFramework = published.practiceFramework, generation = ++generation, state = "unavailable",
                blockReason = cause.Message };
        }
    }

    private void RequireStarting()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (adapter != null || published.state != "starting")
            throw new InvalidOperationException("Practice initialization has already finished.");
    }

    private RuntimeSnapshot CaptureSnapshot(IRuntimeControlAdapter adapter)
    {
        var started = Stopwatch.GetTimestamp();
        var snapshot = ControlJson.Copy(adapter.Capture());
        LastSnapshotMilliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        SnapshotsCaptured++;
        return snapshot;
    }

    public ControlConnection OpenConnection() => new(this);

    public void Tick()
    {
        IRuntimeControlAdapter adapter;
        lock (gate)
        {
            if (disposed || this.adapter == null) return;
            adapter = this.adapter;
        }
        if (!onFramework()) throw new InvalidOperationException("Control execution requires the Framework thread.");
        RuntimeSnapshot observed;
        long revision;
        try
        {
            adapter.Tick();
            var now = clock();
            lock (gate)
                if (nextSnapshot is { } due && now < due && adapter.Revision == adapterRevision &&
                    active == null && queue.Count == 0 && completions.Count == 0) return;
            observed = CaptureSnapshot(adapter);
            revision = adapter.Revision;
            nextSnapshot = now + snapshotInterval;
        }
        catch (Exception error) { ObservationLost(error); return; }
        Entry? next = null;
        lock (gate)
        {
            if (disposed) return;
            if (published.state == "starting" || revision != adapterRevision) { adapterRevision = revision; generation++; }
            while (completions.TryDequeue(out var result))
            {
                if (active != result.Entry || active.Receipt.status != "executing") continue;
                if (result.Outcome.Succeeded && ChangesGeneration(active.Command.action)) generation++;
                active.Receipt = Receipt(active, result.Outcome.Succeeded ? "completed" : "failed", result.Outcome.Message);
                active = null;
            }
            while (active == null && queue.TryDequeue(out var entry))
            {
                if (entry.Command.runtimeId != runtimeId || entry.Command.expectedGeneration != generation)
                { entry.Receipt = Receipt(entry, "rejected", PracticeFault.Stale.Message); continue; }
                if (!observed.capabilities.Contains("command." + entry.Command.action, StringComparer.Ordinal))
                { entry.Receipt = Receipt(entry, "rejected", PracticeFault.Rejected.Message); continue; }
                if (entry.Command.action == "setNpc" && (entry.Command.npc == null || !observed.capabilities.Contains("npc." + entry.Command.npc.operation, StringComparer.Ordinal)))
                { entry.Receipt = Receipt(entry, "rejected", PracticeFault.Rejected.Message); continue; }
                if (entry.LegacyAiSliders && entry.Command.aiBonuses is { } sliders && observed.aiBonuses is { } saved)
                {
                    var merged = saved.Copy();
                    merged.damagePercent = sliders.damagePercent;
                    merged.healingPercent = sliders.healingPercent;
                    entry.Command.aiBonuses = merged;
                }
                active = next = entry;
                entry.Receipt = Receipt(entry, "executing", "Executing on the Framework thread.");
                break;
            }
        }
        if (next != null)
        {
            var submitted = next;
            try { adapter.Begin(ControlJson.Copy(submitted.Command), result => { lock (gate) if (!disposed && active == submitted) completions.Enqueue((submitted, result)); }); }
            catch (Exception error)
            {
                RecordFault(PracticeFault.Prefix(error.Message) ?? PracticeFault.ForCommand(submitted.Command.action), error);
                lock (gate) completions.Enqueue((submitted, new(false, error.Message)));
            }
        }
        RuntimeSnapshot snapshot;
        try { snapshot = next == null ? observed : CaptureSnapshot(adapter); }
        catch (Exception error) { ObservationLost(error); return; }
        lock (gate)
        {
            if (disposed) return;
            snapshot.runtimeId = runtimeId;
            snapshot.pluginBuildId = BuildId;
            snapshot.generation = generation;
            snapshot.busy |= active != null || queue.Count > 0;
            var issue = PracticeFault.Prefix(snapshot.room?.detail) ?? PracticeFault.Prefix(snapshot.room?.mappingDetail);
            if (issue != null && issue != roomFault) RecordFault(issue);
            roomFault = issue;
            published = snapshot;
        }
    }

    private static bool ChangesGeneration(string action) => action is "enter" or "start" or "restart" or "jump" or "reset" or "leave" or "equipPracticeGearset";
    private CommandReceipt Receipt(Entry entry, string status, string message)
    {
        if (status == "failed" && PracticeFault.Prefix(message) == null)
            message = PracticeFault.ForCommand(entry.Command.action).WithDetail(message);
        return new() { commandId = entry.Id, action = entry.Command.action, status = status, message = message, generation = generation };
    }

    internal ControlResponse Process(ControlConnection connection, ControlRequest request)
    {
        lock (gate)
        {
            ControlResponse Reply(bool ok, string code, string message, CommandReceipt? receipt = null)
            {
                var snapshot = ControlJson.Copy(published);
                snapshot.diagnostic = connection.Diagnostics ? lastFault?.Copy() : null;
                if (!connection.Briefing) snapshot.briefingEnabled = false;
                if (!connection.LastRun) snapshot.lastRun = null;
                else if (snapshot.lastRun is { logs.Length: > 0 } report && request?.operation == "status" &&
                         ControlContract.KnownRunToken(report) is { Length: > 1 } token &&
                         (request.queryCommandId ?? "").Split('+').Contains(token[1..], StringComparer.Ordinal))
                    report.logs = Array.Empty<LastRunLog>();
                if (!connection.PracticeOptions) snapshot.practiceOptions = null;
                if (!connection.LimitBreakControl && snapshot.limitBreak != null)
                {
                    snapshot.limitBreak.locked = null;
                    snapshot.limitBreak.reserveForPlayer = null;
                    snapshot.limitBreak.canAdjust = null;
                }
                if (!connection.CasterMobileCast) snapshot.casterMobileCast = null;
                if (!connection.PartyAssists)
                {
                    snapshot.automaticMarks = null;
                    if (snapshot.aiBonuses != null) snapshot.aiBonuses.tankReductionPercent = null;
                }
                if (!connection.Formation) { snapshot.partySetup = null; snapshot.dancePartnerSeat = null; }
                if (!connection.AiBonuses) snapshot.aiBonuses = null;
                if (!connection.DesktopRooms) snapshot.room = null;
                if (!connection.Raidboss) snapshot.raidboss = null;
                if (!connection.Cues) snapshot.cues = null;
                if (!connection.Teaching)
                {
                    snapshot.teaching = null;
                    snapshot.teachingEnabled = false;
                    foreach (var duty in snapshot.duties)
                        foreach (var phase in duty.phases) phase.strategy = null;
                }
                return new ControlResponse { requestId = request?.requestId ?? "", session = connection.Handshaken ? connection.Session : "",
                    ok = ok, code = code, message = message, snapshot = snapshot, receipt = receipt == null ? null! : ControlJson.Copy(receipt) };
            }
            if (disposed) return Reply(false, "closed", "The control host is stopped.");
            if (request == null || request.protocol != ControlContract.Version || !Guid.TryParse(request.requestId, out var requestGuid))
                return Reply(false, "request", "Protocol and a GUID requestId are required.");
            if (!connection.Handshaken)
            {
                if (request.operation != "hello" || !string.IsNullOrEmpty(request.session)) return Reply(false, "handshake", "A new hello is required.");
                connection.DesktopRooms = request.queryCommandId == ControlContract.DesktopRoomsFeature;
                connection.Handshaken = true;
                return Reply(true, "hello", "Connected to the client runtime.");
            }
            if (request.session != connection.Session) return Reply(false, "session", "The connection session does not match.");
            if (request.operation == "status")
            {
                var tokens = (request.queryCommandId ?? "").Split('+', StringSplitOptions.RemoveEmptyEntries);
                if (tokens.Contains(ControlContract.DiagnosticsFeature, StringComparer.Ordinal)) connection.Diagnostics = true;
                connection.Raidboss = tokens.Contains(ControlContract.RaidbossFeature, StringComparer.Ordinal);
                if (connection.Raidboss)
                {
                    connection.Cues = connection.Teaching = true;
                    adapter?.RequestRaidbossEvents();
                }
                if (tokens.Contains(ControlContract.CueFeature, StringComparer.Ordinal)) connection.Cues = connection.Teaching = true;
                if (tokens.Contains(ControlContract.TeachingFeature, StringComparer.Ordinal)) connection.Teaching = true;
                if (tokens.Contains(ControlContract.FormationFeature, StringComparer.Ordinal)) connection.Formation = true;
                if (tokens.Contains(ControlContract.AiBonusesFeature, StringComparer.Ordinal)) connection.AiBonuses = true;
                if (tokens.Contains(ControlContract.AiSettingsFeature, StringComparer.Ordinal))
                    connection.AiSettings = connection.AiBonuses = true;
                if (tokens.Contains(ControlContract.PartyAssistsFeature, StringComparer.Ordinal)) connection.PartyAssists = true;
                if (tokens.Contains(ControlContract.CasterMobileCastFeature, StringComparer.Ordinal)) connection.CasterMobileCast = true;
                if (tokens.Contains(ControlContract.BriefingFeature, StringComparer.Ordinal)) connection.Briefing = true;
                if (tokens.Contains(ControlContract.LastRunFeature, StringComparer.Ordinal)) connection.LastRun = true;
                if (tokens.Contains(ControlContract.PracticeOptionsFeature, StringComparer.Ordinal)) connection.PracticeOptions = true;
                if (tokens.Contains(ControlContract.LimitBreakControlFeature, StringComparer.Ordinal)) connection.LimitBreakControl = true;
                var response = Reply(true, "status", "Framework snapshot.");
                foreach (var token in tokens)
                {
                    if (!PracticeActPage.TryRequest(token, out var pull, out var next)) continue;
                    response.snapshot.actHits = adapter?.ReadActHits(pull, next);
                    break;
                }
                return response;
            }
            if (request.operation == "receipt")
            {
                if (!Guid.TryParse(request.queryCommandId, out var query)) return Reply(false, "receipt", "A GUID queryCommandId is required.");
                return receipts.TryGetValue(query.ToString("D"), out var found)
                    ? Reply(true, "receipt", "Stored command state.", found.Receipt)
                    : Reply(false, "unknown", "No command with this id is known in this runtime.");
            }
            if (request.operation != "command" || request.command == null) return Reply(false, "operation", "Unsupported operation.");
            if (adapter == null || published.state == "starting") return Reply(false, "unavailable", published.blockReason);
            var id = requestGuid.ToString("D");
            ControlCommand command;
            string fingerprint;
            try { command = ControlJson.Copy(request.command); fingerprint = JsonSerializer.Serialize(command, ControlJson.Options); }
            catch (Exception) { return Reply(false, "command", "The command contains invalid values."); }
            if (receipts.TryGetValue(id, out var prior))
                return prior.Fingerprint == fingerprint ? Reply(true, "receipt", "Command already known; it was not submitted again.", prior.Receipt)
                    : Reply(false, "conflict", "A command id cannot be reused with different content.", prior.Receipt);
            if (receipts.Count >= MaximumReceipts) return Reply(false, "capacity", "Receipt capacity reached; command was not queued.");
            var advancedAi = connection.AiSettings || request.queryCommandId == ControlContract.AiSettingsFeature;
            var entry = new Entry(id, command, fingerprint, generation)
            {
                LegacyAiSliders = command.action == "setAiBonuses" && !advancedAi
            };
            receipts.Add(id, entry);
            string? rejection = null;
            if (command.runtimeId != runtimeId || command.expectedGeneration != generation) rejection = PracticeFault.Stale.Message;
            else if (!published.capabilities.Contains("command." + command.action, StringComparer.Ordinal)) rejection = PracticeFault.Rejected.Message;
            else if (command.action is "setAiBonuses" or "setAiPresentation" &&
                (command.aiBonuses?.IsValid() != true || command.action == "setAiPresentation" && !advancedAi))
                rejection = PracticeFault.Rejected.Message;
            else if (command.action == "setNpc" && (command.npc == null || !published.capabilities.Contains("npc." + command.npc.operation, StringComparer.Ordinal))) rejection = PracticeFault.Rejected.Message;
            else if (queue.Count >= MaximumQueue) rejection = PracticeFault.Busy.Message;
            else if (string.IsNullOrWhiteSpace(command.action) || command.action.Length > 64 || command.dutyId?.Length > 128 || command.phaseId?.Length > 128) rejection = "Invalid command fields.";
            if (rejection != null)
            { entry.Receipt = Receipt(entry, "rejected", rejection); return Reply(false, "rejected", rejection, entry.Receipt); }
            queue.Enqueue(entry);
            return Reply(true, "queued", "Command queued; query its receipt for completion.", entry.Receipt);
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            foreach (var entry in receipts.Values.Where(e => e.Receipt.status is "queued" or "executing"))
                entry.Receipt = Receipt(entry, "failed", PracticeFault.Unconfirmed.Message);
            queue.Clear(); completions.Clear(); active = null;
        }
    }
}

public sealed class ControlConnection
{
    private readonly ControlRuntime runtime;
    internal readonly string Session = Guid.NewGuid().ToString("D");
    internal bool Handshaken, Briefing, LastRun, Formation, AiBonuses, AiSettings, PartyAssists, CasterMobileCast, PracticeOptions, LimitBreakControl, DesktopRooms, Teaching, Cues, Raidboss, Diagnostics;
    internal ControlConnection(ControlRuntime runtime) => this.runtime = runtime;
    public ControlResponse Process(ControlRequest request) => runtime.Process(this, request);
}
