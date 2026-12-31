using System.Collections.Generic;
using System.Linq;
using AnoMech.Core;
using AnoMech.Core.Game;

namespace AnoMech.Multiplayer;

public sealed partial class MultiplayerManager
{
    private void DispatchToPeer(MpMessage message, bool isFromHost, Guid senderPeerId)
    {
        switch (message)
        {
            case ResurrectionOfferMessage offer when senderPeerId == Session.HostId:
                ReceiveResurrectionOffer(offer);
                break;
            case SeatEmotesMessage emotes when IsLan && PeerInRun && isFromHost:
                ReceiveRoomEmotes(emotes.Pull, emotes.Role, emotes.Frame);
                break;
            case StreamGapMessage gap when gap.PeerId == MyPeerId:
                if (stream != null)
                    Transmit(stream.Resend(senderPeerId, gap.From));
                break;
            case StreamLostMessage lost when lost.PeerId == MyPeerId:
                OnHostStreamLost(senderPeerId, lost.Next);
                break;
            case StreamStateMessage state when state.PeerId == MyPeerId:
                if (stream != null)
                    Transmit(stream.State(senderPeerId, state.StreamEpoch, state.Sent, state.Received));
                break;
            case SeatInputsMessage batch:
                ReceiveSeatInputs(batch);
                break;
            case RoomShieldStateMessage balances when isFromHost:
                ReceiveRoomShields(balances);
                break;
            case RoomCombatFeedbackMessage feedback when isFromHost:
                ReceiveRoomFeedback(feedback);
                break;
            case LobbyStateMessage lobby when lobby.HostId != Guid.Empty && lobby.HostId == senderPeerId:
                ReceiveLobby(lobby);
                break;
            case EnterMessage enter when MatchesPull(enter.Pull):
                OnEnterReceived(enter);
                break;
            case StartMessage start when MatchesPull(start.Pull):
                OnStartReceived(start.Clock);
                break;
            case GamePacketsMessage packets:
                OnGamePacketsReceived(packets);
                break;
            case StartCheckMessage check:
                if (!hostChecking || check.CheckId == Guid.Empty || MyClaimedRole == null)
                    break;
                startCheckId = check.CheckId;
                startCheckReplyWaited = 0f;
                AnswerStartCheck(0f);
                break;
            case RolesSnapshotMessage rolesSnap:
                OnRolesSnapshotReceived(rolesSnap);
                break;
            case RoleKilledMessage killed:
                OnRoleKilledReceived(killed);
                break;
            case RoomMoveMessage move:
                ReceiveRoomMove(move);
                break;
            case BriefingMessage brief:
                ReceiveBriefing(brief);
                break;
            case RunReportMessage report:
                if (peerBriefings.TakeReport(report, MyClaimedRole) is { } snapshot)
                    Plugin.Game.AcceptLastRun(snapshot);
                break;
            case EndMessage end when MatchesPull(end.Pull):
                ClearResurrectionOffers(endPull: true);
                OnEndReceived(end);
                break;
            case PingMessage ping:
                ReceivePing(ping, senderPeerId);
                break;
            case PeerStatusMessage status:
                peerStatuses.Clear();
                foreach (var (id, entry) in status.Statuses)
                    peerStatuses[id] = entry;
                ObserveClockLatency(peerStatuses.GetValueOrDefault(MyPeerId)?.LatencyMs);
                break;
            case KickMessage kick when kick.PeerId == MyPeerId:
                DiagnosticLog.Info($"[Multiplayer] {(kick.Banned ? "Banned" : "Removed")} from the session by the host.");
                EndLocalSession(kick.Banned ? "房主已禁止你加入本房间。" : "房主已将你移出房间。");
                break;
            case AnnouncementMessage announcement when PeerInRun:
                Plugin.Game.World.Announce(NetGuard.Clean(announcement.Text));
                break;
            // Every IMultiplayerReplayable scenario routes through these two cases.
            case IScenarioReplayStateMessage:
                pendingGenericReplayState = message;
                TryStartDebugBotReplay();
                break;
            // Without a shadow state yet, nothing needs the update.
            case IScenarioMidRunUpdateMessage:
                if (debugShadowStateGeneric != null && TryResolveScenario() is IMultiplayerReplayable replayable)
                    replayable.ApplyMidRunUpdate(debugShadowStateGeneric, message);
                break;
        }
    }

    private void ReceiveLobby(LobbyStateMessage lobby)
    {
        if (Session.ScenarioIndex != lobby.ScenarioIndex || lobby.Started)
            StartCheckFailureReason = null;
        if (hostChecking && !lobby.Checking)
            startCheckReplyWaited = null;
        hostChecking = lobby.Checking && !lobby.Started;
        var previousPull = Session.PullId;
        var wasProtected = Session.Invincible;
        var wasPersonallyProtected = MySeatProtected;
        if (!lobby.Started || previousPull != lobby.PullId)
            ClearResurrectionOffers(endPull: true);
        Session.ApplyLobbyState(lobby);
        if (!wasProtected && Session.Invincible && Plugin.Game.Mode == SessionMode.Peer)
            Plugin.Game.ApplyPracticeProtection();
        if (!wasPersonallyProtected && MySeatProtected && Plugin.Game.Mode == SessionMode.Peer)
            Plugin.Game.Player?.ReleasePracticeControl();
        if (Session.Names.ContainsKey(MyPeerId))
            everHeardFromHost = true;
        ObserveLiveSeatAi(lobby, previousPull);
        ObserveOpening(lobby);
        MatchRoomJob();
        FollowRoomPhase();
        TagBotSeats();
        NoteHelloAcknowledged();
        ApplyHostScenarioSettings();
        if (IsLan && !running && !lobby.Started && Plugin.Game.Mode == SessionMode.Peer &&
            Plugin.Game.Zone is { } currentZone && TryResolveScenario() is { } selected &&
            currentZone != selected.Phase.Zone)
            LeavePeerStay();
        LobbyChanged?.Invoke();
        // A StartMessage lost on the way still starts a peer that has entered;
        // OnStartReceived is idempotent.
        if (lobby.Started && MyClaimedRole != null)
            OnStartReceived(lobby.Clock);
    }

    private void ReceivePing(PingMessage ping, Guid senderPeerId)
    {
        var (epoch, sent, received) = stream?.PongFields(senderPeerId) ?? (0, 0, -1);
        Transmit(new PongMessage(MyPeerId, ping.SentAtMs, epoch, sent, received));
        var ours = NetGuard.Cap(ping.StreamReceived, NetGuard.MaxSessionPeers).FirstOrDefault(c => c?.PeerId == MyPeerId);
        if (stream?.Ping(senderPeerId, ping.StreamSent, ours) is { } askHost)
            Transmit(askHost);
        if (!peerRunStarted)
            return;
        ObserveHostMeter(ping);
        if (ping.Clock is { } clock && clock.RunId == hostClockAtStart?.RunId &&
            (pingClock == null || ping.SentAtMs > pingClock.Value.SentAtMs))
            pingClock = (clock, Time.GetTimestamp(), ping.SentAtMs);
    }

    private void ObserveHostMeter(PingMessage ping)
    {
        if (ping.Meter is not { Rows.Count: <= 9 } meter || meter.Pull != Session.PullId ||
            (remoteMeter != null && ping.SentAtMs < meterStamp) || Plugin.Game.ActiveScenario is not IRoomCombatScenario)
            return;
        meterStamp = ping.SentAtMs;
        ApplyEnmity(meter);
        remoteMeter = new()
        {
            phase = NetGuard.Clean(meter.Phase),
            seconds = NetGuard.Clamp(meter.Seconds, 0, 86400),
            finished = meter.Finished,
            rows = meter.Rows.Where(row => row is { Role: >= 0 and <= 8, Damage: >= 0 })
                .Select(row => new Moniqi.Control.Protocol.DamageMeterRow
                {
                    role = row.Role,
                    job = row.Job,
                    player = row.Role == (int?)MyClaimedRole,
                    damage = row.Damage,
                }).ToArray(),
        };
    }
}
