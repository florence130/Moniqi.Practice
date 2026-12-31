namespace AnoMech.Control;

// Only a full idle second on the same pair of native counters can retire a lost response.
internal sealed class PracticeAcknowledgement
{
    private (ushort Used, ushort Handled, double Since)? pending;
    internal void Reset() => pending = null;

    internal bool Ready(double now, ushort expected, ushort used, ushort handled, bool casting, bool queued,
        float animationLock, bool timedCast, bool targeting)
    {
        if (expected == 0 || used != expected || used == handled || casting || queued || timedCast || targeting ||
            !float.IsFinite(animationLock) || animationLock > 0 || !double.IsFinite(now))
        {
            Reset();
            return false;
        }
        if (pending is not { } last || last.Used != used || last.Handled != handled || now < last.Since)
        {
            pending = (used, handled, now);
            return false;
        }
        if (now - last.Since < 1) return false;
        Reset();
        return true;
    }
}
