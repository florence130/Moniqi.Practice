using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using AnoMech.Control;
using AnoMech.Core;
using AnoMech.Core.Combat;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Geometry;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Map;
using AnoMech.Core.SimObjects;
using AnoMech.Network;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using AnoMech.Scenarios;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;
using Moniqi.Control.Protocol;

namespace AnoMech.Multiplayer;

// Session lifecycle and the host<->peer replication loop. The host runs the real scenario
// with joined peers' roles spawned as SimNetworkPuppet; peers run no scenario logic, apply
// what the host broadcasts, and report their own position back (SelfPose).
//
// Everything here runs on the framework thread: Tick() via OnFrameworkUpdate, and relay
// messages are queued and drained there (see DrainPendingMessages).
public sealed partial class MultiplayerManager : IDisposable
{
    private IRelayConnection? relay;
    private bool running;

    // The relay link, the clock and the seed source: the game's own, or a test's.
    internal Func<string, IRelayConnection>? RelayFactory { get; init; }
    private System.Net.IPEndPoint? lanEndpoint;
    private LanInvite? lanTicket;
    // Two game clients can share one configuration file. Each client owns a
    // distinct seat, stable across transport reconnects and lobby rejoins.
    private string? lanClientSecret;
    internal bool IsLan => lanEndpoint != null;
    private IRelayConnection CreateRelay() => lanEndpoint is { } endpoint
        ? new LanRoomConnection(endpoint, peerSecret, lanTicket, stream?.Epoch ?? 0)
        : RelayFactory?.Invoke(peerSecret) ??
        (directRoomGuest || Embedded.IsRunning ? RelayClient.ForRoom(peerSecret) : new RelayClient(peerSecret)
        {
            ConnectTimeout = projectRelayRoom ? TimeSpan.FromSeconds(6) : null
        });
    internal TimeProvider Time { get; init; } = TimeProvider.System;
    internal Func<int> NextSeed { get; init; } = () => Random.Shared.Next();
    private long NowMs => Time.GetTimestamp() * 1000 / Time.TimestampFrequency;

    // Host: its natives for the stay, recording what its sim sends; peer: its own, and the replay
    // of the host's packets on them.
    private PacketRecorder? recorder;
    private PeerNatives? peerNatives;
    private PacketReplay? replay;

    // Host: this run's params, pinned at the enter (its seed seated the party), the peers yet to
    // enter, and how long its stage has stood.
    private RunScenarioParams? hostRunParams;
    private int? hostSeed;
    private Moniqi.Control.Protocol.DragonsongTarget[]? hostTargets;
    private HashSet<Guid>? pendingEntered;
    private float enterTimer;
    private float? hostStageSetFor;

    // Peer: set once this run's zone entry and seating have completed. A Reset leaves the zone
    // loaded, so IsInInstance alone can't tell this run's party from the last one's.
    private bool peerEnteredInstance;
    private bool peerEntryQueued;
    private bool peerRunStarted;
    // From our run's start until it is up, nothing more is taken from the host: the host set its
    // own run up before sending any of it, and its packets need that setup here too (the run's
    // strings and files, its preloads).
    private bool peerRunStartPending;
    private RunScenarioParams? peerRunParams;
    // The host's packets that came before our entry completed.
    private readonly List<GamePacket> earlyPackets = new();
    // An EndMessage that arrived while the entry was queued: acted on once it completes.
    private bool? endAfterPeerEntry;
    // The host's clock from the message that started this run, and when it arrived; applied by
    // SyncClockToHost once the entry completes.
    private RunClockState? hostClockAtStart;
    private long hostClockReceivedAt;
    private bool eventClockSynced;
    private readonly Queue<float> clockRoundTrips = new();
    private float pullMinimumOneWay = float.PositiveInfinity;
    private float peerPoseLead;
    private float peerPresentationFloor;
    // Keep the control panel and enemy cues on encounter time. A change in
    // movement prediction must not make an already displayed second run twice.
    internal float? PeerEncounterTime => IsLan && peerRunStarted && !peerRunStartPending && eventClockSynced
        ? Math.Max(peerPresentationFloor, Plugin.Game.Events.Elapsed - peerPoseLead) : null;
    private readonly RoomPingFilter roomPingFilter = new();
    private long lastClockPingMs = long.MinValue;
    // Smoothed frame time, sent in RunClockState; load hitches are left out.
    private float averageFrameSeconds = 1f / 60f;
    private const float MaxFrameSampleSeconds = 0.1f;
    private const float FrameSmoothing = 0.05f;
    // The run clock advances once per frame by that frame's whole delta; a clock sent between
    // frames extrapolates from the stamp. Only while Elapsed still holds the stamped value: once
    // the clock has moved since (this frame's Game.Tick, a reset, an Advance) Elapsed is fresher.
    private long eventClockStampedAt;
    private float eventClockAtStamp;

    // ---- Connection-quality tracking (runs in the lobby too) ---------------
    private const float PingIntervalSeconds = 2f;
    private const long PeerStaleTimeoutMs = 8000;
    // Catches a mistyped/nonexistent code; the relay has no "session not found" at the
    // transport level. Counted from our first Hello: connecting can take longer, e.g. a bare
    // address dials wss:// before falling back to ws://.
    private const long NoHostFoundTimeoutMs = 4000;
    // A join still not answered by its host this long after Join gives up, whichever part is
    // slow: connecting, reconnecting, or the host answering.
    private const long JoinDeadlineMs = 15000;
    private float pingTimer;
    private readonly Dictionary<Guid, long> peerLastSeenMs = new();
    // When each peer last registered. A leave that arrives right after one crossed the peer's
    // own rejoin and must not evict them again -- see the SessionEndedMessage case.
    private readonly Dictionary<Guid, long> peerLastHelloMs = new();
    // Leaves held back by that grace: confirmed unless the peer is heard from again.
    private readonly Dictionary<Guid, long> deferredLeaveMs = new();
    private readonly Dictionary<Guid, float> peerLatencyMs = new();
    // Host: when the recent pings went out, and the newest each peer has answered (PingClockMs).
    private readonly Queue<long> pingsSentMs = new();
    private readonly Dictionary<Guid, long> answeredPingMs = new();
    private readonly HashSet<Guid> warnedStalePeers = new();
    // Rebuilt by the host each ping cycle and broadcast (PeerStatusMessage).
    private readonly Dictionary<Guid, PeerStatusEntry> peerStatuses = new();
    // Peer-only: the host never pings itself, so its liveness is the time since any host broadcast.
    private long lastHostMessageMs;
    // The built-in relay broadcasts pings before a guest has joined the roster.
    // Only a lobby naming the guest completes that join, even if the link is alive.
    private bool everHeardFromHost;
    // When the current connection's Hello left; 0 until it has. Written off the framework thread.
    private long helloSentMs;
    private long joinStartedMs;
    // Whether this join ever got a Hello out to the relay. Written off the framework thread.
    private volatile bool joinReachedRelay;

    // ---- Pre-start readiness check (see StartScenario/FinishStartCheck) -----
    private const float StartCheckTimeoutSeconds = 5f;
    private HashSet<Guid>? pendingStartResponses;
    private Guid startCheckId;
    private readonly Dictionary<Guid, string> startCheckFailures = new();
    private float startCheckTimer;
    public bool IsStartCheckPending => pendingStartResponses != null;
    public string? StartCheckFailureReason { get; private set; }
    private readonly SettleWait startWait = new();
    public string? StartWaitingOn => startWait.WaitingOn;
    // A settling peer answers once settled, inside the host's StartCheckTimeoutSeconds.
    private const float StartCheckReplyMaxWaitSeconds = 4f;
    private float? startCheckReplyWaited;
    // Answering locally does not end the host's check of the other seats.
    private bool hostChecking;

    // ---- Debug: bot-controlled host or peer ---------------------------------
    // Personal opt-in survives a retry but ends on leaving the room. Combat duties simulate
    // delegated peers once on the host. Replayable mechanics keep their local shadow AI.
    private bool debugBotControlled;
    public bool DebugBotControlled => debugBotControlled;

    private bool aiReplayStateSent;

    // The deferred ZoneIn/StartScenario set ActiveScenario frames late; without this Tick() would read the
    // null as "run ended".
    private bool hostScenarioStarted;

    // Peer-only: the host's replay-state message, buffered until the zone is entered (arrival
    // order isn't guaranteed), and the opaque shadow state the owning scenario built from it.
    private MpMessage? pendingGenericReplayState;
    private object? debugShadowStateGeneric;
    private bool debugBotReplayStarted;

    // Every client judges a seat its debug bot plays as a bot (SimParty.IsBotDriven), so the roster
    // carries it: a peer's Hello goes again until a lobby state shows it.
    internal bool LobbyLocked => running || Session.Started || hostChecking || IsStartCheckPending || StartWaitingOn != null || startCheckReplyWaited != null;
    internal bool OwnAiConfirmed => pendingSeatAi == Guid.Empty && Session.DebugBots.Contains(MyPeerId) == debugBotControlled;
    internal static bool SupportsSeatAi(IScenario? scenario) => scenario is IRoomCombatScenario or RoomDragonsongRun;
    internal bool DelegatedSeat(Guid owner) => Session.Started && SupportsSeatAi(currentRoomRun) &&
        owner != Session.HostId && Session.DebugBots.Contains(owner);

    public bool SetDebugBotControlled(bool value)
    {
        if (running) return SetLiveSeatAi(value);
        if (LobbyLocked) return false;
        if (debugBotControlled == value) return true;
        debugBotControlled = value;
        if (IsHost)
        {
            SetDebugBot(MyPeerId, value);
            if (relay != null) BroadcastLobbyState();
        }
        else if (SessionCode != null)
        {
            helloAcknowledged = false;
            helloRetryTimer = 0f;
            Transmit(NewHello(LocalClassJob));
        }
        return true;
    }

    private void SetDebugBot(Guid peerId, bool debugBot)
    {
        if (debugBot) Session.DebugBots.Add(peerId);
        else Session.DebugBots.Remove(peerId);
    }

    // ---- Reconnection --------------------------------------------------------
    // Reconnects reuse the same client credential and the host holds the stale
    // peer's role. LAN clients sharing a profile have separate credentials.
    private static readonly TimeSpan[] ReconnectBackoff =
        { TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(15) };
    private IRelayConnection? reconnectClient;
    private bool reconnecting;
    private long reconnectDueMs;
    public bool IsReconnecting => reconnecting;
    // Host-only; lets Tick() end a run whose peers have all given up (IsHostStale) while the
    // host would otherwise keep retrying.
    private long? disconnectedSinceMs;
    public int ReconnectAttempt { get; private set; }

    public MultiplayerSession Session { get; private set; } = new();
    public Guid MyPeerId { get; private set; }
    public bool IsHost { get; private set; }
    public bool IsConnected => relay?.IsConnected ?? false;
    public bool IsEncrypted => relay?.IsEncrypted ?? false;
    public bool FellBackToUnencrypted => relay?.FellBackToUnencrypted ?? false;
    public bool SupportsCompression => relay?.SupportsCompression ?? false;
    // True on any connected relay: RelayClient refuses one that can't authenticate senders.
    public bool RelayAttestsSender => relay?.SupportsSenderIdentity ?? false;
    public bool IsRunning => running;
    public string? SessionCode { get; private set; }
    // The host has no SessionCode until the relay assigns one.
    public bool IsHostConnecting => IsHost && SessionCode == null && (relay != null || relayHostRetryAtMs != null);
    public bool InSession => SessionCode != null || IsHostConnecting;
    public EmbeddedRelay Embedded { get; } = new();
    public string? RelayUrl { get; private set; }
    // Captured at Host/Join time so a mid-session config edit doesn't change what the
    // reconnect loop sends.
    private string? relayAccessToken;
    private string peerSecret = "";
    private string displayName = "冒险者";
    public string DisplayName { get => RoomAlias.FromPeer(displayName, PluginBuildInfo.Local); init => displayName = RoomAlias.ForLocal(value); }
    internal string OwnRoomName => Session.Names.GetValueOrDefault(MyPeerId, DisplayName);

    internal void SetRoomAlias(string? value)
    {
        if (InSession && LobbyLocked) throw new InvalidOperationException("请在开战前修改联机角色名。");
        var saved = Plugin.Config.SavedRoomAlias;
        var name = RoomAlias.ForLocal(value ?? (PracticePresentation.IsValidAlias(saved ?? "") ? saved : ""));
        if (saved != name)
        {
            Plugin.Config.SavedRoomAlias = name;
            try { Plugin.Config.Save(); }
            catch { Plugin.Config.SavedRoomAlias = saved ?? ""; throw; }
        }
        displayName = name;
        if (!InSession) return;
        if (IsHost)
        {
            Session.Names[MyPeerId] = DisplayName;
            BroadcastLobbyState();
        }
        else
        {
            helloAcknowledged = false;
            helloRetryTimer = 0f;
            Transmit(NewHello(LocalClassJob));
        }
    }

    // Failed-connect reason for the UI; cleared on the next Host/Join.
    public string? ConnectionError { get; private set; }
    // Servers still to try, best first, while hosting hasn't been given a code.
    private readonly Queue<string> hostFallbacks = new();
    // Already sent on by a relay once (RelayWire.MovedTo); a second time, the group's relays disagree.
    private bool joinRedirected;
    private bool directRoomGuest;
    private bool projectRelayRoom;
    private long relayHostStartedMs;
    private long? relayHostRetryAtMs;
    private int relayHostRetries;
    private bool RelayHostExpired => projectRelayRoom && IsHost && SessionCode == null && NowMs - relayHostStartedMs >= JoinDeadlineMs;
    // Why the session ended, when it wasn't this client's own Leave.
    public string? SessionEndReason { get; private set; }

    public PartyRole? MyClaimedRole => Session.RoleOf(MyPeerId);

    // Lobby choices stay stable while each pull gets a separate scenario instance.
    private readonly Dictionary<ProjectRoomDuty, IScenario> roomChoices = new();
    internal IScenario RoomChoice(ProjectRoomDuty duty)
    {
        if (!roomChoices.TryGetValue(duty, out var scenario)) roomChoices[duty] = scenario = duty.Create();
        return scenario;
    }

    private ProjectRoomDuty? ChoiceDuty(IScenario scenario) => roomChoices.FirstOrDefault(kv => ReferenceEquals(kv.Value, scenario)).Key;
    internal bool CanHost(IScenario scenario) => ChoiceDuty(scenario) != null || !IsLan && !projectRelayRoom && !Embedded.IsRunning && scenario.SupportsMultiplayer;
    private int WireIndex(IScenario scenario) => ChoiceDuty(scenario)?.WireId ?? Plugin.Game.Catalog.Scenarios.ToList().IndexOf(scenario);
    private IScenario? currentRoomRun;
    private int currentRoomWireId = -1;
    internal IScenario? TryResolveScenario(bool entering = false)
    {
        var scenarios = Plugin.Game.Catalog.Scenarios;
        if (ProjectRoomDuty.FromWire(Session.ScenarioIndex) is { } duty)
        {
            if (entering)
            {
                currentRoomWireId = duty.WireId;
                return currentRoomRun = duty.Create();
            }
            if (Session.Started && currentRoomWireId == duty.WireId && currentRoomRun != null) return currentRoomRun;
            return RoomChoice(duty);
        }
        if (Session.ScenarioIndex < 0 || IsLan || directRoomGuest || projectRelayRoom || Embedded.IsRunning) return null; // Invite rooms only resolve project duties.
        if (NetGuard.InRange(Session.ScenarioIndex, scenarios.Count)) return scenarios[Session.ScenarioIndex];
        if (warnedBadScenarioIndex == Session.ScenarioIndex) return null;
        warnedBadScenarioIndex = Session.ScenarioIndex;
        DiagnosticLog.Warn($"[Multiplayer] Host sent scenario index {Session.ScenarioIndex}, but only {scenarios.Count} exist -- ignoring.");
        return null;
    }

    private int? warnedBadScenarioIndex;

    public event Action? LobbyChanged;

    public PeerStatusEntry? GetPeerStatus(Guid peerId) => peerStatuses.GetValueOrDefault(peerId);

    public float SecondsSinceHostMessage => (NowMs - lastHostMessageMs) / 1000f;
    // SessionCode is set synchronously on Join; this is what confirms a host is actually there.
    public bool EverHeardFromHost => everHeardFromHost;
    public bool IsHostStale => !IsHost && everHeardFromHost && SecondsSinceHostMessage * 1000f > PeerStaleTimeoutMs;
    public bool IsSessionNotFound
    {
        get
        {
            var helloSent = Interlocked.Read(ref helloSentMs);
            return !projectRelayRoom && !IsHost && !everHeardFromHost && helloSent != 0 && NowMs - helloSent > NoHostFoundTimeoutMs;
        }
    }
    public bool IsJoinTimedOut => !IsHost && SessionCode != null && !everHeardFromHost && NowMs - joinStartedMs >= JoinDeadlineMs;
    public float JoinElapsedSeconds => (NowMs - joinStartedMs) / 1000f;
    public static float JoinDeadlineSeconds => JoinDeadlineMs / 1000f;
    public bool IsWaitingForHost => IsConnected && Interlocked.Read(ref helloSentMs) != 0;

    // ---- Session lifecycle ----------------------------------------------

    public void HostSession(string relayUrl) => HostSession([relayUrl]);

    public void HostSession(IReadOnlyList<string> relayUrls)
    {
        LeaveSession();
        foreach (var url in relayUrls.Skip(1)) hostFallbacks.Enqueue(url);
        HostSessionCore(relayUrls[0]);
    }

    // Null on success, otherwise why the server couldn't start.
    public string? HostEmbeddedSession(int port) => HostEmbeddedSession(port, null);

    private string? HostEmbeddedSession(int port, System.Net.IPAddress? roomIPv6)
    {
        LeaveSession();
        if (Embedded.Start(port, roomIPv6) is { } error) return error;
        try { HostSessionCore(Embedded.LocalUrl); }
        catch { LeaveSessionInternal(notifyOthers: false); throw; }
        return null;
    }

    private void HostSessionCore(string relayUrl, bool projectRoom = false)
    {
        projectRelayRoom = projectRoom;
        relayHostStartedMs = NowMs;
        ConnectionError = null;
        peerSecret = IsLan ? RelayWire.NewSecret() : RelayWire.RelayCredential(Plugin.Config.EnsurePeerSecret(), relayUrl);
        MyPeerId = RelayWire.PeerId(peerSecret);
        IsHost = true;
        RelayUrl = relayUrl;
        relayAccessToken = IsLan || Embedded.IsRunning || projectRoom ? null : Plugin.Config.TokenForRelay(relayUrl);
        localCombatClients.Clear();
        Session = new MultiplayerSession
        {
            HostId = MyPeerId, ScenarioIndex = IsLan || Embedded.IsRunning || projectRoom ? ProjectRoomDuty.All[0].WireId : -1,
            AiBonuses = Plugin.Config.ReadAiBonuses(),
            AutomaticMarks = Plugin.Config.AutomaticMarks,
            Invincible = Plugin.Game.GodMode, MobileCast = Plugin.Config.CasterAiMobileCast,
        };
        OpenStream(host: true);
        Session.Names[MyPeerId] = DisplayName;
        Session.Jobs[MyPeerId] = LocalClassJob;
        Session.Builds[MyPeerId] = PluginBuildInfo.Local;
        RefreshLocalAppearance(0, initial: true);
        // Toggled while an earlier server was tried (hostFallbacks).
        SetDebugBot(MyPeerId, debugBotControlled);

        DiagnosticLog.Info($"[Multiplayer] Hosting a new session (desktop relay={projectRoom}), build {PluginBuildInfo.ShortChecksum}.");
        StartHostConnection();
    }

    private void StartHostConnection()
    {
        relayHostRetryAtMs = null;
        var client = CreateRelay();
        WireRelay(client);
        relay = client;
        _ = FinishHostConnectAsync(client);
        LobbyChanged?.Invoke();
    }

    // Before the first code there is no room to reconnect to. Keep the lobby, identity
    // and original deadline while replacing only the failed transport.
    private bool RetryRelayHost(Exception? failure)
    {
        if (relayHostRetries >= 2 || !RelayClient.IsTransientConnectFailure(failure)) return false;
        var delayMs = relayHostRetries == 0 ? 750 : 1500;
        var retryAt = NowMs + delayMs;
        if (retryAt - relayHostStartedMs >= JoinDeadlineMs) return false;
        relayHostRetryAtMs = retryAt;
        ++relayHostRetries;
        DiagnosticLog.Warn($"[Multiplayer] Room creation interrupted ({failure?.GetBaseException().GetType().Name ?? "closed"}), retry {relayHostRetries} in {delayMs} ms.");
        LobbyChanged?.Invoke();
        return true;
    }

    private void ExpireRelayHost()
    {
        LeaveSessionInternal(notifyOthers: false);
        ConnectionError = PracticeFault.Host.WithDetail("创建房间超时，请稍后重试，或在高级选项中使用直连。");
        LobbyChanged?.Invoke();
    }

    // The ReferenceEquals check keeps a late-arriving code from resurrecting a session that was
    // left mid-connect.
    private async Task FinishHostConnectAsync(IRelayConnection client)
    {
        var framework = Plugin.Framework;
        var connect = client.ConnectAndHostAsync(RelayUrl!, relayAccessToken);
        if (connect.IsCompletedSuccessfully) { AcceptHostCode(client, connect.Result); return; }
        var code = await connect;
        if (code != null) _ = framework.Run(() => AcceptHostCode(client, code));
    }

    private void AcceptHostCode(IRelayConnection client, string? code)
    {
        if (!ReferenceEquals(relay, client)) return;
        if (code is null) return; // Disconnected already fired
        if (RelayHostExpired) { ExpireRelayHost(); return; }
        if (projectRelayRoom && !RelayWire.IsValidCode(code))
        {
            LeaveSessionInternal(notifyOthers: false);
            ConnectionError = PracticeFault.Host.WithDetail("房间服务没有返回有效邀请码，请重新创建房间。");
            LobbyChanged?.Invoke();
            return;
        }
        SessionCode = code;
        DiagnosticLog.Info("[Multiplayer] Relay assigned a session code.");
        LobbyChanged?.Invoke();
    }

    public void JoinSession(string relayUrl, string code) => JoinSessionCore(relayUrl, code, redirected: false);

    internal void JoinRoom(RoomInvite invite) => JoinSessionCore(invite.RelayUrl, invite.Code, redirected: false, directRoom: true);

    internal void JoinLan(LanInvite invite) =>
        JoinSessionCore($"lan://{invite.Endpoint}", invite.Id, redirected: false, directRoom: true, lan: invite);

    internal void JoinRelayRoom(string code)
    {
        if (!RoomInvite.TryRelayCode(code, out var normalized)) throw new InvalidOperationException(PracticeFault.Invite.Message);
        JoinSessionCore(DefaultRelay.Url, normalized, redirected: false, projectRoom: true);
    }

    private void JoinSessionCore(string relayUrl, string code, bool redirected, bool directRoom = false, bool projectRoom = false, LanInvite? lan = null)
    {
        var normalized = code.Trim().ToUpperInvariant();
        // Rejoining the session we are already on must not announce a leave first: that message
        // races our own Hello, and a host that reads it second drops us straight back out.
        var rejoining = SessionCode == normalized && RelayUrl != null &&
            (lan != null ? RelayUrl == relayUrl : !IsLan && Configuration.OriginOf(RelayUrl) == Configuration.OriginOf(relayUrl));
        LeaveSessionInternal(notifyOthers: !rejoining);
        lanTicket = lan;
        lanEndpoint = lan?.Endpoint;
        joinRedirected = redirected;
        directRoomGuest = directRoom;
        projectRelayRoom = projectRoom;
        ConnectionError = null;
        peerSecret = lan != null ? lan.GuestCredential(lanClientSecret ??= RelayWire.NewSecret()) :
            RelayWire.RelayCredential(Plugin.Config.EnsurePeerSecret(), relayUrl);
        MyPeerId = RelayWire.PeerId(peerSecret);
        IsHost = false;
        RelayUrl = relayUrl;
        relayAccessToken = directRoom || projectRoom ? null : Plugin.Config.TokenForRelay(relayUrl);
        SessionCode = normalized;
        Session = new MultiplayerSession();
        OpenStream(host: false);
        RefreshLocalAppearance(0, initial: true);
        // Seeded to now, or the host reads as silent since 1970 until its first broadcast.
        lastHostMessageMs = NowMs;
        everHeardFromHost = false;
        Interlocked.Exchange(ref helloSentMs, 0);
        joinStartedMs = NowMs;
        joinReachedRelay = false;

        DiagnosticLog.Info($"[Multiplayer] Joining session (desktop relay={projectRoom}), build {PluginBuildInfo.ShortChecksum}.");
        relay = CreateRelay();
        WireRelay(relay);
        helloAcknowledged = false;
        helloRetryTimer = 0f;
        _ = ConnectAndHelloAsync(relayUrl, SessionCode);
    }

    private async Task ConnectAndHelloAsync(string relayUrl, string code)
    {
        var client = relay!;
        var hello = NewHello(LocalClassJob);
        await client.ConnectAsync(relayUrl, code, relayAccessToken);
        // A failed connect is reported through Disconnected, and the reconnect loop takes over.
        if (!ReferenceEquals(client, relay) || !client.IsConnected || IsJoinTimedOut) return;
        DiagnosticLog.Info($"[Multiplayer] Connected to relay, socket ready -- sending Hello.");
        await SendHelloAsync(client, hello);
    }

    // Starts the no-host clock only once the Hello has left on the live connection: a superseded
    // or dropped one mustn't start it.
    private async Task SendHelloAsync(IRelayConnection client, HelloMessage hello)
    {
        await client.SendAsync(hello);
        if (client != relay || !client.IsConnected) return;
        Interlocked.Exchange(ref helloSentMs, NowMs);
        joinReachedRelay = true;
    }

    private string JoinTimedOutReason()
    {
        if (IsLan) return PracticeFault.Join4.WithDetail("未连上房主。请确认全队已接入同一局域网、UU 房间或 Radmin 网络，向房主重新复制小队密钥，并检查防火墙是否允许游戏联网。");
        if (projectRelayRoom) return joinReachedRelay
            ? PracticeFault.HostSilent.WithDetail("房主没有应答，请确认房间仍然开放，再用最新邀请码加入。")
            : PracticeFault.Relay.Message;
        var seconds = JoinDeadlineMs / 1000;
        if (directRoomGuest && joinReachedRelay)
            return PracticeFault.HostSilent.WithDetail($"已经连到房间服务器，但房主在 {seconds} 秒内没有应答。请确认房主仍在线，并重新粘贴最新邀请码。");
        if (joinReachedRelay)
            return $"Reached the server, but the host of session {SessionCode} didn't answer within {seconds} seconds. "
                   + "Check the code, or ask the host whether their session is still up.";
        if (directRoomGuest && Uri.TryCreate(RelayUrl, UriKind.Absolute, out var endpoint) && endpoint.HostNameType == UriHostNameType.IPv6)
            return PracticeFault.Join6.WithDetail($"未能在 {seconds} 秒内连接 IPv6 房主。请确认双方网络均支持 IPv6，房主的路由器和电脑允许该 TCP 端口入站。" +
                   "若房主地址已变化，请重新建房并发送新邀请码。仅有 IPv4 的队友请改用 IPv4 房间或虚拟局域网。");
        if (directRoomGuest)
            return PracticeFault.Join4.WithDetail($"未能在 {seconds} 秒内连接房主。请确认房间仍开放，房主防火墙允许本机 TCP 端口入站。" +
                   "异地联机可用公网 IPv4 映射、IPv6 直连或双方已连通的虚拟局域网。重新建房后请复制新邀请码。");
        var detail = ConnectionError is { } error ? $" ({error})" : "";
        return $"Couldn't reach the server at {RelayUrl} within {seconds} seconds{detail}. "
               + "Check the address, and that the server is running and reachable.";
    }

    private bool ExpirePendingJoin()
    {
        if (!IsJoinTimedOut) return false;
        var reason = JoinTimedOutReason();
        DiagnosticLog.Warn($"[Multiplayer] Gave up joining after {JoinDeadlineMs / 1000}s (reached relay={joinReachedRelay}).");
        LeaveSession();
        SessionEndReason = reason;
        LobbyChanged?.Invoke();
        return true;
    }

    private void EndFailedRoomConnection(Exception? failure)
    {
        if (IsLan && !IsHost && peerEnteredInstance) LeavePeerStay();
        else if (running && Plugin.Game.World.Map.IsInInstance) Plugin.Game.Leave();
        LeaveSessionInternal(notifyOthers: false);
        SessionEndReason = failure is RelaySessionRejectedException refused
            ? PracticeFault.Refused.WithDetail(refused.Message switch
            {
                "session full" => "房间已满，请等待空位。",
                "pull in progress" => "本轮已经开始，暂时只接受原队员自动重连。请等待房主返回大厅后再加入。",
                "banned from room" => "房主已禁止本次加入，请联系房主确认。",
                "session not found" => "房间不存在或已关闭，请向房主索取新密钥。",
                _ => "无法加入该房间，请向房主索取当前的小队密钥。"
            })
            : PracticeFault.Relay.Message;
        LobbyChanged?.Invoke();
    }

    // Disconnected captures the instance so an event from a replaced client can be told apart.
    private void WireRelay(IRelayConnection client)
    {
        // Reconnects share a session. A leave and a new join must retire even
        // callbacks already queued by the previous connection.
        var session = Session;
        client.MessageReceived += (message, host, id, peer) => OnMessageReceivedOffThread(session, message, host, id, peer);
        client.PeersRemoved += removed => OnMessageReceivedOffThread(session, new RelayRemovedPeers(removed), false, 0, Guid.Empty);
        var framework = Plugin.Framework;
        client.Disconnected += failure => framework.Run(() => HandleDisconnect(client, failure));
    }

    public void LeaveSession() => LeaveSessionInternal(notifyOthers: true);

    private void LeaveSessionInternal(bool notifyOthers)
    {
        ClearResurrectionOffers(endPull: true);
        if (SessionCode != null)
            DiagnosticLog.Info($"[Multiplayer] Leaving session (was {(IsHost ? "host" : "peer")}, notifyOthers={notifyOthers}).");
        var pending = reconnectClient;
        reconnectClient = null;
        pending?.Dispose();
        reconnecting = false;
        ReconnectAttempt = 0;
        disconnectedSinceMs = null;
        hostFallbacks.Clear();
        relayHostRetryAtMs = null;
        relayHostRetries = 0;
        joinRedirected = false;
        directRoomGuest = false;
        projectRelayRoom = false;
        SettleHostBeforeExit();
        if (IsHost) Plugin.Game.PartyMemberKilled -= OnPartyMemberKilledHost;

        // Dispose only after the SessionEnded send completes, or it usually aborts before
        // reaching the wire. notifyOthers is false when reacting to someone else's
        // SessionEnded, to avoid a cascade.
        if (notifyOthers && relay is { IsConnected: true } activeRelay)
        {
            MpMessage ended = new SessionEndedMessage(MyPeerId);
            if (stream != null) ended = stream.Number(ended);
            _ = activeRelay.SendAsync(ended).ContinueWith(_ => activeRelay.Dispose());
        }
        else
            relay?.Dispose();
        relay = null;
        lanEndpoint = null;
        lanTicket = null;
        stream = null;
        StopRoomMapping();
        Embedded.Stop();

        running = false;
        peerEntryQueued = false;
        endAfterPeerEntry = null;
        SessionCode = null;
        RelayUrl = null;
        everHeardFromHost = false;
        ConnectionError = null;
        SessionEndReason = null;
        RunEndReason = null;
        roomCombat?.Dispose();
        roomCombat = null;
        feeds.Clear();
        localRotation.Dispose();
        remoteMeter = null;
        remoteEnmity.Clear();
        peerBriefings.Clear();
        RoomJob = 0;
        announcedClassJob = 0;
        localAppearance = null;
        appearanceRefresh = 0;
        currentRoomRun = null;
        warnedBadScenarioIndex = null;
        peerConnectionIds.Clear();
        bannedPeers.Clear();
        pendingRelayUnbans.Clear();
        Session = new MultiplayerSession();
        replay?.Clear();
        replay = null;
        peerNatives?.Uninstall();
        peerNatives = null;
        recorder?.Uninstall();
        recorder = null;
        hostRunParams = null;
        hostTargets = null;
        pendingEntered = null;
        hostStageSetFor = null;
        peerRunParams = null;
        peerEnteredInstance = false;
        peerRunStarted = false;
        peerRunStartPending = false;
        hostClockAtStart = null;
        pingClock = null;
        eventClockSynced = false;
        clockRoundTrips.Clear();
        earlyPackets.Clear();
        peerLastSeenMs.Clear();
        peerLastHelloMs.Clear();
        deferredLeaveMs.Clear();
        peerLatencyMs.Clear();
        pingsSentMs.Clear();
        answeredPingMs.Clear();
        peerStatuses.Clear();
        warnedStalePeers.Clear();
        pingTimer = 0f;
        pendingStartResponses = null;
        startCheckId = Guid.Empty;
        startCheckFailures.Clear();
        StartCheckFailureReason = null;
        startWait.Cancel();
        hostChecking = false;
        startCheckReplyWaited = null;
        startCheckTimer = 0f;
        debugBotControlled = false;
        ResetLiveSeatAi();
        aiReplayStateSent = false;
        endSentReturnedToInn = false;
        RestoreOwnScenarioSettings();
        StopDebugBotReplay();
    }

    public void Dispose()
    {
        LeaveSession();
        if (gameEventsSubscribed)
        {
            if (ReferenceEquals(Plugin.Game.RoomMarkers, this)) Plugin.Game.RoomMarkers = null;
            Plugin.Game.LastRunReady -= PublishRunReport;
            Plugin.Game.OwnerReset -= OnOwnerReset;
            Plugin.Game.InstanceExited -= OnInstanceExited;
            Natives.UserActions.Acted -= OnActed;
            Plugin.Game.World.Announced -= SendAnnouncement;
            gameEventsSubscribed = false;
        }
    }

    // ---- Reconnection ---------------------------------------------------

    // No attempt limit: "Leave session" is always the user's way out.
    private void BeginReconnect()
    {
        if (SessionCode == null || RelayUrl == null || reconnecting) return;
        DiagnosticLog.Info("[Multiplayer] Connection lost, beginning reconnect loop.");
        reconnecting = true;
        ReconnectAttempt = 0;
        reconnectDueMs = NowMs + (IsLan ? 150 : (long)ReconnectBackoff[0].TotalMilliseconds);
    }

    // On Time rather than a timer task, so a test's virtual clock paces it too.
    private void TickReconnect()
    {
        if (!reconnecting || reconnectClient != null || NowMs < reconnectDueMs) return;
        if (SessionCode is not { } code || RelayUrl is not { } url) return;
        reconnectClient = CreateRelay();
        DiagnosticLog.Info($"[Multiplayer] Reconnect attempt {ReconnectAttempt + 1}.");
        _ = AttemptReconnectAsync(reconnectClient, url, code);
    }

    private async Task AttemptReconnectAsync(IRelayConnection client, string relayUrl, string sessionCode)
    {
        var framework = Plugin.Framework;
        WireRelay(client);
        // HandleDisconnect ignores a client not yet installed as `relay`, so the
        // failure is captured here.
        Exception? failure = null;
        client.Disconnected += e => failure = e;
        await client.ConnectAsync(relayUrl, sessionCode, relayAccessToken).ConfigureAwait(false);
        _ = framework.Run(() => FinishReconnectAttempt(client, sessionCode, failure));
    }

    private void FinishReconnectAttempt(IRelayConnection client, string sessionCode, Exception? failure)
    {
        // Leaving disposes the pending socket immediately. Its completion may still
        // be queued after the next room has already begun its own reconnect.
        if (!ReferenceEquals(reconnectClient, client) || ExpirePendingJoin()) return;
        reconnectClient = null;
        var connected = client.IsConnected;
        DiagnosticLog.Info($"[Multiplayer] Reconnect attempt {ReconnectAttempt + 1}: {(connected ? "succeeded" : "failed")}.");

        if (!connected && projectRelayRoom && !RelayClient.IsTransientConnectFailure(failure))
        {
            client.Dispose();
            EndFailedRoomConnection(failure);
            return;
        }
        if (!connected && failure is RelaySessionRejectedException rejected)
        {
            // The relay says the session doesn't exist (it most likely restarted); retrying
            // the same code can never succeed.
            client.Dispose();
            DiagnosticLog.Warn("[Multiplayer] Relay rejected reconnection.");
            var wasHost = IsHost;
            var wasJoining = !IsHost && !everHeardFromHost;
            if (directRoomGuest || Embedded.IsRunning) { EndFailedRoomConnection(rejected); return; }
            if (running && Plugin.Game.World.Map.IsInInstance) Plugin.Game.Leave();
            LeaveSessionInternal(notifyOthers: false);
            SessionEndReason = rejected.Message == "banned from room"
                ? "You were banned from the session by the host."
                : wasJoining
                    ? rejected.Message switch
                    {
                        "session not found" => $"There's no session {sessionCode} on this server. Check the code, or ask the host for a new one.",
                        "session full" => $"Session {sessionCode} is full.",
                        _ => $"The server refused to join session {sessionCode} ({rejected.Message}).",
                    }
                    : wasHost
                        ? $"The relay lost this session ({rejected.Message}) -- start a new one."
                        : $"The relay lost this session ({rejected.Message}) -- ask the host to start a new one.";
            LobbyChanged?.Invoke();
            return;
        }

        if (!connected)
        {
            client.Dispose();
            ReconnectAttempt++;
            reconnectDueMs = NowMs + (IsLan ? Math.Min(1000, 250 * ReconnectAttempt) :
                (long)ReconnectBackoff[Math.Min(ReconnectAttempt, ReconnectBackoff.Length - 1)].TotalMilliseconds);
            return;
        }
        relay = client;
        reconnecting = false;
        ReconnectAttempt = 0;
        disconnectedSinceMs = null;
        DiagnosticLog.Info("[Multiplayer] Reconnected to session.");
        lastHostMessageMs = NowMs;
        ConnectionError = null;
        // The poses sent meanwhile went with the link.
        lastSelfPose = null;
        lastRoles = null;
        // Re-registering with the host resumes a running scenario the same way a late join does.
        if (!IsHost)
        {
            helloAcknowledged = false;
            helloRetryTimer = 0;
            _ = SendHelloAsync(relay, NewHello(LocalClassJob));
            if (IsLan) ownershipNatives = null;
        }
        else
        {
            foreach (var peerId in pendingRelayUnbans) _ = relay.ModerateAsync("unban", peerId);
            // The drop lost the pings in flight; nobody fell behind on those.
            foreach (var peerId in answeredPingMs.Keys.ToList()) answeredPingMs[peerId] = PingClockMs();
            // Ping at once: a peer that joined while we were away has heard nothing from us and soon
            // takes the session for gone (IsSessionNotFound), and the stream picks up from the ping.
            pingTimer = PingIntervalSeconds;
        }
        pendingRelayUnbans.Clear();
        LobbyChanged?.Invoke();
    }

    // ---- Role claiming ----------------------------------------------------

    public void ClaimRole(PartyRole role)
    {
        if (relay == null || LobbyLocked) return;
        if (IsHost) ApplyClaim(MyPeerId, role);
        else _ = Send(new ClaimRoleMessage(MyPeerId, role));
    }

    public void ReleaseRole()
    {
        if (relay == null || LobbyLocked) return;
        if (IsHost) ApplyRelease(MyPeerId);
        else _ = Send(new ReleaseRoleMessage(MyPeerId));
    }

    // False unless a connected peer, whose own Game.Reset() would only clear their local view.
    public bool RequestReset()
    {
        if (IsHost || relay is not { IsConnected: true }) return false;
        _ = Send(new ResetRequestMessage(MyPeerId, Session.PullId));
        return true;
    }

    // False unless a connected peer, whose own Game.Leave() would leave the host simulating for a
    // torn-down world: the host ends the run for the whole group (LeaveRequestMessage);
    // LeaveSession disconnects just this client.
    public bool RequestLeaveInstance()
    {
        if (IsHost || relay is not { IsConnected: true }) return false;
        _ = Send(new LeaveRequestMessage(MyPeerId));
        return true;
    }

    private void ApplyClaim(Guid peerId, PartyRole role)
    {
        if (LobbyLocked || !Session.Names.ContainsKey(peerId)) return;
        if (Session.ClaimedBy.TryGetValue(role, out var holder) && holder != peerId)
        {
            DiagnosticLog.Info($"[Multiplayer] Rejected role claim: {Session.NameOf(peerId)} wanted {role}, already held by {Session.NameOf(holder)}.");
            return;
        }
        // Rejected rather than kicked, so it self-resolves once the peer updates.
        if (IsVersionMismatched(peerId))
        {
            DiagnosticLog.Warn($"[Multiplayer] Rejected role claim from {Session.NameOf(peerId)} -- plugin build mismatch.");
            return;
        }
        foreach (var r in Session.ClaimedBy.Where(kv => kv.Value == peerId).Select(kv => kv.Key).ToList())
            Session.ClaimedBy.Remove(r);
        Session.ClaimedBy[role] = peerId;
        DiagnosticLog.Info($"[Multiplayer] {Session.NameOf(peerId)} claimed {role}.");
        BroadcastLobbyState();
    }

    public bool IsVersionMismatched(Guid peerId) => !RoomAlias.Verified(Session.Builds.GetValueOrDefault(peerId));

    private void ApplyRelease(Guid peerId)
    {
        if (LobbyLocked) return;
        foreach (var r in Session.ClaimedBy.Where(kv => kv.Value == peerId).Select(kv => kv.Key).ToList())
            Session.ClaimedBy.Remove(r);
        DiagnosticLog.Info($"[Multiplayer] {Session.NameOf(peerId)} released their role.");
        BroadcastLobbyState();
    }

    // ---- Host-side roster management ----------------------------------------

    // Lobby only. The previous holder is unseated, not swapped.
    public void AssignRole(Guid peerId, PartyRole role)
    {
        if (!IsHost || LobbyLocked || !Session.Names.ContainsKey(peerId)) return;
        if (IsVersionMismatched(peerId))
        {
            DiagnosticLog.Warn($"[Multiplayer] Not assigning {role} to {Session.NameOf(peerId)} -- plugin build mismatch.");
            return;
        }
        if (Session.ClaimedBy.TryGetValue(role, out var holder) && holder != peerId)
        {
            Session.ClaimedBy.Remove(role);
            DiagnosticLog.Info($"[Multiplayer] Host unseated {Session.NameOf(holder)} from {role} to assign it to {Session.NameOf(peerId)}.");
        }
        foreach (var r in Session.ClaimedBy.Where(kv => kv.Value == peerId).Select(kv => kv.Key).ToList())
            Session.ClaimedBy.Remove(r);
        Session.ClaimedBy[role] = peerId;
        DiagnosticLog.Info($"[Multiplayer] Host assigned {role} to {Session.NameOf(peerId)}.");
        BroadcastLobbyState();
    }

    public void UnassignRole(Guid peerId)
    {
        if (!IsHost || LobbyLocked) return;
        ApplyRelease(peerId);
    }

    // By stable per-install PeerId, with the name for the ban list. A banned client's messages
    // are dropped and the kick repeated (see DispatchCore); a plain kick leaves the way back open.
    private readonly Dictionary<Guid, string> bannedPeers = new();
    // Unbans made while disconnected; the relay keeps its own ban list, so they're sent on reconnect.
    private readonly HashSet<Guid> pendingRelayUnbans = new();
    public IReadOnlyDictionary<Guid, string> BannedPeers => bannedPeers;

    public void KickPeer(Guid peerId) => RemoveByHost(peerId, ban: false);
    public void BanPeer(Guid peerId) => RemoveByHost(peerId, ban: true);

    private void RemoveByHost(Guid peerId, bool ban)
    {
        if (!IsHost || peerId == MyPeerId || relay == null) return;
        var who = Session.NameOf(peerId);
        DiagnosticLog.Info($"[Multiplayer] Host {(ban ? "banned" : "kicked")} {who} ({peerId}).");
        if (ban) bannedPeers[peerId] = who;
        _ = Send(new KickMessage(peerId, ban));
        // The relay closes their connection too, so a client that ignores the KickMessage is
        // still out, and a banned one can't come back under this identity or address.
        _ = relay.ModerateAsync(ban ? "ban" : "kick", peerId);
        RemovePeer(peerId);
    }

    public void UnbanPeer(Guid peerId)
    {
        if (!IsHost || !bannedPeers.Remove(peerId, out var who)) return;
        if (relay is { IsConnected: true }) _ = relay.ModerateAsync("unban", peerId);
        else pendingRelayUnbans.Add(peerId);
        DiagnosticLog.Info($"[Multiplayer] Host unbanned {who} ({peerId}).");
        LobbyChanged?.Invoke();
    }

    // Both the display summary and the overrides themselves: a peer's own code reads them too
    // (IScenario.RunInstanceEvents), so the host's choices have to reach it.
    public void PublishScenarioSettings(IScenario? scenario)
    {
        if (!IsHost) return;
        var overrides = scenario is { SupportsMultiplayer: true } ? scenario.SettingsOverrides : null;
        var lines = ScenarioSettingsSummary.Describe(overrides);
        var json = ScenarioSettingsSync.Serialize(overrides);
        if (lines.SequenceEqual(Session.ScenarioSettings) && json == Session.ScenarioSettingsJson) return;
        Session.ScenarioSettings = lines;
        Session.ScenarioSettingsJson = json;
        BroadcastLobbyState();
    }

    // Peer-only: the host's overrides for the selected scenario, applied to our own instance of
    // them. Ours are put back when the session ends, so a lobby can't leave its debug knobs
    // behind on someone's solo settings.
    private string? appliedScenarioSettingsJson;
    private (object Target, string Json)? scenarioSettingsBackup;

    private void ApplyHostScenarioSettings()
    {
        if (IsHost) return;
        var json = Session.ScenarioSettingsJson;
        if (json == appliedScenarioSettingsJson) return;
        if (string.IsNullOrEmpty(json) || TryResolveScenario()?.SettingsOverrides is not { } overrides) return;
        if (scenarioSettingsBackup is not { } backup || !ReferenceEquals(backup.Target, overrides))
        {
            RestoreOwnScenarioSettings();
            if (ScenarioSettingsSync.Serialize(overrides) is { } ownJson) scenarioSettingsBackup = (overrides, ownJson);
        }
        appliedScenarioSettingsJson = json;
        ScenarioSettingsSync.Apply(overrides, json);
    }

    private void RestoreOwnScenarioSettings()
    {
        appliedScenarioSettingsJson = null;
        if (scenarioSettingsBackup is not { } backup) return;
        scenarioSettingsBackup = null;
        DiagnosticLog.Info($"[Multiplayer] Restoring our own {backup.Target.GetType().Name} settings.");
        ScenarioSettingsSync.Apply(backup.Target, backup.Json);
    }

    // Mirrors the main-window selection pre-start so the lobby can name it.
    internal void SelectRoomScenario(string id)
    {
        if (!InSession || !IsHost || !IsConnected || LobbyLocked)
            throw new InvalidOperationException("仅房主可在准备期间修改副本。");
        var duty = ProjectRoomDuty.ListedDuties.FirstOrDefault(item => item.Id == id)
            ?? throw new InvalidOperationException("请选择房间支持的副本和阶段。");
        PublishSelectedScenario(RoomChoice(duty));
    }

    private void MatchRoomJob()
    {
        if (!Session.Started && RoomJob != 0 && TryResolveScenario() is { } scenario &&
            scenario is not (RoomDragonsongRun or IRoomCombatScenario { AllowsJobOverride: true }))
        {
            RoomJob = 0;
            AnnounceOwnJobIfChanged();
        }
    }

    public void PublishSelectedScenario(IScenario? scenario)
    {
        if (!IsHost || LobbyLocked || scenario == null) return;
        var index = WireIndex(scenario);
        if (index < 0 || index == Session.ScenarioIndex) return;
        Session.ScenarioIndex = index;
        Session.RoomPhase = null;
        Session.ScenarioSettings.Clear();
        Session.ScenarioSettingsJson = null;
        StartCheckFailureReason = null;
        RunEndReason = null;
        MatchRoomJob();
        BroadcastLobbyState();
        var game = Plugin.Game;
        if (ChoiceDuty(scenario) != null && game.Mode == SessionMode.Host && game.Zone != null && game.Zone != scenario.Phase.Zone)
            game.Leave();
    }

    // Drops the peer from the roster entirely, unlike ApplyRelease.
    private void RemovePeer(Guid peerId)
    {
        DropResurrectionOffer(peerId);
        var participated = Session.RoleOf(peerId) != null;
        var who = Session.NameOf(peerId);
        DiagnosticLog.Info($"[Multiplayer] Removing {who} ({peerId}) from the session (running={running}).");
        foreach (var r in Session.ClaimedBy.Where(kv => kv.Value == peerId).Select(kv => kv.Key).ToList())
            Session.ClaimedBy.Remove(r);
        Session.Names.Remove(peerId);
        localCombatClients.Remove(peerId);
        ownerCombatPeers.Remove(peerId);
        waitingForCombat.Remove(peerId);
        stream?.Forget(peerId);
        Session.Builds.Remove(peerId);
        Session.Jobs.Remove(peerId);
        Session.Appearances.Remove(peerId);
        Session.DebugBots.Remove(peerId);
        Session.ProtectedPlayers.Remove(peerId);
        peerConnectionIds.Remove(peerId);
        peerLastSeenMs.Remove(peerId);
        peerLastHelloMs.Remove(peerId);
        deferredLeaveMs.Remove(peerId);
        peerLatencyMs.Remove(peerId);
        answeredPingMs.Remove(peerId);
        peerStatuses.Remove(peerId);
        warnedStalePeers.Remove(peerId);
        CancelChangedLobbyCheck();
        // A missing party member usually dooms the mechanic; Tick() broadcasts the end once
        // ActiveScenario clears.
        if (running && (!IsLan || participated) && Plugin.Game.World.Map.IsInInstance)
        {
            DiagnosticLog.Info($"[Multiplayer] Ending the run because {who} left mid-fight.");
            Plugin.Game.Leave();
        }
        BroadcastLobbyState();
    }

    // A job only reaches the roster on a Hello, so a lobby job change needs re-announcing.
    private byte announcedClassJob;
    private PartyAppearance? localAppearance;
    private float appearanceRefresh;

    // Only read native draw state on the framework thread in a direct lobby. A
    // reconnect during a run must keep the same look as the frozen roster.
    private void RefreshLocalAppearance(float elapsed, bool initial = false)
    {
        if (!IsLan || !initial && (LobbyLocked || (appearanceRefresh -= elapsed) > 0)) return;
        appearanceRefresh = 1f;
        var next = Natives.BattleCharas.ReadPartyAppearance();
        if (next is not { Valid: true } || !initial && next == localAppearance) return;
        localAppearance = next;
        if (IsHost)
        {
            Session.Appearances[MyPeerId] = next;
            if (!initial && MyClaimedRole != null) BroadcastLobbyState();
        }
        else if (!initial)
        {
            helloAcknowledged = false;
            helloRetryTimer = 0;
            Transmit(NewHello(LocalClassJob));
        }
    }

    private void AnnounceOwnJobIfChanged()
    {
        var job = LocalClassJob;
        if (Session.Started || job == 0 || job == announcedClassJob) return;
        announcedClassJob = job;
        if (IsHost)
        {
            if (Session.JobOf(MyPeerId) != job) CancelChangedLobbyCheck();
            Session.Jobs[MyPeerId] = job;
            BroadcastLobbyState();
            return;
        }
        helloAcknowledged = false;
        helloRetryTimer = 0;
        Transmit(NewHello(job));
    }

    // A Hello is the peer's only way into the roster and can be lost; retried until a lobby
    // state comes back naming us.
    private const float HelloRetrySeconds = 2f;
    private bool helloAcknowledged;
    private float helloRetryTimer;

    private void ResendHelloUntilAcknowledged(float deltaSeconds)
    {
        if (IsHost || helloAcknowledged) return;
        helloRetryTimer += deltaSeconds;
        if (helloRetryTimer < HelloRetrySeconds) return;
        helloRetryTimer = 0f;
        DiagnosticLog.Info("[Multiplayer] No lobby state with our Hello yet, re-sending Hello.");
        Transmit(NewHello(LocalClassJob));
    }

    // A roster sent before a rename cannot acknowledge the new Hello.
    private void NoteHelloAcknowledged()
    {
        if (Session.Names.ContainsKey(MyPeerId) && (IsVersionMismatched(Session.HostId) || IsVersionMismatched(MyPeerId)))
        {
            helloAcknowledged = true;
            return;
        }
        if (helloAcknowledged || Session.Names.GetValueOrDefault(MyPeerId) != DisplayName || Session.JobOf(MyPeerId) != LocalClassJob ||
            Session.DebugBots.Contains(MyPeerId) != debugBotControlled) return;
        helloAcknowledged = true;
        DiagnosticLog.Info("[Multiplayer] Host's lobby state now names us -- Hello acknowledged.");
    }

    internal bool CanSetRoomAiBonuses => InSession && IsHost && IsConnected && !IsReconnecting && !PreparingRoomMapping;
    internal bool CanProtectMySeat => InSession && IsConnected && !IsReconnecting && MyClaimedRole != null &&
        (IsHost || !IsVersionMismatched(Session.HostId));
    internal bool MySeatProtected => MyClaimedRole is { } role && Session.Protects(role);

    internal bool CanAdjustLimitBreak => CanProtectMySeat && running && Session.Started &&
        Session.PullId != Guid.Empty && Plugin.Game.ZoneReady &&
        (IsHost ? Plugin.Game.Mode == SessionMode.Host : PeerInRun && Plugin.Game.Mode == SessionMode.Peer);

    internal void RequestLimitBreak(RoomLimitBreakChange change)
    {
        if (!CanAdjustLimitBreak || IsHost || MyClaimedRole is not { } role)
            throw new InvalidOperationException("请先选择站位，等待房间同步完成。");
        _ = Send(new ClaimRoleMessage(MyPeerId, role) { Pull = Session.PullId, LimitBreak = change });
    }

    internal bool SetMyProtection(bool enabled)
    {
        if (!CanProtectMySeat || MyClaimedRole is not { } role) return false;
        if (IsHost) SetSeatProtection(MyPeerId, role, enabled);
        else _ = Send(new ClaimRoleMessage(MyPeerId, role) { Pull = Session.PullId, PersonalProtection = enabled });
        return true;
    }

    private void SetSeatProtection(Guid peer, PartyRole role, bool enabled)
    {
        if (!IsHost || peer == Guid.Empty || Session.RoleOf(peer) != role) return;
        if (peer == Session.HostId)
        {
            Session.Invincible = enabled;
            if (enabled && Plugin.Game.Mode == SessionMode.Host) Plugin.Game.ApplyPracticeProtection();
        }
        else if (enabled)
        {
            Session.ProtectedPlayers.Add(peer);
            if (Plugin.Game.Mode == SessionMode.Host) Plugin.Game.World.Party.Get(role)?.ReleasePracticeControl();
        }
        else Session.ProtectedPlayers.Remove(peer);
        BroadcastLobbyState();
    }

    internal void SetRoomAiBonuses(AiBonusSettings settings)
    {
        if (!CanSetRoomAiBonuses) throw new InvalidOperationException("联机 AI 增益仅限已连接的房主设置。");
        Plugin.Config.SaveAiBonuses(settings);
        Session.AiBonuses = Plugin.Config.ReadAiBonuses();
        BroadcastLobbyState();
    }

    internal void BroadcastLobbyState()
    {
        TagBotSeats();
        LobbyChanged?.Invoke();
        _ = Send(LobbyMessage());
    }

    private LobbyStateMessage LobbyMessage() => Session.ToMessage() with
    {
        OpeningSeconds = running && !hostScenarioStarted ? Plugin.Game.Opening?.Remaining : null,
        Clock = HostRunClock(), Checking = IsStartCheckPending, LiveSeatAi = liveSeatAi && Session.Started,
        SeatAiRevisions = seatRevisions.Count == 0 ? null : new Dictionary<Guid, Guid>(seatRevisions),
    };

    // Null until the host's own run has had its first tick, so a broadcast while the start is
    // queued can't hand out the idle clock, nor the zero it reads before that tick.
    private RunClockState? HostRunClock()
    {
        if (!IsHost || !running || !hostScenarioStarted || Plugin.Game.ActiveScenario is null) return null;
        var world = Plugin.Game.World;
        var context = currentRoomRun is IRoomScaledEncounter or RoomTrainingScenario or Scenarios.Umad.UmadRun ? world.DamageContext : null;
        return new RunClockState(EventClockNow(), averageFrameSeconds, world.Teaching.RunId, Plugin.Game.LastRun?.OpeningCountdownDue)
        {
            EncounterGeneration = context?.Generation, EncounterPhase = context?.Phase
        };
    }

    private float EventClockNow()
    {
        var game = Plugin.Game;
        if (game.Paused || eventClockStampedAt == 0 || game.Events.Elapsed != eventClockAtStamp)
            return game.Events.Elapsed;
        return eventClockAtStamp + (float)Time.GetElapsedTime(eventClockStampedAt).TotalSeconds * game.ClockRate;
    }

    private void StampEventClock()
    {
        var game = Plugin.Game;
        if (game.Paused) return;
        eventClockStampedAt = Time.GetTimestamp();
        eventClockAtStamp = game.Events.Elapsed;
    }

    // ---- Starting the scenario ---------------------------------------------

    // Also printed to chat: by the time it matters everyone is back in the inn and the window
    // may be closed.
    public string? RunEndReason { get; private set; }

    internal void AnnounceRunEnded(string reason)
    {
        RunEndReason = reason;
        DiagnosticLog.Warn($"[Multiplayer] Run ended: {reason}");
        Core.DiagnosticLog.Warn($"Run ended -- {reason}");
        LobbyChanged?.Invoke();
    }

    private void AbortStart(string reason)
    {
        DiagnosticLog.Warn($"[Multiplayer] Refusing the host's start: {reason}.");
        _ = Send(new StartAbortMessage(MyPeerId, reason, Session.PullId));
        AnnounceRunEnded($"you couldn't start: {reason}");
    }

    // The preconditions Game.ZoneIn/StartScenario enforce, checked up front so a failure is reported
    // instead of a silent no-op. A claimed tank role must be on a tank job: bot mitigation picks
    // ability ids off the seat's job.
    private string? CheckOwnStartReadiness() => CheckOwnStartReadiness(out _);

    private string? CheckOwnStartReadiness(out string? settling)
    {
        if (Natives.Zone.StartBlockedReason(out settling) is { } blocked) return blocked;
        var resolved = TryResolveScenario();
        if (MyClaimedRole == null) return "请先选择队伍位置";
        if (IsLan && !IsHost && resolved is IRoomCombatScenario && PeerCombatRuntime == null)
            return "本机战斗模块尚未就绪，请稍后重新准备。";
        if (IsVersionMismatched(Session.HostId) || IsVersionMismatched(MyPeerId)) return "请确认与房主使用同一版本";
        if (Session.JobOf(MyPeerId) != LocalClassJob) return "正在同步联机职业，请稍后重试";
        if (Session.Names.GetValueOrDefault(MyPeerId) != DisplayName) return "正在同步联机角色名，请稍后重试";
        if (SupportsSeatAi(resolved) && !OwnAiConfirmed) return "正在同步个人 AI 托管，请稍后重试";
        if (resolved != null && ProjectRoomDuty.FromWire(Session.ScenarioIndex) != null &&
            Plugin.Game.Zone is { } zone && zone != resolved.Phase.Zone) return "正在退出上一个场地，请稍后重试";
        if (resolved is IRoomCombatScenario { AllowsJobOverride: false, RequiredLevel: var reqLevel })
        {
            if (RoomJob > 0)
                return $"该副本联机需使用当前已装备的 {reqLevel} 级职业，请将房间职业切回「当前职业」。";
            var local = Natives.BattleCharas.LocalPlayer;
            if (local.Level != reqLevel)
                return $"{ProjectRoomDuty.FromWire(Session.ScenarioIndex)?.Title} 需要当前装备的 {reqLevel} 级战斗职业，当前为 {local.Level} 级。请切换职业后重试。";
        }
        else if (RoomJob > 0 && resolved is not (RoomDragonsongRun or IRoomCombatScenario { AllowsJobOverride: true }))
            return "该场地入口请使用当前职业。";
        if (MyClaimedRole is { } role && role.IsTank())
        {
            var jobId = LocalClassJob;
            if (!PartyPresets.SkipRoleForJob(jobId).IsTank())
                return "queued as a tank role but not on a tank job";
        }
        return null;
    }

    // Doesn't start immediately: every claimed peer first confirms readiness
    // (StartCheckMessage), so a peer who isn't in an inn fails loudly here rather than
    // silently seconds later.
    public void StartScenario(ScenarioSelection? selection, Moniqi.Control.Protocol.DragonsongTarget[]? dragonsongTargets = null)
    {
        if (!IsHost || relay == null || LobbyLocked) return;
        if (!IsConnected)
        {
            DiagnosticLog.Warn("[Multiplayer] Cannot start: not connected to the relay.");
            return;
        }
        if (MyClaimedRole == null)
        {
            DiagnosticLog.Warn("[Multiplayer] Cannot start: host has not claimed a role.");
            return;
        }
        if (selection is not { Scenario: { } selectedScenario } || !CanHost(selectedScenario))
        {
            DiagnosticLog.Warn("[Multiplayer] Cannot start: no multiplayer-supported scenario is selected in the main window.");
            return;
        }
        // A region with no strats leaves SelectedStrat at -1, which a debug-bot peer would index with.
        if (selection.Strat is not { } strat)
        {
            DiagnosticLog.Warn("[Multiplayer] Cannot start: no strat available for the selected scenario/region.");
            return;
        }
        // Starting anyway would drop whatever the slot layout can't seat, giving the host a run
        // they didn't set up.
        if (selectedScenario.SettingsConflicts is { Count: > 0 } conflicts)
        {
            foreach (var conflict in conflicts)
                DiagnosticLog.Warn($"[Multiplayer] Cannot start: {conflict}");
            return;
        }
        var scenarioIndex = WireIndex(selectedScenario);
        if (scenarioIndex < 0) return;
        Session.ScenarioIndex = scenarioIndex;
        Session.SelectedAi = selectedScenario switch
        {
            Scenarios.Tea.TeaRun => 0,
            Scenarios.Tea.P3AlexanderPrime.TeaP3AlexanderPrimeScenario tea => tea.OpeningId == Scenarios.Tea.TeaControlDuty.P3Cn ? 1 : 0,
            _ => strat
        };
        Session.SelectedWaymark = selectedScenario switch
        {
            Scenarios.Umad.UmadRun => Scenarios.Umad.UmadControlDuty.Waymark,
            Scenarios.Tea.TeaRun => Scenarios.Tea.TeaZone.CnWaymark,
            _ => selection.Waymark
        };
        hostSeed = selection.Seed;
        hostTargets = selectedScenario is RoomDragonsongRun or Scenarios.Fru.Encounter.FruEncounterScenario
            ? dragonsongTargets?.Select(t => t.Copy()).ToArray() : null;
        // ApplyClaim already rejects these; this closes the race.
        if (Session.ClaimedBy.Values.Any(IsVersionMismatched))
        {
            StartCheckFailureReason = "无法开始 · 请确认所有已占位成员的插件版本一致。";
            DiagnosticLog.Warn("[Multiplayer] Cannot start: one or more claimed players have an unverified or different plugin build.");
            LobbyChanged?.Invoke();
            return;
        }

        Natives.Zone.EndSpeedBuffs();
        if (CheckOwnStartReadiness(out var settling) is { } ownReason)
        {
            if (settling != null)
            {
                if (StartWaitingOn == null) DiagnosticLog.Info($"[Multiplayer] Start waiting for {settling} to settle.");
                var targets = hostTargets;
                startWait.Hold(settling, () => StartScenario(selection, targets));
                StartCheckFailureReason = null;
                LobbyChanged?.Invoke();
                return;
            }
            startWait.Cancel();
            StartCheckFailureReason = $"无法开始 · {ownReason}";
            DiagnosticLog.Info($"[Multiplayer] Cannot start: {ownReason}.");
            LobbyChanged?.Invoke();
            return;
        }

        startWait.Cancel();
        StartCheckFailureReason = null;
        RunEndReason = null;
        startCheckFailures.Clear();
        startCheckTimer = 0f;
        startCheckId = Guid.NewGuid();
        pendingStartResponses = Session.ClaimedBy.Values.Where(id => id != MyPeerId).ToHashSet();
        // Don't wait out the full timeout for someone already known gone.
        foreach (var peerId in pendingStartResponses.ToList())
        {
            if (!IsPeerStale(peerId)) continue;
            startCheckFailures[peerId] = "disconnected";
            pendingStartResponses.Remove(peerId);
        }
        DiagnosticLog.Info($"[Multiplayer] Start requested -- waiting on readiness from: {string.Join(", ", pendingStartResponses.Select(Session.NameOf))}.");
        BroadcastLobbyState();
        if (pendingStartResponses == null) return;
        _ = Send(new StartCheckMessage(startCheckId));
        LobbyChanged?.Invoke();

        if (pendingStartResponses is { Count: 0 }) FinishStartCheck();
    }

    private void AnswerStartCheck(float deltaSeconds)
    {
        if (startCheckReplyWaited is not { } waited) return;
        waited += deltaSeconds;
        Natives.Zone.EndSpeedBuffs();
        var reason = CheckOwnStartReadiness(out var settling);
        if (settling != null && waited < StartCheckReplyMaxWaitSeconds)
        {
            if (startCheckReplyWaited == 0f) DiagnosticLog.Info($"[Multiplayer] Start check: waiting for {settling} to settle before answering.");
            startCheckReplyWaited = waited;
            return;
        }
        startCheckReplyWaited = null;
        StartCheckFailureReason = reason == null ? null : $"无法开始 · {reason}";
        _ = Send(new StartCheckResponseMessage(MyPeerId, reason == null, reason, startCheckId));
        LobbyChanged?.Invoke();
    }

    // The caller publishes the new roster and the unlocked state together.
    private void CancelChangedLobbyCheck()
    {
        if (!IsStartCheckPending && StartWaitingOn == null) return;
        startWait.Cancel();
        pendingStartResponses = null;
        startCheckId = Guid.Empty;
        startCheckFailures.Clear();
        StartCheckFailureReason = "无法开始 · 房间成员或设置已变化，请确认后重新开始。";
        DiagnosticLog.Info("[Multiplayer] Start check cancelled after a lobby change.");
    }

    private void FinishStartCheck()
    {
        if (!IsStartCheckPending) return;
        if (MyClaimedRole == null || Session.JobOf(MyPeerId) != LocalClassJob || Session.NameOf(MyPeerId) != DisplayName ||
            !OwnAiConfirmed || Session.ClaimedBy.Values.Any(IsVersionMismatched))
        {
            CancelChangedLobbyCheck();
            BroadcastLobbyState();
            return;
        }
        pendingStartResponses = null;
        startCheckId = Guid.Empty;
        if (startCheckFailures.Count > 0)
        {
            var summary = string.Join(", ", startCheckFailures.Select(kv => $"{Session.NameOf(kv.Key)} ({kv.Value})"));
            StartCheckFailureReason = $"无法开始 · {summary}";
            DiagnosticLog.Info($"[Multiplayer] Start check failed: {StartCheckFailureReason}");
            BroadcastLobbyState();
            return;
        }
        DiagnosticLog.Info("[Multiplayer] Start check passed -- starting the scenario.");
        ActuallyStartScenario();
    }

    private void ActuallyStartScenario()
    {
        if (MyClaimedRole is not { } myRole || TryResolveScenario(entering: true) is not { } scenario)
        {
            BroadcastLobbyState();
            return;
        }
        var networkRoles = Session.ClaimedBy.Where(kv => kv.Value != MyPeerId).Select(kv => kv.Key).ToHashSet();
        if (IsLan && scenario is IRoomCombatScenario &&
            Session.ClaimedBy.Values.Any(owner => owner != MyPeerId && !localCombatClients.Contains(owner)))
        {
            StartCheckFailureReason = "有队员的战斗模块尚未就绪，请该队员重新连接后再准备。";
            BroadcastLobbyState();
            return;
        }
        DiagnosticLog.Info($"[Multiplayer] Host starting '{scenario.Name}' as {myRole}. Network roles: {string.Join(", ", networkRoles.Select(r => $"{r}={Session.NameOf(Session.ClaimedBy[r])}"))}.");

        // Locks the lobby, and gives the peers the run's scenario, strat and waymark before they enter.
        ClearResurrectionOffers(endPull: true);
        Session.PullId = Guid.NewGuid();
        ResetLiveSeatAi();
        Session.Started = true;
        if (relay is LanRoomConnection lan) lan.LimitToPull(stream!.PingFields().Received);
        ReserveLocalSeats(scenario);
        // Only fallback seats require a host-side manual input adapter.
        liveSeatAi = SupportsSeatAi(scenario) && (AssistedDragonsongInput != null ||
            ownerCombatPeers.Count > 0 && ownerCombatPeers.Count == networkRoles.Count);
        if (scenario is RoomDragonsongRun dragonsong)
        {
            dragonsong.ConfigureTargets(hostTargets);
            Session.RoomPhase = dragonsong.Phase.Name;
            dragonsong.PhaseReached += phase =>
            {
                Session.RoomPhase = phase.Name;
                BroadcastLobbyState();
            };
        }
        else if (scenario is Scenarios.Umad.UmadRun umad) Session.RoomPhase = umad.Phase.Name;
        else if (scenario is Scenarios.Fru.Encounter.FruEncounterScenario fru)
        {
            fru.ConfigureTargets(hostTargets);
            Session.RoomPhase = "Preparing";
            fru.PhaseEntered += phase =>
            {
                Session.RoomPhase = phase.ToString();
                BroadcastLobbyState();
            };
        }
        _ = Send(LobbyMessage());

        warnedStalePeers.Clear();
        aiReplayStateSent = false;
        endSentReturnedToInn = false;
        hostScenarioStarted = false;
        var nowMs = NowMs;
        foreach (var peerId in Session.ClaimedBy.Values)
            if (peerId != MyPeerId)
                peerLastSeenMs[peerId] = nowMs;
        Plugin.Game.PartyMemberKilled += OnPartyMemberKilledHost;
        // scenario.Run schedules the Ai against every role; this lets it move the host's own
        // character.
        if (debugBotControlled)
        {
            DiagnosticLog.Info("[Multiplayer] Host: debug-bot mode active for own character this run.");
            DebugBotControl.Enabled = true;
        }
        running = true;
        if (scenario is Scenarios.Top.TopRun top && Plugin.Config?.TopP5Mlm == true)
            top.PrepareP5Strategy(Scenarios.Top.P5.TopP5Strategy.Mlm);
        var p = new RunScenarioParams(scenario, new LobbyPartyProvider(this, isPeer: false), Session.SelectedAi, Session.SelectedWaymark, hostSeed ?? NextSeed());
        hostRunParams = p;
        pendingEntered = networkRoles.Select(r => Session.ClaimedBy[r]).ToHashSet();
        enterTimer = 0f;
        hostStageSetFor = null;
        recorder ??= PacketRecorder.Install();
        if (IsLan) recorder.BeginLanPull();
        _ = Send(new EnterMessage(Session.PullId));
        var zone = scenario.Phase.Zone;
        if (Plugin.Game.Zone == zone && Plugin.Game.Mode == SessionMode.Host)
            PrepareRoomRun(p, OnHostStageSet);
        else
            Plugin.Game.ZoneIn(zone, SessionMode.Host, refusal =>
            {
                if (!running || !ReferenceEquals(hostRunParams, p)) return;
                if (refusal != null) OnHostStartResolved(refusal);
                else PrepareRoomRun(p, OnHostStageSet);
            });
        LobbyChanged?.Invoke();
    }

    // The first stage of a stay is each client's own; the run, and every later stage, is recorded.
    private void OnHostStageSet(string? refusal)
    {
        if (!running) return;
        if (refusal != null)
        {
            OnHostStartResolved(refusal);
            return;
        }
        recorder?.TagSeats(Plugin.Game.World.Party, Session.ClaimedBy);
        TagBotSeats();
        if (Plugin.Game.World.Waymarks.Edited) recorder?.RecordWaymarks(Plugin.Game.World.Waymarks.Current);
        if (IsLan && recorder != null)
        {
            recorder.Recording = true;
            recorder.RecordOpening(Plugin.Game.World);
            PublishLanScene(opening: true);
        }
        hostStageSetFor = 0f;
    }

    // Peers only hear Start once the host's own run exists.
    private void OnHostStartResolved(string? refusal)
    {
        // Ended while the start was queued.
        if (!running) return;
        if (refusal != null)
        {
            DiagnosticLog.Warn($"[Multiplayer] Host's own start was refused: {refusal}.");
            StartCheckFailureReason = $"无法开始 · {refusal}";
            if (Plugin.Game.World.Map.IsInInstance) Plugin.Game.Leave();
            // Any lobby broadcast made while the start was queued carried Started.
            BroadcastRunEnded(returnedToInn: true);
            return;
        }
        recorder?.TagSeats(Plugin.Game.World.Party, Session.ClaimedBy);
        TagBotSeats();
    }

    // On the run's first tick, when its clock reads what a peer syncs to. Ahead of the run's
    // packets: a peer sets its own run up first, as this host did before sending them.
    private void AnnounceStart()
    {
        lastRoles = null;
        announcedCountdownDue = Plugin.Game.LastRun?.OpeningCountdownDue;
        _ = Send(LobbyMessage());
        _ = Send(new StartMessage(HostRunClock(), Session.PullId));
        FlushPackets(force: true);
        if (IsLan) PublishLanScene(opening: false);
    }

    // Starting from zero would leave this run behind the host's by the host's load time plus the
    // travel time. It also runs ahead of the host by our poses' own delay (the trip back, plus
    // about a host frame since the host applies poses after that frame's hit checks), so the host
    // judges our character in step with its own bots. Compared at this frame's clock stamp,
    // taken just after the Game.Tick that Events.Elapsed describes.
    private void SyncClockToHost()
    {
        if (hostClockAtStart is not { } clock || eventClockSynced) return;
        eventClockSynced = true;
        roomPingFilter.Reset();
        pullMinimumOneWay = float.PositiveInfinity;
        lastClockPingMs = long.MinValue;
        var game = Plugin.Game;
        var (target, oneWay, poseLead) = HostClockTarget(clock, hostClockReceivedAt);
        peerPresentationFloor = 0;
        peerPoseLead = poseLead;
        ApplyCountdown(clock, poseLead);
        var advance = target - game.Events.Elapsed;
        game.Events.Advance(advance);
        DiagnosticLog.Info($"[Multiplayer] Peer: run clock {(advance > 0f ? $"moved up {advance * 1000f:F0} ms" : "left as is")}: the host's time plus a {poseLead * 1000f:F0} ms lead (Start sent {clock.EventClock:F3}s into the host's run, {oneWay * 1000f:F0} ms one-way, {clock.FrameSeconds * 1000f:F1} ms host frame).");
    }

    // Queued pongs include time spent waiting behind other packets. Use a recent
    // low RTT for the clock only. Room details still show the actual last sample.
    private void ObserveClockLatency(float? milliseconds)
    {
        if (milliseconds is not (>= 0 and <= 4000)) return;
        clockRoundTrips.Enqueue(milliseconds.Value);
        if (clockRoundTrips.Count > 12) clockRoundTrips.Dequeue();
    }

    private float ClockOneWay(bool combat) => combat && clockRoundTrips.Count > 0
        ? clockRoundTrips.Min() / 2000f
        : NetGuard.Clamp(peerStatuses.GetValueOrDefault(MyPeerId)?.LatencyMs ?? 0f, 0f, 4000f) / 2000f;

    // A long frame can drain a newer ping against the previous frame's time.
    // Confirm a new lower delay and either direction of clock correction twice.
    internal sealed class RoomPingFilter
    {
        private double previousOffset = double.PositiveInfinity;
        private double confirmedOffset = double.PositiveInfinity;
        private float previousError;

        internal void Reset()
        {
            previousOffset = confirmedOffset = double.PositiveInfinity;
            previousError = 0;
        }

        internal float Correction(double offset, float error)
        {
            // The two monotonic clocks have unrelated origins. Only a change
            // in their offset measures extra time in the host-to-guest queue.
            confirmedOffset = Math.Min(confirmedOffset, Math.Max(previousOffset, offset));
            previousOffset = offset;
            error += (float)Math.Clamp(offset - confirmedOffset, 0, MaxBehindMs / 1000d);
            var confirmed = error > 0 ? Math.Max(0, Math.Min(error, previousError))
                : Math.Min(0, Math.Max(error, previousError));
            previousError = error;
            return confirmed;
        }
    }

    private const float ClockCatchUpSeconds = 0.1f;
    private (RunClockState Clock, long ReceivedAt, long SentAtMs)? pingClock;

    private void CatchUpClockToHost()
    {
        if (pingClock is not { } ping || !eventClockSynced) return;
        pingClock = null;
        var game = Plugin.Game;
        if (game.RoomClockHeld || ping.Clock.RunId != hostClockAtStart?.RunId || !float.IsFinite(ping.Clock.EventClock)) return;
        if (ping.SentAtMs <= lastClockPingMs) return;
        lastClockPingMs = ping.SentAtMs;
        var (target, _, lead) = HostClockTarget(ping.Clock, ping.ReceivedAt);
        peerPresentationFloor = PeerEncounterTime ?? 0;
        peerPoseLead = lead;
        ApplyCountdown(ping.Clock, lead);
        var advance = target - game.Events.Elapsed;
        if (game.ActiveScenario is IRoomCombatScenario)
        {
            var offset = Time.GetElapsedTime(0, ping.ReceivedAt).TotalSeconds - ping.SentAtMs / 1000d;
            advance = roomPingFilter.Correction(offset, advance);
            game.PeerClockDelay = advance < -ClockCatchUpSeconds ? -advance : 0;
        }
        if (advance < ClockCatchUpSeconds) return;
        game.Events.Advance(advance);
        DiagnosticLog.Info($"[Multiplayer] Peer: run clock caught up {advance * 1000f:F0} ms to the host's.");
    }

    // The host's run time as this frame's stamp sees it, plus our lead (see SyncClockToHost).
    private (float Target, float OneWay, float PoseLead) HostClockTarget(RunClockState clock, long receivedAt)
    {
        var hostClock = NetGuard.Clamp(clock.EventClock, 0f, NetGuard.MaxRoomClockSeconds);
        var combat = Plugin.Game.ActiveScenario is IRoomCombatScenario;
        var oneWay = ClockOneWay(combat);
        if (combat && clockRoundTrips.Count > 0)
        {
            // A long backlog can occupy the entire rolling window. It should
            // never count a second time as network transit or pose lead.
            oneWay = pullMinimumOneWay = Math.Min(pullMinimumOneWay, oneWay);
        }
        var hostFrame = NetGuard.Clamp(clock.FrameSeconds, 0f, MaxFrameSampleSeconds);
        var poseLead = oneWay + (hostFrame > 0f ? hostFrame : 1f / 60f);
        // A remote pose benefits from a small lead. An entire long network
        // round trip must not move countdowns and personal actions seconds ahead.
        if (combat) poseLead = Math.Min(.2f, poseLead);
        var target = hostClock + oneWay + poseLead + (float)Time.GetElapsedTime(receivedAt, eventClockStampedAt).TotalSeconds;
        return (target, oneWay, poseLead);
    }

    // A peer's copy of a host actor as it spawns: its entity id here, and the host's.
    internal event Action<uint, uint>? ActorReplayed;

    // Names for the puppets: every role claimed by someone else, the host's included from a
    // peer's side.
    internal Dictionary<PartyRole, NetworkSeat> ClaimedRoleSeats() =>
        Session.ClaimedBy.Where(kv => kv.Value != MyPeerId)
            .ToDictionary(kv => kv.Key, kv => new NetworkSeat(Session.NameOf(kv.Value), Session.JobOf(kv.Value))
            {
                Appearance = IsLan ? Session.Appearances.GetValueOrDefault(kv.Value) : null
            });

    // After every seating and roster change. A seat nobody claimed is the host's bot.
    private void TagBotSeats()
    {
        var party = Plugin.Game.World.Party;
        foreach (var role in Enum.GetValues<PartyRole>())
            if (party.Get(role) is SimNetworkPuppet puppet)
                puppet.BotDriven = Session.ClaimedBy.TryGetValue(role, out var player) ? Session.DebugBots.Contains(player) : !IsHost;
            else if (IsHost && party.Get(role) is SimPartyNpc { SimulatedWalk: { } walk } bot &&
                Session.ClaimedBy.TryGetValue(role, out var owner) && (UsesLiveSeat(owner) || DelegatedSeat(owner)))
            {
                if (UsesLiveSeat(owner) || OwnerCombat(owner)) ApplySeatControl(bot, owner);
                walk.RelayForcedMove = move => RelaySeatForce(bot, move);
            }
    }

    internal int RoomJob { get; private set; }
    private byte LocalClassJob => RoomJob > 0 ? (byte)RoomJob : PracticeJobOverride.Current is { Active: true, OriginalJob: > 0 } original
        ? (byte)original.OriginalJob : Natives.BattleCharas.LocalPlayer.ClassJob;
    internal void SelectRoomJob(int job)
    {
        var scenario = TryResolveScenario();
        var level = (scenario as IRoomCombatScenario)?.RequiredLevel ?? 90;
        if (!InSession || LobbyLocked ||
            job < 0 || job != 0 && !Core.Combat.PracticeJobProfile.TryGet((uint)job, level, out _))
            throw new InvalidOperationException($"请在房间准备期间选择可用的 {level} 级练习职业。");
        if (job != 0 && scenario is not (RoomDragonsongRun or IRoomCombatScenario { AllowsJobOverride: true }))
            throw new InvalidOperationException("本副本使用当前已装备的职业。");
        RoomJob = job;
        if (!IsHost) { helloAcknowledged = false; helloRetryTimer = 0; }
        AnnounceOwnJobIfChanged();
    }

    private (Core.Native.Interfaces.IBattleCharaProxy Actor, uint Entity, uint Original, uint Encounter)? peerEdenHealth;

    private void SyncPeerHealth100(CombatJobSync equipment)
    {
        RestorePeerEdenHealth();
        if (IsHost || PeerCombatRuntime != null || MyClaimedRole is not { } role) return;
        var actor = Natives.BattleCharas.LocalPlayer;
        if (!actor.Exists || actor.Level != 100 || actor.Health == 0) return;
        uint hp = LobbyPartyProvider.PeerMaxHealth100(actor.ClassJob, role, equipment);
        var original = actor.MaxHealth;
        if (hp != original && actor.TrySetEdenPlayerMaxHealth(actor.EntityId, original, hp))
            peerEdenHealth = (actor, actor.EntityId, original, hp);
    }

    private void RestorePeerEdenHealth()
    {
        if (peerEdenHealth is not { } saved) return;
        peerEdenHealth = null;
        if (saved.Actor.Exists && saved.Actor.EntityId == saved.Entity && saved.Actor.MaxHealth == saved.Encounter)
            saved.Actor.TrySetEdenPlayerMaxHealth(saved.Entity, saved.Encounter, saved.Original);
    }

    internal Action<byte, Action<string?>>? PrepareCombatJob { get; set; }
    private void PrepareRoomRun(RunScenarioParams parameters, Action<string?> ready)
    {
        var pull = Session.PullId;
        bool Current() => running && Session.PullId == pull &&
            ReferenceEquals(IsHost ? hostRunParams : peerRunParams, parameters);
        if (!Current()) return;
        void Seat() => Plugin.Game.PrepareRun(parameters, refusal => { if (Current()) ready(refusal); }, Current,
            hostSuppliesOpening: IsLan && !IsHost);
        if (parameters.Scenario is IRoomCombatScenario { RequiredLevel: 100 })
        {
            void FinishEden()
            {
                SyncPeerHealth100(parameters.Scenario is ICombatEncounter100 encounter
                    ? encounter.GearContract : CombatJobSync.Level100Item735V1);
                Seat();
            }
            if (PracticeJobOverride.Current?.Active == true && PrepareCombatJob != null)
            {
                var curSession = Session;
                PrepareCombatJob(0, error =>
                {
                    if (!Current() || !ReferenceEquals(Session, curSession) || !ReferenceEquals(currentRoomRun, parameters.Scenario)) return;
                    if (error != null) ready(error);
                    else FinishEden();
                });
                return;
            }
            FinishEden();
            return;
        }
        var numbers = parameters.Scenario is IRoomCombatScenario { RequiredLevel: 80 or 90 };
        if (!numbers && RoomJob == 0 && PracticeJobOverride.Current?.Active != true) { Seat(); return; }
        var session = Session;
        var job = session.JobOf(MyPeerId);
        if (PrepareCombatJob == null || job == 0 || job != LocalClassJob)
        { ready("房间职业尚未同步，请重新确认职业后开始。"); return; }
        PrepareCombatJob(!numbers && RoomJob == 0 ? (byte)0 : job, error =>
        {
            if (!Current() || !ReferenceEquals(Session, session) || !ReferenceEquals(currentRoomRun, parameters.Scenario)) return;
            if (error != null) ready(error);
            else Seat();
        });
    }

}
