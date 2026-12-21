using AnoMech.Core.Game;

namespace AnoMech.Multiplayer;

public sealed partial class MultiplayerManager
{
    internal static float? CountdownDeadline(RunClockState clock, float poseLead)
    {
        if (clock.CountdownDue is not > 0 || !float.IsFinite(clock.EventClock) ||
            !float.IsFinite(clock.CountdownDue.Value) || clock.CountdownDue > clock.EventClock + PullCountdown.Maximum + .25f ||
            clock.CountdownDue <= clock.EventClock) return null;
        return clock.CountdownDue + poseLead;
    }

    private static void ApplyCountdown(RunClockState clock, float poseLead)
    {
        // A delayed pull can start after the first clock. Lock the first valid deadline against jitter.
        if (Plugin.Game.LastRun is { Mode: SessionMode.Peer, Ended: false } session)
            session.OpeningCountdownDue ??= CountdownDeadline(clock, poseLead);
    }

    internal float? PeerCountdownRemaining()
    {
        if (!PeerInRun || !peerRunStarted || peerRunStartPending || !eventClockSynced ||
            Plugin.Game.LastRun is not { Ended: false, OpeningCountdownDue: float due }) return null;
        return System.Math.Min(PullCountdown.Maximum, due - Plugin.Game.Events.Elapsed);
    }
}
