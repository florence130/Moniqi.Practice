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
    internal bool ReturnToRoomOpening()
    {
        var game = Plugin.Game;
        if (!IsHost || !running || game.Mode != SessionMode.Host || !game.ZoneReady ||
            !game.ManualPulls || hostRunParams == null || pendingEntered != null ||
            game.ActiveScenario == null && game.Opening is not { Requested: true }) return false;
        game.ResetForPreparation();
        BroadcastRunEnded(returnedToInn: false);
        ActuallyStartScenario();
        return true;
    }

    private void OnOwnerReset()
    {
        // A stop while waiting has no ActiveScenario edge for TickRun to observe.
        if (IsHost && running && !hostScenarioStarted && Plugin.Game.ActiveScenario == null)
            BroadcastRunEnded(returnedToInn: false);
    }

    private bool MatchesPull(Guid pull) => pull == Session.PullId || pull == Guid.Empty && !Plugin.Game.ManualPulls;
}
