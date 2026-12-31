using System.Collections.Generic;
using AnoMech.Core;

namespace AnoMech.Multiplayer;

public sealed partial class MultiplayerManager
{
    private void DispatchToHost(MpMessage message, bool isFromHost)
    {
        switch (message)
        {
            case HelloMessage hello:
                ReceiveHello(hello);
                break;
            case ClaimRoleMessage request:
                ReceiveClaim(request, isFromHost);
                break;
            case ReleaseRoleMessage release:
                peerLastSeenMs[release.PeerId] = NowMs;
                ApplyRelease(release.PeerId);
                break;
            case PeerPlatformFallMessage fall when !isFromHost:
                ReceivePlatformFall(fall);
                break;
            case SelfPoseMessage pose:
                peerLastSeenMs[pose.PeerId] = NowMs;
                OnSelfPoseReceived(pose);
                break;
            case PeerEmotesMessage emotes when IsLan && Session.RoleOf(emotes.PeerId) is { } role &&
                pendingEntered?.Contains(emotes.PeerId) != true:
                ReceiveRoomEmotes(emotes.Pull, role, emotes.Frame);
                break;
            case PongMessage pong:
                ReceivePong(pong);
                break;
            case StreamGapMessage gap:
                ResendToPeer(gap.PeerId, gap.From);
                break;
            case StreamLostMessage lost:
                OnPeerStreamLost(lost);
                break;
            case SeatChoicesMessage choices:
                ReceiveChoices(choices);
                break;
            case SignRequestMessage sign when !isFromHost:
                ReceiveSign(sign);
                break;
            case WaymarkRequestMessage field when !isFromHost:
                ReceiveWaymarks(field);
                break;
            case ActedMessage acted:
                OnPeerActed(acted);
                break;
            case PeerCombatResultMessage settled:
                ApplyPeerCombatResult(settled);
                break;
            case PeerCombatOwnershipMessage ownership:
                ApplyPeerCombatOwnership(ownership);
                break;
            case PeerStatusResultMessage status:
                ReceivePeerStatuses(status);
                break;
            case PeerAppliedEnemyStatusMessage enemy:
                ReceiveEnemyStatus(enemy);
                break;
            case PeerAppliedRoleStatusMessage roleStatus:
                ReceiveRoleStatus(roleStatus);
                break;
            case EnteredMessage entered when MatchesPull(entered.Pull):
                if (pendingEntered?.Remove(entered.PeerId) == true)
                    DiagnosticLog.Info($"[Multiplayer] {Session.NameOf(entered.PeerId)} is in the zone ({pendingEntered.Count} to go).");
                break;
            case StartCheckResponseMessage response:
                ReceiveStartResponse(response);
                break;
            case StartAbortMessage abort when MatchesPull(abort.Pull):
                AbortRoomStart(abort);
                break;
            case SessionEndedMessage ended:
                OnPeerLeft(ended.PeerId);
                break;
            // Only a seated peer can end the run for everyone.
            case ResetRequestMessage req when MatchesPull(req.Pull) && Session.RoleOf(req.PeerId) != null:
                DiagnosticLog.Info($"[Multiplayer] {Session.NameOf(req.PeerId)} requested a reset.");
                if (Plugin.Game.ManualPulls)
                    ReturnToRoomOpening();
                else
                    Plugin.Game.Reset();
                break;
            // IsInInstance, not running: Leave must still work after a Reset.
            case LeaveRequestMessage req when Session.RoleOf(req.PeerId) != null:
                DiagnosticLog.Info($"[Multiplayer] {Session.NameOf(req.PeerId)} requested to leave the instance.");
                if (Plugin.Game.World.Map.IsInInstance)
                    Plugin.Game.Leave();
                // Unconditional, or the requester's own Leave button waits forever.
                BroadcastRunEnded(returnedToInn: true);
                break;
        }
    }

    private void ReceivePong(PongMessage pong)
    {
        peerLastSeenMs[pong.PeerId] = NowMs;
        peerLatencyMs[pong.PeerId] = PingClockMs() - pong.SentAtMs;
        answeredPingMs[pong.PeerId] = Math.Max(answeredPingMs.GetValueOrDefault(pong.PeerId), Math.Min(pong.SentAtMs, PingClockMs()));
        if (stream?.Pong(pong.PeerId, pong.StreamEpoch, pong.StreamSent, pong.StreamReceived) is { } askPeer)
            Transmit(askPeer);
    }

    private void OnPeerStreamLost(StreamLostMessage lost)
    {
        DiagnosticLog.Warn($"[Multiplayer] {Session.NameOf(lost.PeerId)} no longer has the messages this host missed -- going on from #{lost.Next}.");
        if (IsLan && running && Session.RoleOf(lost.PeerId) != null &&
            stream?.MissingFrom(lost.PeerId, lost.Epoch, lost.Next) == true)
        {
            if (Plugin.Game.World.Map.IsInInstance)
                Plugin.Game.Leave();
            BroadcastRunEnded(true, $"{Session.NameOf(lost.PeerId)} 的战斗记录已无法补齐，请重新准备。");
        }
        stream?.Lost(lost.PeerId, lost.Next, lost.Epoch);
    }

    private void ReceiveStartResponse(StartCheckResponseMessage response)
    {
        if (response.CheckId != startCheckId || pendingStartResponses?.Remove(response.PeerId) != true)
            return;
        var reason = NetGuard.Clean(response.Reason);
        var detail = response.Reason == null ? "" : $" ({reason})";
        DiagnosticLog.Info($"[Multiplayer] StartCheck reply from {Session.NameOf(response.PeerId)}: ready={response.Ready}{detail}.");
        if (!response.Ready)
            startCheckFailures[response.PeerId] = reason is { Length: > 0 } ? reason : "not ready";
    }

    // Ending the run beats simulating around a player who never entered.
    private void AbortRoomStart(StartAbortMessage abort)
    {
        var who = Session.NameOf(abort.PeerId);
        var reason = $"{who} couldn't start: {NetGuard.Clean(abort.Reason)}";
        DiagnosticLog.Warn($"[Multiplayer] {reason} -- ending the run for everyone.");
        if (Plugin.Game.World.Map.IsInInstance)
            Plugin.Game.Leave();
        BroadcastRunEnded(returnedToInn: true, reason);
    }

    private void OnPeerLeft(Guid peerId)
    {
        DropResurrectionOffer(peerId);
        // A leave in flight can arrive just after the same peer has rejoined.
        var sinceHello = NowMs - peerLastHelloMs.GetValueOrDefault(peerId, long.MinValue / 2);
        if (IsLan || sinceHello >= RejoinGraceMs)
        {
            RemovePeer(peerId);
            return;
        }

        DiagnosticLog.Info($"[Multiplayer] Holding a leave from {Session.NameOf(peerId)} -- they registered {sinceHello}ms ago, so it may have crossed their rejoin.");
        deferredLeaveMs[peerId] = NowMs;
        if (!IsStartCheckPending && StartWaitingOn == null)
            return;
        CancelChangedLobbyCheck();
        BroadcastLobbyState();
    }
}
