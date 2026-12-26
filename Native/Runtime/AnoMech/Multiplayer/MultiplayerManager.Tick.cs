using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Multiplayer;

public sealed partial class MultiplayerManager
{
    // ---- Per-frame tick (framework thread; see Plugin.OnFrameworkUpdate) ----

    // Local end-of-run bookkeeping only; doesn't touch the relay, session or roster.
    private void EndHostRunLocally()
    {
        running = false;
        if (relay is LanRoomConnection lan) lan.LimitToPull(null);
        ClearResurrectionOffers(endPull: true);
        ResetLiveSeatAi();
        feeds.Clear();
        hostRunParams = null;
        roomCombat?.Dispose();
        roomCombat = null;
        currentRoomRun = null;
        Session.RoomPhase = null;
        pendingEntered = null;
        hostStageSetFor = null;
        DebugBotControl.Enabled = false;
        Plugin.Game.PartyMemberKilled -= OnPartyMemberKilledHost;
        Session.Started = false; // or the Start button stays disabled
    }

    // Tick()'s edge trigger fires once per run (hostScenarioStarted), so a Reset followed by
    // a separate Leave relies on OnInstanceExited for the Leave half.
    //
    // returnedToInn is caller-supplied: Leave()/Reset() do their work in a deferred
    // Framework.Run callback, so IsInInstance read right after Leave() still says true.
    private void BroadcastRunEnded(bool returnedToInn, string? reason = null)
    {
        FlushPackets(force: true);
        SettleHostBeforeExit();
        EndHostRunLocally();
        _ = Send(LobbyMessage());
        DiagnosticLog.Info($"[Multiplayer] Run ended (ReturnedToInn={returnedToInn}) -- broadcasting EndMessage.");
        _ = Send(new EndMessage(ReturnedToInn: returnedToInn, Reason: reason, Pull: Session.PullId));
        if (reason != null) AnnounceRunEnded(reason);
        endSentReturnedToInn = returnedToInn;
        LobbyChanged?.Invoke();
    }

    // The stay's last end went out with ReturnedToInn, so the zone going away says nothing new.
    private bool endSentReturnedToInn;

    // The stay is over, however it ended: the natives go back to the real ones. On the host this
    // follows the teardown, which peers still need; a peer's own leave path lifts its natives
    // before the teardown (LeavePeerStay), and this catches the zone going away under it.
    private void OnInstanceExited()
    {
        if (IsHost)
        {
            FlushPackets(force: true);
            recorder?.Uninstall();
            recorder = null;
            if (endSentReturnedToInn) return;
            BroadcastRunEnded(returnedToInn: true);
            return;
        }
        ClearResurrectionOffers(endPull: true);
        localRotation.Dispose();
        ClearSeatWalk();
        lastFollowedEdenPhase = null;
        RestorePeerEdenHealth();
        replay?.Clear();
        replay = null;
        peerNatives?.Uninstall();
        peerNatives = null;
        peerEnteredInstance = false;
        peerRunStarted = false;
    }

    // Subscribed on first Tick (Plugin.Game isn't set at field-init time); the
    // handlers gate on IsHost.
    private bool gameEventsSubscribed;

    private void SubscribeGameEventsOnce()
    {
        if (gameEventsSubscribed) return;
        gameEventsSubscribed = true;
        Plugin.Game.RoomMarkers = this;
        Plugin.Game.InstanceExited += OnInstanceExited;
        Plugin.Game.OwnerReset += OnOwnerReset;
        Plugin.Game.LastRunReady += PublishRunReport;
        Natives.UserActions.Acted += OnActed;
        Plugin.Game.World.Announced += SendAnnouncement;
    }

    private void SendAnnouncement(string text)
    {
        if (IsHost && stream != null) _ = Send(new AnnouncementMessage(text));
    }

    // A peer heard from after its held leave came back (pongs arrive every ping); one that
    // stays silent for the stale timeout really left.
    private void ConfirmDeferredLeaves()
    {
        var now = NowMs;
        foreach (var (peerId, heldAt) in deferredLeaveMs.ToList())
        {
            if (peerLastSeenMs.GetValueOrDefault(peerId, long.MinValue) > heldAt)
            {
                deferredLeaveMs.Remove(peerId);
                continue;
            }
            if (now - heldAt < PeerStaleTimeoutMs) continue;
            DiagnosticLog.Info($"[Multiplayer] {Session.NameOf(peerId)} stayed silent after their held leave -- removing them.");
            RemovePeer(peerId);
        }
    }

    // Under sustained relay congestion use fewer frames for the same ordered
    // events. Forced moves, feedback, resets and other ordering barriers still
    // flush immediately. Local play and mechanics-only sessions are unchanged.
    private const float PacketSendInterval = 1f / 60f;
    private float sincePacketSend = PacketSendInterval;
    private int roomBatchMs;
    private long nextSceneAt;

    private void PublishLanScene(bool opening)
    {
        if (recorder is not { Recording: true } source || Session.PullId == Guid.Empty) return;
        nextSceneAt = NowMs + 2000;
        FlushPackets(force: true);
        var world = Plugin.Game.World;
        if (source.CaptureScene(world, opening, includeOpeningSeats: opening && pendingEntered == null &&
            Plugin.Game.Opening is { Ready: true } prepared && ReferenceEquals(prepared.Parameters, hostRunParams)) is { } scene)
            _ = Send(new GamePacketsMessage([scene]) { Pull = Session.PullId, HostTime = world.Events.Elapsed });
    }

    private void RefreshRoomBatchInterval()
    {
        roomBatchMs = 0;
        // LAN writers shed obsolete motion independently. A slow guest must
        // not increase the event interval on all seven connections.
        if (IsLan || !Session.Started || Plugin.Game.ActiveScenario is not IRoomCombatScenario) return;
        foreach (var peer in Session.ClaimedBy.Values)
        {
            if (peer == MyPeerId) continue;
            var delay = Math.Max(peerLatencyMs.GetValueOrDefault(peer), PingsBehindMs(peer));
            if (delay >= 1500) { roomBatchMs = 100; return; }
            if (delay >= 650) roomBatchMs = 50;
        }
    }

    private void FlushPackets(bool force = false)
    {
        if (recorder is not { } r) return;
        var log = Plugin.Game.World.Raidboss;
        var journal = Plugin.Game.World.SimEvents.Meter.Act;
        bool publishMeter = hostScenarioStarted && Session.PullId != Guid.Empty && journal.HasRoomHits;
        if (!r.HasPending && !log.HasRoomEvents && !publishMeter) return;
        if (!force && sincePacketSend < Math.Max(PacketSendInterval, roomBatchMs / 1000f)) return;
        sincePacketSend = 0f;
        var packets = r.Drain();
        var events = log.DrainRoom(Session.PullId, r.ActorOf);
        var time = Plugin.Game.World.Events.Elapsed;
        foreach (var batch in PacketBatches(packets, events, Session.PullId, time))
            _ = Send(publishMeter ? batch with { Practice = journal.DrainRoom() } : batch);
        while (publishMeter && journal.DrainRoom() is { } tail)
            _ = Send(new GamePacketsMessage([]) { Pull = Session.PullId, HostTime = time, Practice = tail });
    }

    // A slow frame can contain several waves of effects. Send all actors before
    // the raid log which refers to them, within the receiver's per-message cap.
    internal static IEnumerable<GamePacketsMessage> PacketBatches(List<GamePacket> packets, RoomEvents? events, Guid pull, float time)
    {
        const int limit = NetGuard.MaxPacketsPerMessage;
        for (var offset = 0; ; offset += limit)
        {
            var last = packets.Count - offset <= limit;
            var batch = packets.Count <= limit ? packets : packets.GetRange(offset, Math.Min(limit, packets.Count - offset));
            yield return new GamePacketsMessage(batch, last ? events : null) { Pull = pull, HostTime = time };
            if (last) yield break;
        }
    }

    // Zone loads take seconds on a slow client; past this the run is called off.
    private const float EnterTimeoutSeconds = 30f;

    // As Game.EnterAndStart waits after seating: the doppels stand on every client before the
    // run talks to them.
    private const float StageSettleSeconds = 2f;

    private void TickHostEntry(float deltaSeconds)
    {
        if (!running || hostRunParams is not { } p || pendingEntered is not { } pending) return;
        enterTimer += deltaSeconds;
        var missingHostSeats = IsLan && hostStageSetFor != null && !Plugin.Game.World.Party.RoomSeatsPresent;
        if (pending.Count > 0 || missingHostSeats)
        {
            if (enterTimer < EnterTimeoutSeconds) return;
            var names = missingHostSeats ? "房主" : string.Join(", ", pending.Select(Session.NameOf));
            DiagnosticLog.Warn($"[Multiplayer] {names} didn't enter the zone within {EnterTimeoutSeconds:F0}s -- calling the run off.");
            if (Plugin.Game.World.Map.IsInInstance) Plugin.Game.Leave();
            BroadcastRunEnded(returnedToInn: true, IsLan
                ? $"{names} 的场景或角色在 {EnterTimeoutSeconds:F0} 秒内未就绪，请确认队友已进场并重新准备。"
                : $"{names} didn't make it into the zone");
            return;
        }
        if (hostStageSetFor is not { } settled) return;
        hostStageSetFor = settled + deltaSeconds;
        if (hostStageSetFor < StageSettleSeconds) return;
        pendingEntered = null;
        hostStageSetFor = null;
        if (Plugin.Game.Opening is { } opening && ReferenceEquals(opening.Parameters, p))
        {
            if (IsLan) recorder?.RecordOpeningBotPositions(Plugin.Game.World);
            opening.Ready = true;
            FlushPackets(force: true);
            LobbyChanged?.Invoke();
            return;
        }
        // What the stage sent goes ahead of the Start; everything after it is the run's.
        FlushPackets(force: true);
        recorder!.Recording = true;
        DiagnosticLog.Info("[Multiplayer] Host: everyone is in -- starting the run.");
        Plugin.Game.StartRoomScenario(p, () => running && ReferenceEquals(hostRunParams, p), OnHostStartResolved);
    }

    public void Tick(float deltaSeconds)
    {
        if (deltaSeconds is > 0f and < MaxFrameSampleSeconds)
            averageFrameSeconds += (deltaSeconds - averageFrameSeconds) * FrameSmoothing;
        sincePacketSend += deltaSeconds;
        StampEventClock();
        SubscribeGameEventsOnce();
        if (ExpirePendingJoin()) return;
        if (IsLan && running) ObserveRoomSigns();
        DrainPendingMessages();
        TickRoomMapping();
        TickResurrectionOffers();
        if (Plugin.Game.Mode == Core.Game.SessionMode.Local) TickBriefings(false);
        TickReconnect();

        if (projectRelayRoom && IsHostConnecting)
        {
            if (RelayHostExpired) ExpireRelayHost();
            else if (relayHostRetryAtMs is { } due && NowMs >= due) StartHostConnection();
            return;
        }
        // Before the IsConnected return below: this is the relay-down case.
        if (IsHost && disconnectedSinceMs is { } since && running && Plugin.Game.World.Map.IsInInstance
            && NowMs - since > PeerStaleTimeoutMs)
        {
            DiagnosticLog.Warn($"[Multiplayer] Disconnected from the relay for over {PeerStaleTimeoutMs / 1000}s while running -- leaving the zone myself (every peer has likely already given up waiting and left on their own).");
            Plugin.Game.Leave();
            SettleHostBeforeExit();
            EndHostRunLocally();
            disconnectedSinceMs = null;
            LobbyChanged?.Invoke();
        }

        if ((directRoomGuest || projectRelayRoom && !IsHost) && everHeardFromHost && disconnectedSinceMs is { } lost && NowMs - lost > PeerStaleTimeoutMs)
        {
            if (Plugin.Game.World.Map.IsInInstance) LeavePeerStay();
            LeaveSessionInternal(notifyOthers: false);
            SessionEndReason = Moniqi.Control.Protocol.PracticeFault.Disconnect.WithDetail("已与房主断开连接。请确认房间仍然开放，再粘贴小队密钥重连。");
            LobbyChanged?.Invoke();
            return;
        }
        // A virtual adapter can lose its route without closing the TCP socket.
        // Retry while the host still holds our seat, including a one-way loss.
        if (IsLan && !IsHost && everHeardFromHost && peerRunStarted && !peerRunStartPending &&
            relay is LanRoomConnection { IsConnected: true } stalled &&
            (SecondsSinceHostMessage > 3 || peerStatuses.GetValueOrDefault(MyPeerId)?.SecondsSinceLastSeen > 3))
        {
            peerStatuses.Remove(MyPeerId);
            HandleDisconnect(stalled, new TimeoutException("LAN heartbeat interrupted."));
        }
        if (relay is { IsConnected: true } && !TickLink(deltaSeconds)) return;
        TickRun(deltaSeconds);
        if (IsLan && running) TickRoomEmotes();
        if (IsLan && running && (IsHost ? hostStageSetFor != null || hostScenarioStarted ||
            Plugin.Game.Opening != null : peerEnteredInstance))
            Plugin.Game.World.Party.RememberRoomSeats(Session.PullId, IsHost);
    }

    private Guid restoringPull;
    private float restoringTime;

    // A seat can take several seconds to return. Order both edges with the
    // encounter packets so reconnects cannot miss a resume or reorder a hold.
    private void SetRoomClockHold(bool held)
    {
        var game = Plugin.Game;
        if (game.RoomClockHeld == held) return;
        game.RoomClockHeld = held;
        FlushPackets(force: true);
        _ = Send(new GamePacketsMessage([]) { Pull = Session.PullId, HostTime = game.Events.Elapsed, ClockHeld = held });
    }

    private void BindReadyRoomSeats()
    {
        var party = Plugin.Game.World.Party;
        if (!IsLan || !party.TakeReadyRoomBindings(Session.PullId)) return;
        if (IsHost) recorder?.TagSeats(party, Session.ClaimedBy);
        else peerNatives?.TagSeats(party, RemoteSeats());
    }

    // A missing native slot cannot safely settle damage. Hold the host's combat
    // clock while restoring that seat, without freezing the transport or zone.
    internal bool HostSeatsReady(float elapsed)
    {
        if (!IsLan || !IsHost || !running || !hostScenarioStarted || !Plugin.Game.ManualPulls) return true;
        if (restoringPull != Session.PullId)
        {
            restoringPull = Session.PullId;
            restoringTime = 0;
        }
        if (Plugin.Game.World.Party.ResumeHostSeats(Session.PullId, elapsed))
        {
            BindReadyRoomSeats();
            SetRoomClockHold(false);
            restoringTime = 0;
            return true;
        }
        SetRoomClockHold(true);
        restoringTime += elapsed;
        if (restoringTime >= 4 && ReturnToRoomOpening())
            AnnounceRunEnded("房主的队员模型未能恢复，已保留房间并返回开局。");
        return false;
    }

    private float? announcedCountdownDue;

    // What needs the link up: the Hello until it's answered, the ping cycle and the liveness it
    // checks, the lobby's start check. False once the session is over.
    private bool TickLink(float deltaSeconds)
    {
        RefreshLocalAppearance(deltaSeconds);
        AnnounceOwnJobIfChanged();
        ResendHelloUntilAcknowledged(deltaSeconds);

        if (IsHost)
        {
            RefreshRoomBatchInterval();
            pingTimer += deltaSeconds;
            // A host attack can end the countdown between heartbeats. Send the
            // revised deadline before the first combat packets leave this frame.
            var due = Plugin.Game.LastRun?.OpeningCountdownDue;
            if (IsLan && running && hostScenarioStarted && due != announcedCountdownDue ||
                pingTimer >= (Session.Started && Plugin.Game.ActiveScenario is IRoomCombatScenario ? .5f : PingIntervalSeconds))
            {
                announcedCountdownDue = due;
                pingTimer = 0f;
                SendPingAndRefreshStatuses();
            }

            if (pendingStartResponses is { Count: > 0 } pending)
            {
                startCheckTimer += deltaSeconds;
                if (startCheckTimer >= StartCheckTimeoutSeconds)
                {
                    DiagnosticLog.Info($"[Multiplayer] StartCheck timed out waiting on: {string.Join(", ", pending.Select(Session.NameOf))}.");
                    foreach (var peerId in pending)
                        startCheckFailures[peerId] = "no response";
                    FinishStartCheck();
                }
            }

            if (deferredLeaveMs.Count > 0) ConfirmDeferredLeaves();
            if (running && Plugin.Game.World.Map.IsInInstance) EndRunIfBehind();
        }
        else if (IsSessionNotFound)
        {
            DiagnosticLog.Warn($"[Multiplayer] No host responded within {NoHostFoundTimeoutMs / 1000}s of joining.");
            var reason = projectRelayRoom || directRoomGuest ? "房主没有应答，请确认房间仍然开放，再用最新密钥加入。" :
                         $"Reached the server, but no host answered in session {SessionCode}. "
                         + "Check the code, or ask the host whether their session is still up.";
            LeaveSession();
            SessionEndReason = reason;
            LobbyChanged?.Invoke();
            return false;
        }
        else if (IsHostStale)
        {
            // Only a host that vanished without a SessionEnded (crash, hard drop). IsInInstance
            // rather than running: the deferred zone entry may not have happened yet, and
            // Leave() assumes it has.
            DiagnosticLog.Warn($"[Multiplayer] Lost contact with the host (no message in {SecondsSinceHostMessage:F1}s, threshold {PeerStaleTimeoutMs / 1000}s) -- leaving.");
            if (running && Plugin.Game.World.Map.IsInInstance) LeavePeerStay();
            var room = projectRelayRoom || directRoomGuest;
            LeaveSession();
            SessionEndReason = room ? Moniqi.Control.Protocol.PracticeFault.Disconnect.Message : "Lost contact with the host.";
            LobbyChanged?.Invoke();
            return false;
        }

        if (IsHost)
        {
            if (startWait.Tick()) LobbyChanged?.Invoke();
        }
        else AnswerStartCheck(deltaSeconds);
        return true;
    }

    // The run goes on whether the link is up or not: what it sends meanwhile goes out once the
    // link is back (SessionStream).
    private void TickRun(float deltaSeconds)
    {
        if (!running) return;
        TrackOwnVelocity(deltaSeconds);
        TickManualSteering(deltaSeconds);

        if (IsHost)
        {
            if (Plugin.Game.ReturnDue && ReturnToRoomOpening()) return;
            if (hostScenarioStarted && restoringPull == Session.PullId && restoringTime > 0) return;
            if (IsLan && !hostScenarioStarted && hostRunParams != null && Plugin.Game.Opening is { } stage &&
                ReferenceEquals(stage.Parameters, hostRunParams) &&
                Plugin.Game.World.Party.RepairRoomSeats(Session.PullId, true, deltaSeconds))
            {
                recorder?.TagSeats(Plugin.Game.World.Party, Session.ClaimedBy);
                TagBotSeats();
            }
            BindReadyRoomSeats();
            TickHostEntry(deltaSeconds);
            if (Plugin.Game.ActiveScenario != null)
            {
                if (!hostScenarioStarted)
                {
                    hostScenarioStarted = true;
                    if (IsLan)
                        foreach (var owner in ownerCombatPeers) waitingForCombat.TryAdd(owner, NowMs);
                    AnnounceStart();
                }
            }
            else if (!hostScenarioStarted)
            {
                if (IsLan)
                {
                    TickRoomShields();
                    TickSeatViews();
                }
                if (IsLan && NowMs >= nextSceneAt) PublishLanScene(opening: true);
                if (Plugin.Game.Opening is { Ready: true } opening && ReferenceEquals(opening.Parameters, hostRunParams))
                {
                    FlushPackets();
                    BroadcastRoles();
                }
                return;
            }
            else
            {
                // Reset/Leave's deferred work is done by now, so IsInInstance is safe to read
                // here (see BroadcastRunEnded).
                BroadcastRunEnded(!Plugin.Game.World.Map.IsInInstance);
                return;
            }
            TickBriefings(true);
            roomCombat?.Tick();
            TickRoomShields();
            TickSeatViews();
            FlushSeatInputs();
            recorder?.RecordAfflictions(Plugin.Game.World.Party);
            FlushPackets();
            FlushRoomFeedback();
            if (IsLan && NowMs >= nextSceneAt) PublishLanScene(opening: false);
            if (!aiReplayStateSent) TrySendAiReplayState();
            SendMidRunUpdate();
            SendForcedMoves();
            BroadcastRoles();
        }
        else
        {
            if (!peerEnteredInstance) return; // this run's zone entry is still queued
            if (!Plugin.Game.World.Map.IsInInstance)
            {
                DiagnosticLog.Info("[Multiplayer] Peer's zone was unloaded out from under the run (IsInInstance went false) -- stopping locally.");
                running = false;
                StopDebugBotReplay();
                return;
            }
            if (IsLan && peerEnteredInstance && Plugin.Game.World.Party.RepairRoomSeats(Session.PullId, !peerRunStarted, deltaSeconds))
            {
                peerNatives?.TagSeats(Plugin.Game.World.Party, RemoteSeats());
                TagBotSeats();
            }
            BindReadyRoomSeats();
            replay?.Tick();
            DrainRoomMoves();
            ConfirmLanEntry();
            if (CanReportPreparation) PeerCombatRuntime?.ReportPeerStatusChanges();
            TickDebugBotReplay(deltaSeconds);
            SyncClockToHost();
            CatchUpClockToHost();
            CheckLanCombatSeat();
            TickRoomShields();
            TickRoomFeedback();
            RetrySeatAiRequest();
            TickSeatWalk(deltaSeconds);
            SendSelfPose();
        }
    }
}
