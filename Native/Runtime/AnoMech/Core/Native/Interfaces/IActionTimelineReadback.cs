namespace AnoMech.Core.Native.Interfaces;

public readonly record struct ActionTimelinePlayback(bool Present, float Timestamp);

public interface IActionTimelineReadback
{
    // Unavailable is not completed; Timestamp retains the scheduler's opaque native units.
    bool TryReadActionTimeline(ushort timelineId, out ActionTimelinePlayback playback);
}
