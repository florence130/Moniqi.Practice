#nullable enable
using System;
using System.Diagnostics;
using AnoMech.Core;
using AnoMech.Core.Game;

namespace AnoMech.Control;

// These are timestamp boundaries on the framework thread. The one-second report includes
// room and UI work in gameMs, while the slow-frame report itemizes them separately.
internal readonly record struct PracticeFrameSample(long Start, long Game, long AfterGame, long Control, long End)
{
    private static double Elapsed(long from, long to) => Stopwatch.GetElapsedTime(from, to).TotalMilliseconds;
    internal double TotalMs => Elapsed(Start, End);
    internal double NativeMs => Elapsed(Start, Game);
    internal double GameMs => Elapsed(Game, AfterGame);
    internal double RoomAndUiMs => Elapsed(AfterGame, Control);
    internal double GameAndRoomMs => Elapsed(Game, Control);
    internal double ControlMs => Elapsed(Control, End);
}

internal sealed class PracticeFrameTiming
{
    private long observedSnapshots;
    private long nextSnapshotReport;
    private long nextFrameReport;
    private long nextSlowReport;
    private long nextPullReport;
    private FrameTotals totals;

    internal void ObserveSnapshot(ControlRuntime? control)
    {
        if (control == null || control.SnapshotsCaptured == observedSnapshots) return;
        observedSnapshots = control.SnapshotsCaptured;
        var now = Environment.TickCount64;
        if (control.LastSnapshotMilliseconds < 16 || now < nextSnapshotReport) return;
        nextSnapshotReport = now + 5000;
        DiagnosticLog.Warn($"[ControlSnapshot] Capture and copy took {control.LastSnapshotMilliseconds:F2}ms.");
    }

    internal void Record(Game game, float delta, in PracticeFrameSample sample)
    {
        var now = Environment.TickCount64;
        if (sample.TotalMs >= 25) ReportSlowFrame(game, sample, now);
        if (game.ActiveScenario == null)
        {
            totals = default;
            return;
        }
        totals.Add(delta, sample);
        if (now < nextFrameReport) return;
        nextFrameReport = now + 1000;
        DiagnosticLog.Info($"[PracticeFrame] frames={totals.Frames} seconds={totals.Seconds:F3} maxFrame={totals.MaxFrame:F3} " +
            $"nativeMs={totals.NativeMs:F2} gameMs={totals.GameMs:F2} controlMs={totals.ControlMs:F2} " +
            $"worstControlMs={totals.WorstControlMs:F2}; engine {EmbeddedJobEngine.Timing.Drain()}.");
        totals = default;
    }

    private void ReportSlowFrame(Game game, in PracticeFrameSample sample, long now)
    {
        if (game.CombatSession is not { Ended: false } session) return;
        var elapsed = game.Events.Elapsed;
        var remaining = game.Opening is { } opening ? opening.Remaining : (session.OpeningCountdownDue ?? 0) - elapsed;
        // A slow countdown frame must not suppress the sample at pull.
        var nearPull = remaining is >= -1f and <= .25f && game.Opening == null;
        if (now < (nearPull ? nextPullReport : nextSlowReport)) return;
        if (nearPull) nextPullReport = now + 1000;
        else nextSlowReport = now + 2000;
        var stage = nearPull ? "pull" : remaining > 0 ? "countdown" : game.Opening != null ? "waiting" : "run";
        DiagnosticLog.Warn($"[PracticeSlowFrame] mode={game.Mode} stage={stage} elapsed={elapsed:F3} remaining={remaining:F3} " +
            $"totalMs={sample.TotalMs:F2} nativeMs={sample.NativeMs:F2} gameMs={sample.GameMs:F2} " +
            $"roomAndUiMs={sample.RoomAndUiMs:F2} controlMs={sample.ControlMs:F2} " +
            $"engineMs={EmbeddedJobEngine.Timing.FrameMs:F2} created={EmbeddedJobEngine.Timing.FrameCreates} reused={EmbeddedJobEngine.Timing.FrameReused}");
    }

    private struct FrameTotals
    {
        internal int Frames;
        internal double Seconds;
        internal double MaxFrame;
        internal double NativeMs;
        internal double GameMs;
        internal double ControlMs;
        internal double WorstControlMs;

        internal void Add(float delta, in PracticeFrameSample sample)
        {
            Frames++;
            Seconds += delta;
            MaxFrame = Math.Max(MaxFrame, delta);
            NativeMs += sample.NativeMs;
            GameMs += sample.GameAndRoomMs;
            ControlMs += sample.ControlMs;
            WorstControlMs = Math.Max(WorstControlMs, sample.ControlMs);
        }
    }
}
