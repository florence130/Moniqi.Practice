using System.Collections.Generic;
using AnoMech.Core;

namespace AnoMech.Multiplayer;

public sealed partial class MultiplayerManager
{
    private void ReceiveHello(HelloMessage hello)
    {
        if (!Session.Names.ContainsKey(hello.PeerId) && Session.Names.Count >= NetGuard.MaxSessionPeers)
        {
            DiagnosticLog.Warn($"[Multiplayer] Ignoring Hello from {hello.PeerId} -- roster already holds {NetGuard.MaxSessionPeers} peers.");
            return;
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
            if (verified && hello.LocalCombat)
                localCombatClients.Add(id);
            else
                localCombatClients.Remove(id);
            Session.Jobs[id] = job;
            if (IsLan && verified && hello.Appearance is { Valid: true } look)
                Session.Appearances[id] = look;
            else
                Session.Appearances.Remove(id);
            if (!verified && Session.RoleOf(id) is { } seat)
                Session.ClaimedBy.Remove(seat);
            SetDebugBot(id, debugBot);
        }
        DiagnosticLog.Info($"[Multiplayer] Hello from {hello.PeerId} ({Session.NameOf(hello.PeerId)}), build {build.Version} ({build.ShortChecksum}), mismatch={IsVersionMismatched(hello.PeerId)}, debug bot={Session.DebugBots.Contains(id)}.");
        // Before the lobby state, which a fresh join takes as its first message.
        if (stream != null)
            Transmit(stream.Hello(hello.PeerId, hello.StreamEpoch, hello.StreamReceived));
        if (IsLan && hello.StreamReceived >= 0 && hello.StreamReceived < stream?.Sent)
            ResendToPeer(id, hello.StreamReceived + 1);
        BroadcastLobbyState();
        if (IsLan && running && Session.RoleOf(id) != null)
            RefreshLanState();
        lastRoles = null;
    }

    // BindPeer has already matched the envelope's owner to the transport sender.
    private void ReceiveClaim(ClaimRoleMessage request, bool isFromHost)
    {
        switch (SeatRequest.Classify(request))
        {
            case SeatRequestKind.LimitBreak when request.LimitBreak is { } lb && !isFromHost && request.Pull == Session.PullId:
                ApplyLimitBreakRequest(request, lb);
                break;
            case SeatRequestKind.Protection when request.PersonalProtection is { } enabled && !isFromHost && request.Pull == Session.PullId:
                SetSeatProtection(request.PeerId, request.Role, enabled);
                break;
            case SeatRequestKind.Resurrection when !isFromHost:
                ReceiveResurrectionReply(request);
                break;
            case SeatRequestKind.LiveAi:
                ReceiveLiveSeatAi(request);
                break;
            case SeatRequestKind.Claim:
                ClaimSeat(request);
                break;
        }
    }

    private void ApplyLimitBreakRequest(ClaimRoleMessage request, RoomLimitBreakChange lb)
    {
        if (!CanAdjustLimitBreak || IsVersionMismatched(request.PeerId) || Session.RoleOf(request.PeerId) != request.Role)
            return;
        if (lb.Units is < 0 or > 30000 || (lb.Units == null && lb.Locked == null && lb.Reserve == null))
            return;
        Plugin.Game.World.Party.LimitBreak.ApplyControl(lb.Units, lb.Locked, lb.Reserve);
    }

    private void ClaimSeat(ClaimRoleMessage claim)
    {
        peerLastSeenMs[claim.PeerId] = NowMs;
        if (!Enum.IsDefined(claim.Role))
        {
            DiagnosticLog.Warn($"[Multiplayer] Dropped a claim for role {(int)claim.Role} from {Session.NameOf(claim.PeerId)} -- no such role.");
            return;
        }
        ApplyClaim(claim.PeerId, claim.Role);
    }
}
