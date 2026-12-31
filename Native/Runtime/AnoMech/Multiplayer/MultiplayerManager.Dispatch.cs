using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using AnoMech.Core;
using AnoMech.Network;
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
        if (!ReferenceEquals(session, Session))
            return;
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
            if (!ReferenceEquals(entry.Session, Session))
                continue;
            if (entry.Message is RolesSnapshotMessage or SelfPoseMessage && pendingMessages.TryPeek(out var next) &&
                ReferenceEquals(next.Session, Session) && next.SenderPeerId == entry.SenderPeerId &&
                (IsLan ? entry.SenderId == next.SenderId && LanMotion.Of(entry.Message).SupersededBy(LanMotion.Of(next.Message))
                    : entry.Message is RolesSnapshotMessage pose && next.Message is RolesSnapshotMessage newer &&
                      newer.Pull == pose.Pull && newer.Frame >= pose.Frame))
                continue;
            if (!TakeFromStream(entry.Message, entry.SenderPeerId))
                continue;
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
        if (!ReferenceEquals(relay, source))
            return;
        source.Dispose();
        relay = null;
        // A LAN guest keeps its current prompt and any pending choice through
        // the short reconnect window. Leaving or changing pulls still clears it.
        if (!IsLan || IsHost || !PeerInRun)
            ClearResurrectionOffers();
        Interlocked.Exchange(ref helloSentMs, 0);
        if (IsLan && IsHost)
        {
            if (running && Plugin.Game.World.Map.IsInInstance)
                Plugin.Game.Leave();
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
            if (RelayHostExpired)
            {
                ExpireRelayHost();
                return;
            }
            if (projectRelayRoom && RetryRelayHost(failure))
                return;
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

    private void DispatchCore(MpMessage message, bool isFromHost, uint senderId, Guid senderPeerId)
    {
        if (message is RelayRemovedPeers notice)
        {
            if (IsHost)
                RemoveRelayPeers(notice);
            return;
        }
        if (message is IHostOnlyMessage && !isFromHost)
        {
            DiagnosticLog.Warn($"[Multiplayer] Dropped {message.GetType().Name} -- relay says it wasn't from the host.");
            return;
        }
        if (IsHost && message is IPeerMessage peer && !BindPeer(peer, senderId, senderPeerId))
            return;
        if (!IsHost && isFromHost)
        {
            lastHostMessageMs = NowMs;
            if (!projectRelayRoom && !IsLan)
                everHeardFromHost = true;
        }

        if (message is SessionEndedMessage ended && ended.PeerId == Session.HostId && isFromHost)
        {
            OnHostLeft(ended.PeerId);
            return;
        }
        if (IsHost)
            DispatchToHost(message, isFromHost);
        else
            DispatchToPeer(message, isFromHost, senderPeerId);
    }

    private void RemoveRelayPeers(RelayRemovedPeers notice)
    {
        foreach (var peerId in notice.Removed)
        {
            if (!Session.Names.ContainsKey(peerId))
                continue;
            DiagnosticLog.Info($"[Multiplayer] Relay removed {Session.NameOf(peerId)} ({peerId}) along with a banned player on the same network.");
            RemovePeer(peerId);
        }
    }

    private bool BindPeer(IPeerMessage message, uint senderId, Guid senderPeerId)
    {
        var claimedId = message.PeerId;
        // The relay stamps each message with the identity it derived from the sender's
        // secret, and RelayWire.Validate already refused a mismatch; checked again here.
        if (claimedId != senderPeerId)
        {
            DiagnosticLog.Warn($"[Multiplayer] Dropped {message.GetType().Name} claiming to be {Session.NameOf(claimedId)} ({claimedId}) from {senderPeerId}.");
            return false;
        }
        if (peerConnectionIds.TryGetValue(claimedId, out var bound) && bound != senderId)
        {
            // A running LAN room admits only the original peer and stream.
            // Replacing its socket does not mean the player declined a raise.
            if (!IsLan)
                DropResurrectionOffer(claimedId);
            DiagnosticLog.Info($"[Multiplayer] {Session.NameOf(claimedId)} reconnected on connection #{senderId} (was #{bound}).");
        }
        peerConnectionIds[claimedId] = senderId;
        if (!bannedPeers.ContainsKey(claimedId))
            return true;

        // Repeat the kick and the relay ban for a banned client that rejoins or never got it.
        if (message is HelloMessage)
        {
            _ = Send(new KickMessage(claimedId, Banned: true));
            _ = relay?.ModerateAsync("ban", claimedId);
        }
        return false;
    }

    private void OnHostLeft(Guid peerId)
    {
        var who = Session.NameOf(peerId);
        DiagnosticLog.Info($"[Multiplayer] Host {who} left -- session ending for the whole group.");
        EndLocalSession(projectRelayRoom || directRoomGuest ? "房主已解散房间。请使用新密钥加入。" : $"{who} left -- session ended.");
    }

    private void EndLocalSession(string reason)
    {
        // A reset can clear running while the player is still in the instance.
        if (IsLan && peerEnteredInstance)
            LeavePeerStay();
        else if (Plugin.Game.World.Map.IsInInstance)
            Plugin.Game.Leave();
        LeaveSessionInternal(notifyOthers: false);
        SessionEndReason = reason;
        LobbyChanged?.Invoke();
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
