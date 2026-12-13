using AnoMech.Core.Game;

namespace AnoMech.Multiplayer;

public sealed partial class MultiplayerManager
{
    // Both Dragonsong room variants start at event time zero. Peers skip Scenario.Run,
    // so late joins read the synchronized clock instead of replaying announcements.
    internal float? PeerCountdownRemaining()
    {
        if (!PeerInRun || !peerRunStarted || peerRunStartPending || !eventClockSynced ||
            hostClockAtStart is not { } clock || Plugin.Game.ActiveScenario is not RoomDragonsongRun { BlockIndex: 0 } ||
            Plugin.Game.LastRun is not { Ended: false } session) return null;
        // Freeze the pose correction for this run so ping jitter cannot replay a second.
        session.OpeningCountdownDue ??= PullCountdown.Seconds + HostClockTarget(clock, hostClockReceivedAt).PoseLead;
        return System.Math.Min(PullCountdown.Seconds, session.OpeningCountdownDue.Value - Plugin.Game.Events.Elapsed);
    }
}
