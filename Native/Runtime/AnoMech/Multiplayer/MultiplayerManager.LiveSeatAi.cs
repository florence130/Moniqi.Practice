using System;
using System.Collections.Generic;
using AnoMech.Core;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;

namespace AnoMech.Multiplayer;

public sealed partial class MultiplayerManager
{
    // The actor and its job model live for the whole pull. Only input ownership changes.
    private bool liveSeatAi;
    private Guid pendingSeatAi;
    private Guid ownSeatRevision;
    private readonly Dictionary<Guid, Guid> seatRevisions = [];
    private readonly Dictionary<PartyRole, (uint Target, long At)> manualTargets = [];
    private readonly Dictionary<PartyRole, SimCharacter> forcedSeatFollows = [];
    private long seatAiSentAt;
    private float manualSteering;

    private bool ForcedSeatFollow(PartyRole role) => forcedSeatFollows.TryGetValue(role, out var target) && target.IsAlive();

    internal bool CanChangeLiveSeatAi => liveSeatAi && running && Session.Started && Session.PullId != Guid.Empty &&
        IsConnected && !IsReconnecting && !IsHostStale && !IsVersionMismatched(MyPeerId) && !IsVersionMismatched(Session.HostId) &&
        MyClaimedRole != null && SupportsSeatAi(currentRoomRun) &&
        (ReferenceEquals(Plugin.Game.ActiveScenario, currentRoomRun) &&
            (IsHost ? hostScenarioStarted : PeerInRun && peerRunStarted && !peerRunStartPending) ||
         Plugin.Game.ZoneReady && Plugin.Game.Opening is { } opening && ReferenceEquals(opening.Parameters.Scenario, currentRoomRun) &&
            (IsHost ? pendingEntered == null : peerEnteredInstance));

    internal bool UsesLiveSeat(Guid owner) => IsHost && liveSeatAi && Session.Started && owner != MyPeerId &&
        Session.ClaimedBy.ContainsValue(owner);

    // Preparation follows the player's choice, independent of which client runs the job.
    internal bool IsManualRoomRole(PartyRole role) => IsHost && Session.ClaimedBy.TryGetValue(role, out var owner) &&
        (OwnerCombat(owner) || UsesLiveSeat(owner)) && !DelegatedSeat(owner);

    internal bool IsPlayerRoomSeat(SimPartyNpc bot) => IsHost && Session.ClaimedBy.TryGetValue(bot.Role, out var owner) &&
        (UsesLiveSeat(owner) || DelegatedSeat(owner)) && ReferenceEquals(Plugin.Game.World.Party.Get(bot.Role), bot);

    internal bool IsManualRoomSeat(SimPartyNpc bot) => IsManualRoomRole(bot.Role) &&
        ReferenceEquals(Plugin.Game.World.Party.Get(bot.Role), bot);

    internal uint ManualRoomAutoTarget(SimPartyNpc bot) => IsManualRoomSeat(bot) && bot.IsAlive() && !bot.ActionsLocked &&
        manualTargets.TryGetValue(bot.Role, out var swing) && NowMs - swing.At <= 3000 ? swing.Target : 0;

    private void ResetLiveSeatAi()
    {
        ResetRoomEmotes();
        ResetSeatViews();
        ResetRoomShields();
        ResetRoomFeedback();
        liveSeatAi = false;
        localSeatReserved = false;
        waitingForCombat.Clear();
        refreshRoomPlan = refreshRoomShields = false;
        ownerCombatPull = ownershipPull = Guid.Empty;
        if (peerNatives != null) peerNatives.LocalOwnsCombat = peerNatives.LocalCombatReserved = false;
        ownershipNatives = null;
        ownerCombatPeers.Clear();
        pendingSeatAi = ownSeatRevision = Guid.Empty;
        seatRevisions.Clear();
        peerButtons.Clear();
        utilityReleases.Clear();
        manualTargets.Clear();
        forcedSeatFollows.Clear();
        seatAiSentAt = 0;
        manualSteering = 0;
        receivedRolesFrame = 0;
        acceptedSprintRequest = null;
        nextSprintAttempt = 0;
        sentPoseFrame = 0;
        receivedPoseFrames.Clear();
        moveRevisions.Clear();
        pendingRoomMoves.Clear();
        teleports.Clear();
        lastSelfPose = null;
        ownLastPosition = null;
        ownLastDelta = 0;
        ownVelocity = default;
        ClearSeatWalk();
    }

    private bool SetLiveSeatAi(bool value)
    {
        if (!CanChangeLiveSeatAi || MyClaimedRole is not { } role) return false;
        if (debugBotControlled == value && OwnAiConfirmed) return true;
        debugBotControlled = value;
        manualSteering = 0;
        if (IsHost)
        {
            SetDebugBot(MyPeerId, value);
            DebugBotControl.Enabled = value;
            if (!value && Plugin.Game.Player is { } player)
            {
                player.ClearAiFacing();
                player.StopMoving();
                if (!player.IsForcedMoving) Natives.PlayerInput.Steer(null, 0f);
            }
            BroadcastLobbyState();
        }
        else
        {
            ClearSeatWalk();
            pendingSeatAi = Guid.NewGuid();
            SendSeatAiRequest(role);
        }
        return true;
    }

    private void SendSeatAiRequest(PartyRole role)
    {
        seatAiSentAt = NowMs;
        _ = Send(new ClaimRoleMessage(MyPeerId, role)
        {
            Pull = Session.PullId, SeatAiRequest = pendingSeatAi, SeatAi = debugBotControlled,
        });
    }

    // A reconnect may deliver the original request while the host is still holding the seat.
    private void RetrySeatAiRequest()
    {
        if (pendingSeatAi == Guid.Empty || IsHost || !CanChangeLiveSeatAi || MyClaimedRole is not { } role) return;
        if (NowMs - seatAiSentAt < 2000) return;
        SendSeatAiRequest(role);
    }

    // DispatchCore already checked the transport sender. Never change a claim here.
    private void ReceiveLiveSeatAi(ClaimRoleMessage change)
    {
        var owner = change.PeerId;
        if (!IsHost || !CanChangeLiveSeatAi || change.Seq <= 0 || change.SeatAiRequest == Guid.Empty ||
            change.Pull != Session.PullId || change.SeatAi is not { } enabled || !UsesLiveSeat(owner) ||
            !Session.ClaimedBy.TryGetValue(change.Role, out var claimed) || claimed != owner || IsVersionMismatched(owner) ||
            deferredLeaveMs.ContainsKey(owner) || IsPeerStale(owner) || Plugin.Game.World.Party.Get(change.Role) is not SimPartyNpc) return;
        peerLastSeenMs[owner] = NowMs;
        if (seatRevisions.GetValueOrDefault(owner) == change.SeatAiRequest)
        {
            BroadcastLobbyState();
            return;
        }
        seatRevisions[owner] = change.SeatAiRequest;
        SetDebugBot(owner, enabled);
        if (Plugin.Game.World.Party.Get(change.Role) is SimPartyNpc bot) ApplySeatControl(bot, owner);
        feeds.GetValueOrDefault(change.Role)?.DiscardChoices();
        manualTargets.Remove(change.Role);
        lastRoles = null;
        BroadcastLobbyState();
    }

    private void ObserveLiveSeatAi(LobbyStateMessage lobby, Guid previousPull)
    {
        if (!lobby.Started || previousPull != lobby.PullId) ResetLiveSeatAi();
        if (!lobby.Started)
        {
            if (!OwnAiConfirmed) { helloAcknowledged = false; helloRetryTimer = HelloRetrySeconds; }
            return;
        }
        liveSeatAi = lobby.LiveSeatAi;
        if (!liveSeatAi || lobby.SeatAiRevisions is not { } revisions || !revisions.TryGetValue(MyPeerId, out var revision)) return;
        ownSeatRevision = revision;
        if (revision == pendingSeatAi && Session.DebugBots.Contains(MyPeerId) == debugBotControlled)
            pendingSeatAi = Guid.Empty;
    }

    private void ApplySeatControl(SimPartyNpc bot, Guid owner)
    {
        bot.SimulatedWalk?.AssignNavigation(DelegatedSeat(owner) && OwnerCombat(owner));
        var enabled = DelegatedSeat(owner) && !OwnerCombat(owner);
        if (enabled) bot.SimulatedWalk?.EndOwnerWalk();
        if (bot.AiEnabled == enabled) return;
        bot.AiEnabled = enabled;
        if (enabled) return;
        bot.SimulatedWalk?.KeepFacing(null);
        if (ForcedSeatFollow(bot.Role)) return;
        bot.StopMoving();
        bot.Follow(null);
    }

    // Preserve the current navigation order, relinquishing only voluntary steering.
    private void TickManualSteering(float deltaSeconds)
    {
        if (!liveSeatAi || !debugBotControlled || !OwnAiConfirmed || Plugin.Game.Player is not { } player ||
            player.IsForcedMoving || player.MovementLocked || player.ActorControl.Confused || !player.IsAlive())
        {
            manualSteering = 0;
            return;
        }
        manualSteering = Natives.PlayerInput.MovementInputActive ? .3f : Math.Max(0f, manualSteering - deltaSeconds);
        if (manualSteering > 0 && IsHost) Natives.PlayerInput.Steer(null, 0f);
    }
}
