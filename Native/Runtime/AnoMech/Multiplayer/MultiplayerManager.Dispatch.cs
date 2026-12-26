using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using AnoMech.Core;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Game.Geometry;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Map;
using AnoMech.Core.SimObjects;
using AnoMech.Core.UserActions;
using AnoMech.Network;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using AnoMech.Scenarios;
using Moniqi.Control.Protocol;

namespace AnoMech.Multiplayer;

public sealed partial class MultiplayerManager
{
    // ---- Message pump -------------------------------------------------------

    // Queued and drained in Tick rather than one Framework.Run per message: Dalamud's task
    // scheduler doesn't run pending tasks in insertion order, and wire order matters.
    private readonly ConcurrentQueue<(MultiplayerSession Session, MpMessage Message, bool IsFromHost, uint SenderId, Guid SenderPeerId)> pendingMessages = new();
    private int pendingMessageCount;
    private long droppedQueuedMessages;

    private void OnMessageReceivedOffThread(MultiplayerSession session, MpMessage message, bool isFromHost, uint senderId, Guid senderPeerId)
    {
        if (!ReferenceEquals(session, Session)) return;
        if (Interlocked.Increment(ref pendingMessageCount) > NetGuard.MaxQueuedMessages)
        {
            Interlocked.Decrement(ref pendingMessageCount);
            if (Interlocked.Increment(ref droppedQueuedMessages) % 1000 == 1)
                DiagnosticLog.Warn($"[Multiplayer] Inbound queue is over {NetGuard.MaxQueuedMessages} deep -- dropping messages (total {Interlocked.Read(ref droppedQueuedMessages)}).");
            return;
        }
        pendingMessages.Enqueue((session, message, isFromHost, senderId, senderPeerId));
    }

    // A poses snapshot directly followed by another is skipped: under a bad connection they back
    // up and would replay as a burst. The packets never are: each is an event.
    private void DrainPendingMessages()
    {
        var budget = NetGuard.MaxMessagesPerDrain;
        while (budget-- > 0 && !peerRunStartPending && pendingMessages.TryDequeue(out var entry))
        {
            Interlocked.Decrement(ref pendingMessageCount);
            if (!ReferenceEquals(entry.Session, Session)) continue;
            if (entry.Message is RolesSnapshotMessage or SelfPoseMessage && pendingMessages.TryPeek(out var next) &&
                ReferenceEquals(next.Session, Session) && next.SenderPeerId == entry.SenderPeerId &&
                (IsLan ? entry.SenderId == next.SenderId && LanMotion.Of(entry.Message).SupersededBy(LanMotion.Of(next.Message))
                    : entry.Message is RolesSnapshotMessage pose && next.Message is RolesSnapshotMessage newer &&
                      newer.Pull == pose.Pull && newer.Frame >= pose.Frame))
                continue;
            if (!TakeFromStream(entry.Message, entry.SenderPeerId)) continue;
            Dispatch(entry.Message, entry.IsFromHost, entry.SenderId, entry.SenderPeerId);
        }
        // A job change or leave can already be queued behind the final ready reply.
        if (pendingStartResponses is { Count: 0 } && IsConnected && pendingMessages.IsEmpty)
            FinishStartCheck();
    }

    // The ReferenceEquals guard drops events from superseded clients, and a manual Leave
    // (which nulls `relay` first) never gets past it.
    private void HandleDisconnect(IRelayConnection source, Exception? failure)
    {
        if (!ReferenceEquals(relay, source)) return;
        source.Dispose();
        relay = null;
        // A LAN guest keeps its current prompt and any pending choice through
        // the short reconnect window. Leaving or changing pulls still clears it.
        if (!IsLan || IsHost || !PeerInRun) ClearResurrectionOffers();
        Interlocked.Exchange(ref helloSentMs, 0);
        if (IsLan && IsHost)
        {
            if (running && Plugin.Game.World.Map.IsInInstance) Plugin.Game.Leave();
            LeaveSessionInternal(notifyOthers: false);
            ConnectionError = PracticeFault.Listen.WithDetail(failure is System.Net.Sockets.SocketException
                { SocketErrorCode: System.Net.Sockets.SocketError.AddressNotAvailable } ? RoomGuide.Unavailable :
                "无法在指定 IP 上创建房间，请确认网络已连接且允许游戏联网。");
            DiagnosticLog.Warn($"[LAN] Listener stopped ({failure?.GetType().Name}).");
            LobbyChanged?.Invoke();
            return;
        }
        if (IsLan && failure is RelaySessionRejectedException)
        {
            EndFailedRoomConnection(failure);
            return;
        }
        if (IsHost && SessionCode == null && hostFallbacks.TryDequeue(out var next))
        {
            DiagnosticLog.Warn($"[Multiplayer] Couldn't host at {RelayUrl} ({failure?.Message}) -- trying {next}.");
            HostSessionCore(next);
            return;
        }
        if (!IsHost && !everHeardFromHost && !directRoomGuest && !projectRelayRoom && !joinRedirected && SessionCode != null
            && failure is RelaySessionRejectedException { MovedTo: { } movedTo } && RelayGroup.IsRelayAddress(movedTo))
        {
            DiagnosticLog.Info("[Multiplayer] Joining redirected session.");
            JoinSessionCore(movedTo, SessionCode, redirected: true);
            return;
        }
        if (IsHost && SessionCode == null && (Embedded.IsRunning || projectRelayRoom))
        {
            if (RelayHostExpired) { ExpireRelayHost(); return; }
            if (projectRelayRoom && RetryRelayHost(failure)) return;
            var reason = projectRelayRoom ? "暂时连不上房间服务，请稍后重试，或在高级选项中使用直连。" : "本机房间连接已中断，请重新创建房间。";
            LeaveSessionInternal(notifyOthers: false);
            ConnectionError = PracticeFault.Host.WithDetail(reason);
            LobbyChanged?.Invoke();
            return;
        }
        if (projectRelayRoom && !IsHost && !everHeardFromHost && !RelayClient.IsTransientConnectFailure(failure))
        {
            EndFailedRoomConnection(failure);
            return;
        }
        disconnectedSinceMs ??= NowMs;
        if (failure != null)
        {
            DiagnosticLog.Warn($"[Multiplayer] Disconnected: {(IsLan ? failure.GetType().Name : failure.Message)}");
            ConnectionError = directRoomGuest || projectRelayRoom || Embedded.IsRunning ? PracticeFault.Disconnect.Message : failure.Message;
        }
        else
        {
            DiagnosticLog.Info("[Multiplayer] Disconnected (no failure reported -- socket just closed).");
        }
        LobbyChanged?.Invoke();
        BeginReconnect();
    }

    // Others the relay removed alongside a ban (same address). They leave without a
    // SessionEnded, so without this the host would keep them seated. Queued with the messages,
    // so it lands after anything they sent before the ban and a late Hello can't re-seat them.
    private sealed record RelayRemovedPeers(IReadOnlyList<Guid> Removed) : MpMessage;

    private void Dispatch(MpMessage message, bool isFromHost, uint senderId, Guid senderPeerId)
    {
        // One bad message must not take down the tick.
        try
        {
            DispatchCore(message, isFromHost, senderId, senderPeerId);
        }
        catch (Exception e)
        {
            DiagnosticLog.Warn($"[Multiplayer] Error handling {message.GetType().Name}: {e}");
        }
    }

    // Host-only: the relay connection each peer was last heard on.
    private readonly Dictionary<Guid, uint> peerConnectionIds = new();

    // How long after a peer registers a leave is treated as having crossed that rejoin. Sized
    // for a network race, not for a player who joins and immediately leaves again.
    private const long RejoinGraceMs = 2000;

    // Host-driven state is applied only once this run's zone entry is done; outside one it would
    // act on the real inn.
    private bool PeerInRun => !IsHost && running && peerEnteredInstance && Plugin.Game.World.Map.IsInInstance;

    private bool CurrentLanReporter(PartyRole role, Guid pull, long life) =>
        running && pull != Guid.Empty && pull == Session.PullId &&
        Plugin.Game.World.Party.Get(role) is { } actor && actor.IsAlive() && actor.LifeRevision == life;

    private void DispatchCore(MpMessage message, bool isFromHost, uint senderId, Guid senderPeerId)
    {
        if (message is RelayRemovedPeers notice)
        {
            if (!IsHost) return;
            foreach (var peerId in notice.Removed)
            {
                if (!Session.Names.ContainsKey(peerId)) continue;
                DiagnosticLog.Info($"[Multiplayer] Relay removed {Session.NameOf(peerId)} ({peerId}) along with a banned player on the same network.");
                RemovePeer(peerId);
            }
            return;
        }
        if (message is IHostOnlyMessage && !isFromHost)
        {
            DiagnosticLog.Warn($"[Multiplayer] Dropped {message.GetType().Name} -- relay says it wasn't from the host.");
            return;
        }
        if (IsHost && message is IPeerMessage { PeerId: var claimedId })
        {
            // The relay stamps each message with the identity it derived from the sender's
            // secret, and RelayWire.Validate already refused a mismatch; checked again here.
            if (claimedId != senderPeerId)
            {
                DiagnosticLog.Warn($"[Multiplayer] Dropped {message.GetType().Name} claiming to be {Session.NameOf(claimedId)} ({claimedId}) from {senderPeerId}.");
                return;
            }
            if (peerConnectionIds.TryGetValue(claimedId, out var bound) && bound != senderId)
            {
                // A running LAN room admits only the original peer and stream.
                // Replacing its socket does not mean the player declined a raise.
                if (!IsLan) DropResurrectionOffer(claimedId);
                DiagnosticLog.Info($"[Multiplayer] {Session.NameOf(claimedId)} reconnected on connection #{senderId} (was #{bound}).");
            }
            peerConnectionIds[claimedId] = senderId;
            if (bannedPeers.ContainsKey(claimedId))
            {
                // Repeat the kick and the relay ban for a banned client that rejoins or never got it.
                if (message is HelloMessage)
                {
                    _ = Send(new KickMessage(claimedId, Banned: true));
                    _ = relay?.ModerateAsync("ban", claimedId);
                }
                return;
            }
        }
        if (!IsHost && isFromHost)
        {
            lastHostMessageMs = NowMs;
            if (!projectRelayRoom && !IsLan) everHeardFromHost = true;
        }


        switch (message)
        {
            case HelloMessage hello when IsHost:
            {
                if (!Session.Names.ContainsKey(hello.PeerId) && Session.Names.Count >= NetGuard.MaxSessionPeers)
                {
                    DiagnosticLog.Warn($"[Multiplayer] Ignoring Hello from {hello.PeerId} -- roster already holds {NetGuard.MaxSessionPeers} peers.");
                    break;
                }
                peerLastSeenMs[hello.PeerId] = NowMs;
                peerLastHelloMs[hello.PeerId] = NowMs;
                answeredPingMs[hello.PeerId] = PingClockMs();
                var build = RoomAlias.ReadBuild(hello.Version, hello.Checksum);
                var verified = RoomAlias.Verified(build);
                var name = RoomAlias.FromPeer(hello.DisplayName, build);
                var debugBot = verified && hello.DebugBot;
                var job = NetGuard.ClassJob(hello.ClassJob);
                var id = hello.PeerId;
                // A repeated Hello repairs the stream without invalidating an unchanged check.
                if (Session.Names.GetValueOrDefault(id) != name || Session.Builds.GetValueOrDefault(id) != build ||
                    Session.JobOf(id) != job || Session.DebugBots.Contains(id) != debugBot)
                    CancelChangedLobbyCheck();
                if (!LobbyLocked || !Session.Names.ContainsKey(id) || !verified)
                    Session.Names[id] = name;
                Session.Builds[id] = build;
                if (!LobbyLocked)
                {
                    if (verified && hello.LocalCombat) localCombatClients.Add(id);
                    else localCombatClients.Remove(id);
                    Session.Jobs[id] = job;
                    if (IsLan && verified && hello.Appearance is { Valid: true } look) Session.Appearances[id] = look;
                    else Session.Appearances.Remove(id);
                    if (!verified && Session.RoleOf(id) is { } seat) Session.ClaimedBy.Remove(seat);
                    SetDebugBot(id, debugBot);
                }
                DiagnosticLog.Info($"[Multiplayer] Hello from {hello.PeerId} ({Session.NameOf(hello.PeerId)}), build {build.Version} ({build.ShortChecksum}), mismatch={IsVersionMismatched(hello.PeerId)}, debug bot={Session.DebugBots.Contains(id)}.");
                // Before the lobby state, which a fresh join takes as its first message.
                if (stream != null) Transmit(stream.Hello(hello.PeerId, hello.StreamEpoch, hello.StreamReceived));
                if (IsLan && hello.StreamReceived >= 0 && hello.StreamReceived < stream?.Sent)
                    ResendToPeer(id, hello.StreamReceived + 1);
                BroadcastLobbyState();
                if (IsLan && running && Session.RoleOf(id) != null) RefreshLanState();
                lastRoles = null;
                break;
            }
            case ResurrectionOfferMessage offer when !IsHost && senderPeerId == Session.HostId:
                ReceiveResurrectionOffer(offer);
                break;
            case ClaimRoleMessage request when request.LimitBreak is { } lb:
                if (IsHost && !isFromHost && senderPeerId == request.PeerId && request.Pull == Session.PullId &&
                    CanAdjustLimitBreak && !IsVersionMismatched(request.PeerId) && Session.RoleOf(request.PeerId) == request.Role &&
                    request.SeatAi == null && request.SeatAiRequest == Guid.Empty && request.PersonalProtection == null &&
                    request.ResurrectionId == Guid.Empty && request.AcceptResurrection == null &&
                    lb.Units is not (< 0 or > 30000) && (lb.Units != null || lb.Locked != null || lb.Reserve != null))
                    Plugin.Game.World.Party.LimitBreak.ApplyControl(lb.Units, lb.Locked, lb.Reserve);
                break;
            case ClaimRoleMessage protection when protection.PersonalProtection is { } enabled:
                if (IsHost && !isFromHost && senderPeerId == protection.PeerId && protection.Pull == Session.PullId &&
                    protection.SeatAi == null && protection.SeatAiRequest == Guid.Empty &&
                    protection.ResurrectionId == Guid.Empty && protection.AcceptResurrection == null)
                    SetSeatProtection(protection.PeerId, protection.Role, enabled);
                break;
            case ClaimRoleMessage reply when reply.ResurrectionId != Guid.Empty || reply.AcceptResurrection != null:
                if (IsHost && !isFromHost) ReceiveResurrectionReply(reply);
                break;
            case ClaimRoleMessage change when IsHost && (change.SeatAi != null || change.Pull != Guid.Empty || change.SeatAiRequest != Guid.Empty):
                ReceiveLiveSeatAi(change);
                break;
            case ClaimRoleMessage claim when IsHost:
                peerLastSeenMs[claim.PeerId] = NowMs;
                if (!Enum.IsDefined(claim.Role))
                {
                    DiagnosticLog.Warn($"[Multiplayer] Dropped a claim for role {(int)claim.Role} from {Session.NameOf(claim.PeerId)} -- no such role.");
                    break;
                }
                ApplyClaim(claim.PeerId, claim.Role);
                break;
            case ReleaseRoleMessage release when IsHost:
                peerLastSeenMs[release.PeerId] = NowMs;
                ApplyRelease(release.PeerId);
                break;
            case SelfPoseMessage pose when IsHost:
                peerLastSeenMs[pose.PeerId] = NowMs;
                OnSelfPoseReceived(pose);
                break;
            case PeerEmotesMessage emotes when IsHost && IsLan && Session.RoleOf(emotes.PeerId) is { } role &&
                pendingEntered?.Contains(emotes.PeerId) != true:
                ReceiveRoomEmotes(emotes.Pull, role, emotes.Frame);
                break;
            case SeatEmotesMessage emotes when IsLan && PeerInRun && isFromHost:
                ReceiveRoomEmotes(emotes.Pull, emotes.Role, emotes.Frame);
                break;
            case PongMessage pong when IsHost:
                peerLastSeenMs[pong.PeerId] = NowMs;
                peerLatencyMs[pong.PeerId] = PingClockMs() - pong.SentAtMs;
                answeredPingMs[pong.PeerId] = Math.Max(answeredPingMs.GetValueOrDefault(pong.PeerId), Math.Min(pong.SentAtMs, PingClockMs()));
                if (stream?.Pong(pong.PeerId, pong.StreamEpoch, pong.StreamSent, pong.StreamReceived) is { } askPeer) Transmit(askPeer);
                break;
            case StreamGapMessage gap when IsHost:
                ResendToPeer(gap.PeerId, gap.From);
                break;
            case StreamGapMessage gap when gap.PeerId == MyPeerId:
                if (stream != null) Transmit(stream.Resend(senderPeerId, gap.From));
                break;
            case StreamLostMessage lost when IsHost:
                DiagnosticLog.Warn($"[Multiplayer] {Session.NameOf(lost.PeerId)} no longer has the messages this host missed -- going on from #{lost.Next}.");
                if (IsLan && running && Session.RoleOf(lost.PeerId) != null &&
                    stream?.MissingFrom(lost.PeerId, lost.Epoch, lost.Next) == true)
                {
                    if (Plugin.Game.World.Map.IsInInstance) Plugin.Game.Leave();
                    BroadcastRunEnded(true, $"{Session.NameOf(lost.PeerId)} 的战斗记录已无法补齐，请重新准备。");
                }
                stream?.Lost(lost.PeerId, lost.Next, lost.Epoch);
                break;
            case StreamLostMessage lost when lost.PeerId == MyPeerId:
                OnHostStreamLost(senderPeerId, lost.Next);
                break;
            case StreamStateMessage state when !IsHost && state.PeerId == MyPeerId:
                if (stream != null) Transmit(stream.State(senderPeerId, state.StreamEpoch, state.Sent, state.Received));
                break;
            case SeatInputsMessage batch when !IsHost:
                ReceiveSeatInputs(batch);
                break;
            case SeatChoicesMessage choices when IsHost:
                ReceiveChoices(choices);
                break;
            case SignRequestMessage sign when IsHost && !isFromHost:
                ReceiveSign(sign);
                break;
            case WaymarkRequestMessage field when IsHost && !isFromHost:
                ReceiveWaymarks(field);
                break;
            case ActedMessage acted when IsHost:
                OnPeerActed(acted);
                break;
            case PeerCombatResultMessage settled when IsHost:
                ApplyPeerCombatResult(settled);
                break;
            case PeerCombatOwnershipMessage ownership when IsHost:
                ApplyPeerCombatOwnership(ownership);
                break;
            case PeerStatusResultMessage status when IsHost:
                ReceivePeerStatuses(status);
                break;
            case RoomShieldStateMessage balances when !IsHost && isFromHost:
                ReceiveRoomShields(balances);
                break;
            case RoomCombatFeedbackMessage feedback when !IsHost && isFromHost:
                ReceiveRoomFeedback(feedback);
                break;
            // Mitigation reports put statuses on the host's own characters: seated peers only,
            // known ids only, durations clamped.
            case PeerAppliedEnemyStatusMessage applied when IsHost:
            {
                var who = Session.NameOf(applied.PeerId);
                if (OwnerCombat(applied.PeerId) || DelegatedSeat(applied.PeerId) || Session.RoleOf(applied.PeerId) is not { } reporter ||
                    Plugin.Game.World.Party.Get(reporter)?.ResurrectionActionLocked == true) break;
                if (IsLan && (!CurrentLanReporter(reporter, applied.Pull, applied.Life) ||
                    applied.Enemies is not { Count: > 0 and <= NetGuard.MaxReportedEnemies } ||
                    applied.Spawns?.Length != applied.Enemies.Count)) break;
                if (!AnoMech.Core.UserActions.Mitigation.ByStatusId.ContainsKey(applied.StatusId))
                {
                    DiagnosticLog.Warn($"[Multiplayer] Host: {who} reported enemy status {applied.StatusId}, which is no known mitigation -- dropping.");
                    break;
                }
                var duration = NetGuard.Clamp(applied.Duration, 0f, NetGuard.MaxMitigationSeconds);
                var enemies = Plugin.Game.World.Children.OfType<SimEnemy>().Where(e => e.IsActive).ToList();
                var ids = NetGuard.Cap(applied.Enemies, NetGuard.MaxReportedEnemies);
                for (var i = 0; i < ids.Count; i++)
                {
                    var entityId = ids[i];
                    if (IsLan && !CurrentEnemySpawn(entityId, applied.Spawns![i])) continue;
                    if (enemies.FirstOrDefault(e => e.EntityId == entityId) is not { } enemy)
                    {
                        DiagnosticLog.Warn($"[Multiplayer] Host: {who} reported status {applied.StatusId} on unknown enemy 0x{entityId:X} -- dropping.");
                        continue;
                    }
                    enemy.RemoveStatus(applied.StatusId);
                    enemy.AddStatusParam(applied.StatusId, applied.Param, duration);
                    DiagnosticLog.Info($"[Multiplayer] Host: applied {who}'s reported status {applied.StatusId} (duration={duration:F1}) to enemy 0x{entityId:X}.");
                }
                break;
            }
            case PeerAppliedRoleStatusMessage applied when IsHost:
            {
                var who = Session.NameOf(applied.PeerId);
                var sprint = applied.StatusId == SprintHandler.SprintStatusId;
                if ((OwnerCombat(applied.PeerId) ? !sprint : DelegatedSeat(applied.PeerId)) ||
                    Session.RoleOf(applied.PeerId) is not { } reporter ||
                    Plugin.Game.World.Party.Get(reporter)?.ResurrectionActionLocked == true) break;
                if (IsLan && (!CurrentLanReporter(reporter, applied.Pull, applied.Life) ||
                    applied.Roles is not { Count: > 0 and <= 8 } || applied.TargetLives?.Length != applied.Roles.Count)) break;
                if (OwnerCombat(applied.PeerId) && (applied.Pull != Session.PullId || applied.Roles is not [var only] ||
                    only != reporter || Plugin.Game.World.Party.Get(reporter) is not { } source ||
                    !source.IsAlive() || source.LifeRevision != applied.Life || source.HasStatus(50) ||
                    applied.Duration is not (> 0 and <= 10))) break;
                if (!sprint && !Mitigation.ByStatusId.ContainsKey(applied.StatusId))
                {
                    DiagnosticLog.Warn($"[Multiplayer] Host: {who} reported role status {applied.StatusId}, which is no known mitigation -- dropping.");
                    break;
                }
                var duration = NetGuard.Clamp(applied.Duration, 0f, NetGuard.MaxMitigationSeconds);
                var roles = NetGuard.Cap(applied.Roles, 8);
                for (var i = 0; i < roles.Count; ++i)
                {
                    var role = roles[i];
                    if (!Enum.IsDefined(role)) continue;
                    // Sprint is only ever a player's own.
                    if (sprint && role != reporter) continue;
                    if (Plugin.Game.World.Party.Get(role) is not { } member)
                    {
                        DiagnosticLog.Warn($"[Multiplayer] Host: {who} reported status {applied.StatusId} on role {role}, but that slot is empty -- dropping.");
                        continue;
                    }
                    if (IsLan && (!member.IsAlive() || member.LifeRevision != applied.TargetLives![i])) continue;
                    if (sprint) SprintHandler.Apply(member, duration);
                    else
                    {
                        // A re-press replaces the status, as it does on the peer; AddStatus alone would stack it.
                        member.RemoveStatus(applied.StatusId);
                        member.AddStatusParam(applied.StatusId, applied.Param, duration);
                    }
                    DiagnosticLog.Info($"[Multiplayer] Host: applied {who}'s reported status {applied.StatusId} (duration={duration:F1}) to role {role}.");
                }
                break;
            }

            case LobbyStateMessage lobby when !IsHost:
                if (lobby.HostId == Guid.Empty || lobby.HostId != senderPeerId) break;
                if (Session.ScenarioIndex != lobby.ScenarioIndex || lobby.Started) StartCheckFailureReason = null;
                if (hostChecking && !lobby.Checking) startCheckReplyWaited = null;
                hostChecking = lobby.Checking && !lobby.Started;
                var previousPull = Session.PullId;
                var wasProtected = Session.Invincible;
                var wasPersonallyProtected = MySeatProtected;
                if (!lobby.Started || previousPull != lobby.PullId) ClearResurrectionOffers(endPull: true);
                Session.ApplyLobbyState(lobby);
                if (!wasProtected && Session.Invincible && Plugin.Game.Mode == SessionMode.Peer)
                    Plugin.Game.ApplyPracticeProtection();
                if (!wasPersonallyProtected && MySeatProtected && Plugin.Game.Mode == SessionMode.Peer)
                    Plugin.Game.Player?.ReleasePracticeControl();
                if (Session.Names.ContainsKey(MyPeerId)) everHeardFromHost = true;
                ObserveLiveSeatAi(lobby, previousPull);
                ObserveOpening(lobby);
                MatchRoomJob();
                FollowRoomPhase();
                TagBotSeats();
                NoteHelloAcknowledged();
                ApplyHostScenarioSettings();
                if (IsLan && !running && !lobby.Started && Plugin.Game.Mode == SessionMode.Peer &&
                    Plugin.Game.Zone is { } currentZone && TryResolveScenario() is { } selected &&
                    currentZone != selected.Phase.Zone) LeavePeerStay();
                LobbyChanged?.Invoke();
                // A StartMessage lost on the way still starts a peer that has entered;
                // OnStartReceived is idempotent.
                if (lobby.Started && MyClaimedRole != null)
                    OnStartReceived(lobby.Clock);
                break;
            case EnterMessage enter when !IsHost && MatchesPull(enter.Pull):
                OnEnterReceived(enter);
                break;
            case EnteredMessage entered when IsHost && MatchesPull(entered.Pull):
                if (pendingEntered?.Remove(entered.PeerId) == true)
                    DiagnosticLog.Info($"[Multiplayer] {Session.NameOf(entered.PeerId)} is in the zone ({pendingEntered.Count} to go).");
                break;
            case StartMessage start when !IsHost && MatchesPull(start.Pull):
                OnStartReceived(start.Clock);
                break;
            case GamePacketsMessage packets when !IsHost:
                OnGamePacketsReceived(packets);
                break;
            case StartCheckMessage check when !IsHost:
                if (!hostChecking || check.CheckId == Guid.Empty || MyClaimedRole == null) break;
                startCheckId = check.CheckId;
                startCheckReplyWaited = 0f;
                AnswerStartCheck(0f);
                break;
            case StartCheckResponseMessage resp when IsHost:
                if (pendingStartResponses == null || resp.CheckId != startCheckId || !pendingStartResponses.Remove(resp.PeerId)) break;
                DiagnosticLog.Info($"[Multiplayer] StartCheck reply from {Session.NameOf(resp.PeerId)}: ready={resp.Ready}{(resp.Reason is { } r ? $" ({NetGuard.Clean(r)})" : "")}.");
                if (!resp.Ready) startCheckFailures[resp.PeerId] = NetGuard.Clean(resp.Reason) is { Length: > 0 } cleaned ? cleaned : "not ready";
                break;
            // Ending the run beats simulating around a player who never entered.
            case StartAbortMessage abort when IsHost && MatchesPull(abort.Pull):
            {
                var who = Session.NameOf(abort.PeerId);
                var reason = $"{who} couldn't start: {NetGuard.Clean(abort.Reason)}";
                DiagnosticLog.Warn($"[Multiplayer] {reason} -- ending the run for everyone.");
                if (Plugin.Game.World.Map.IsInInstance) Plugin.Game.Leave();
                BroadcastRunEnded(returnedToInn: true, reason);
                break;
            }
            case RolesSnapshotMessage rolesSnap when !IsHost:
                OnRolesSnapshotReceived(rolesSnap);
                break;
            case RoleKilledMessage killed when !IsHost:
                OnRoleKilledReceived(killed);
                break;
            case RoomMoveMessage move when !IsHost:
                ReceiveRoomMove(move);
                break;
            case BriefingMessage brief when !IsHost:
                ReceiveBriefing(brief);
                break;
            case RunReportMessage report when !IsHost:
                if (peerBriefings.TakeReport(report, MyClaimedRole) is { } snapshot)
                    Plugin.Game.AcceptLastRun(snapshot);
                break;
            case EndMessage end when !IsHost && MatchesPull(end.Pull):
                ClearResurrectionOffers(endPull: true);
                OnEndReceived(end);
                break;
            case PingMessage ping when !IsHost:
            {
                var (epoch, sent, received) = stream?.PongFields(senderPeerId) ?? (0, 0, -1);
                Transmit(new PongMessage(MyPeerId, ping.SentAtMs, epoch, sent, received));
                var ours = NetGuard.Cap(ping.StreamReceived, NetGuard.MaxSessionPeers).FirstOrDefault(c => c?.PeerId == MyPeerId);
                if (stream?.Ping(senderPeerId, ping.StreamSent, ours) is { } askHost) Transmit(askHost);
                if (peerRunStarted && ping.Meter is { Rows.Count: <= 9 } meter && meter.Pull == Session.PullId &&
                    (remoteMeter == null || ping.SentAtMs >= meterStamp) && Plugin.Game.ActiveScenario is IRoomCombatScenario)
                {
                    meterStamp = ping.SentAtMs;
                    ApplyEnmity(meter);
                    remoteMeter = new() { phase = NetGuard.Clean(meter.Phase), seconds = NetGuard.Clamp(meter.Seconds, 0, 86400), finished = meter.Finished,
                        rows = meter.Rows.Where(row => row is { Role: >= 0 and <= 8, Damage: >= 0 }).Select(row => new Moniqi.Control.Protocol.DamageMeterRow
                        { role = row.Role, job = row.Job, player = row.Role == (int?)MyClaimedRole, damage = row.Damage }).ToArray() };
                }
                if (peerRunStarted && ping.Clock is { } clock && clock.RunId == hostClockAtStart?.RunId &&
                    (pingClock == null || ping.SentAtMs > pingClock.Value.SentAtMs))
                    pingClock = (clock, Time.GetTimestamp(), ping.SentAtMs);
                break;
            }
            case PeerStatusMessage status when !IsHost:
                peerStatuses.Clear();
                foreach (var (id, entry) in status.Statuses)
                    peerStatuses[id] = entry;
                ObserveClockLatency(peerStatuses.GetValueOrDefault(MyPeerId)?.LatencyMs);
                break;
            // The host leaving ends the session for everyone; a departing peer only shrinks
            // the roster.
            case SessionEndedMessage ended when ended.PeerId == Session.HostId && isFromHost:
            {
                var who = Session.NameOf(ended.PeerId); // before LeaveSessionInternal wipes Session
                var desktop = projectRelayRoom || directRoomGuest;
                DiagnosticLog.Info($"[Multiplayer] Host {who} left -- session ending for the whole group.");
                // IsInInstance, not running: a Reset clears running while staying in-instance.
                if (IsLan && peerEnteredInstance) LeavePeerStay();
                else if (Plugin.Game.World.Map.IsInInstance) Plugin.Game.Leave();
                LeaveSessionInternal(notifyOthers: false);
                SessionEndReason = desktop ? "房主已解散房间。请使用新密钥加入。" : $"{who} left -- session ended.";
                LobbyChanged?.Invoke();
                break;
            }
            case SessionEndedMessage ended when IsHost:
            {
                DropResurrectionOffer(ended.PeerId);
                // A leave sent on the way out can still be in flight when the same peer comes
                // back. Right after a Hello it is held until the peer's silence confirms it.
                var sinceHello = NowMs - peerLastHelloMs.GetValueOrDefault(ended.PeerId, long.MinValue / 2);
                if (!IsLan && sinceHello < RejoinGraceMs)
                {
                    DiagnosticLog.Info($"[Multiplayer] Holding a leave from {Session.NameOf(ended.PeerId)} -- they registered {sinceHello}ms ago, so it may have crossed their rejoin.");
                    deferredLeaveMs[ended.PeerId] = NowMs;
                    if (IsStartCheckPending || StartWaitingOn != null)
                    {
                        CancelChangedLobbyCheck();
                        BroadcastLobbyState();
                    }
                    break;
                }
                RemovePeer(ended.PeerId);
                break;
            }
            // Everyone else learns of it from the lobby state broadcast alongside.
            case KickMessage kick when !IsHost && kick.PeerId == MyPeerId:
                DiagnosticLog.Info($"[Multiplayer] {(kick.Banned ? "Banned" : "Removed")} from the session by the host.");
                if (IsLan && peerEnteredInstance) LeavePeerStay();
                else if (Plugin.Game.World.Map.IsInInstance) Plugin.Game.Leave();
                LeaveSessionInternal(notifyOthers: false);
                SessionEndReason = kick.Banned ? "房主已禁止你加入本房间。" : "房主已将你移出房间。";
                LobbyChanged?.Invoke();
                break;
            // Only a seated peer can end the run for everyone.
            case ResetRequestMessage req when IsHost && MatchesPull(req.Pull) && Session.RoleOf(req.PeerId) != null:
                DiagnosticLog.Info($"[Multiplayer] {Session.NameOf(req.PeerId)} requested a reset.");
                if (Plugin.Game.ManualPulls) ReturnToRoomOpening();
                else Plugin.Game.Reset();
                break;
            // IsInInstance, not running: Leave must still work after a Reset.
            case LeaveRequestMessage req when IsHost && Session.RoleOf(req.PeerId) != null:
                DiagnosticLog.Info($"[Multiplayer] {Session.NameOf(req.PeerId)} requested to leave the instance.");
                if (Plugin.Game.World.Map.IsInInstance)
                    Plugin.Game.Leave();
                // Unconditional, or the requester's own Leave button waits forever.
                BroadcastRunEnded(returnedToInn: true);
                break;
            case AnnouncementMessage announcement when PeerInRun:
                Plugin.Game.World.Announce(NetGuard.Clean(announcement.Text));
                break;
            // Every IMultiplayerReplayable scenario routes through these two cases.
            case MpMessage genericMsg when !IsHost && genericMsg is IScenarioReplayStateMessage:
                pendingGenericReplayState = genericMsg;
                TryStartDebugBotReplay();
                break;
            // Without a shadow state yet, nothing needs the update.
            case MpMessage midRunUpdate when !IsHost && midRunUpdate is IScenarioMidRunUpdateMessage:
                if (debugShadowStateGeneric != null && TryResolveScenario() is IMultiplayerReplayable replayable)
                    replayable.ApplyMidRunUpdate(debugShadowStateGeneric, midRunUpdate);
                break;
        }
    }

    private void ApplyRoomMove(RoomMoveMessage message)
    {
        switch (message)
        {
            case AttractMessage attract:
                if (PeerInRun && NetGuard.TryPosition(attract.X, attract.Y, attract.Z, out var destination) && attract.Speed is > 0 and <= 500)
                    OwnMember(attract.Role, "Attract")?.ApplyAttract(destination, attract.Speed);
                break;
            case KnockbackMessage kb:
                OnKnockbackReceived(kb);
                break;
            case SkillMoveMessage skillMove:
                OnSkillMoveReceived(skillMove);
                break;
            case TeleportMessage teleport:
                OnTeleportReceived(teleport);
                break;
            case IceSlideMessage slide:
                if (PeerInRun && NetGuard.TryPosition(slide.X, slide.Y, slide.Z, out var slideEnd) && slide.DurationSeconds is > 0 and <= 60)
                    OwnMember(slide.Role, "IceSlide")?.IceSlideTo(slideEnd, slide.DurationSeconds);
                break;
            case PushMessage push:
                OnPushReceived(push);
                break;
            case CarryMessage carry:
                OnCarryReceived(carry);
                break;
            case FollowMessage follow:
                OnFollowReceived(follow);
                break;
        }
    }
}
