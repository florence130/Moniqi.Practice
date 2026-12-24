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
        // Lock the first valid deadline against jitter. A host attack can shorten
        // that deadline to the current clock. Do not restart it on a late packet.
        if (Plugin.Game.LastRun is { Mode: SessionMode.Peer, Ended: false } session)
        {
            if (session.OpeningCountdownDue is { } previous && clock.CountdownDue is >= 0 and var pulled &&
                float.IsFinite(clock.EventClock) && pulled <= clock.EventClock && pulled + poseLead < previous)
                session.OpeningCountdownDue = pulled + poseLead;
            else session.OpeningCountdownDue ??= CountdownDeadline(clock, poseLead);
        }
    }

    internal float? PeerCountdownRemaining()
    {
        if (!PeerInRun || !peerRunStarted || peerRunStartPending || !eventClockSynced ||
            Plugin.Game.LastRun is not { Ended: false, OpeningCountdownDue: float due }) return null;
        return System.Math.Min(PullCountdown.Maximum, due - Plugin.Game.Events.Elapsed);
    }
}
