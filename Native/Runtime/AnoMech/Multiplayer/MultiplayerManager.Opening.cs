using System;
using System.Linq;
using System.Collections.Generic;
using AnoMech.Core.Game;

namespace AnoMech.Multiplayer;

public sealed partial class MultiplayerManager
{
    internal int WaitingForEntry => pendingEntered?.Count ?? 0;
    internal bool CanBeginCountdown => IsHost && IsConnected && running && !hostScenarioStarted &&
        pendingEntered == null && hostRunParams != null && Plugin.Game.CanPull &&
        (!IsLan || Plugin.Game.World.Party.RoomSeatsPresent) &&
        ReferenceEquals(hostRunParams, Plugin.Game.Opening?.Parameters) &&
        !Session.ClaimedBy.Values.Any(peer => peer != MyPeerId && IsPeerStale(peer));

    internal bool BeginCountdown(int seconds = PullCountdown.Seconds)
    {
        if (!CanBeginCountdown || recorder == null) return false;
        FlushPackets(force: true);
        recorder.Recording = true;
        recorder.RecordOpening(Plugin.Game.World);
        if (!Plugin.Game.BeginCountdown(OnHostStartResolved, seconds)) return false;
        // Only entries without their own pre-cast timeline have a pre-run clock.
        // Scripted openers use StartMessage and RunClockState as before.
        if (Plugin.Game.Opening?.Remaining > 0) BroadcastLobbyState();
        return true;
    }

    private void ObserveOpening(LobbyStateMessage lobby)
    {
        if (!running || peerRunStarted || !peerEnteredInstance || !lobby.Started ||
            lobby.PullId != Session.PullId || lobby.OpeningSeconds is not { } remaining ||
            !float.IsFinite(remaining) || remaining is <= 0 or > PullCountdown.Maximum) return;
        var oneWay = ClockOneWay(peerRunParams?.Scenario is IRoomCombatScenario);
        Plugin.Game.FollowOpeningCountdown(Math.Max(.001f, remaining - oneWay));
    }

    // The owner keeps the selected wire entry (not RoomPhase), claims and connection.
    // Complete teardown and assign a new pull before accepting any new stage receipts.
    private bool returningToOpening;
    internal bool CanReopenSetup => IsLan && IsHost && IsConnected && !returningToOpening && running &&
        Plugin.Game is { Mode: SessionMode.Host, ZoneReady: true, ManualPulls: true } &&
        hostRunParams != null && pendingEntered == null;

    // Structural changes need a fresh roster and job models. End only the pull,
    // keep this instance and transport, and reuse normal readiness on re-entry.
    internal bool ReopenSetup()
    {
        if (!CanReopenSetup) return false;
        returningToOpening = true;
        try
        {
            Plugin.Game.ResetForPreparation();
            BroadcastRunEnded(returnedToInn: false);
        }
        finally { returningToOpening = false; }
        return true;
    }

    internal bool CanReturnToOpening =>
        IsHost && IsConnected && !returningToOpening && running && pendingEntered == null && hostRunParams != null &&
        Plugin.Game is { Mode: SessionMode.Host, ZoneReady: true, ManualPulls: true } game &&
        (game.ActiveScenario != null || game.Opening is { Requested: true });

    internal bool ReturnToRoomOpening()
    {
        var game = Plugin.Game;
        if (!CanReturnToOpening) return false;
        returningToOpening = true;
        try
        {
            game.ResetForPreparation();
            BroadcastRunEnded(returnedToInn: false);
            ActuallyStartScenario();
        }
        finally { returningToOpening = false; }
        return true;
    }

    private void OnOwnerReset()
    {
        // A stop while waiting has no ActiveScenario edge for TickRun to observe.
        if (!returningToOpening && IsHost && running && !hostScenarioStarted && Plugin.Game.ActiveScenario == null)
            BroadcastRunEnded(returnedToInn: false);
    }

    private bool MatchesPull(Guid pull) => pull == Session.PullId || pull == Guid.Empty && !Plugin.Game.ManualPulls;
}
