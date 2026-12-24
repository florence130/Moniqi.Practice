using System;

namespace AnoMech.Core.Combat;

internal sealed class CombatPlayerModelClock
{
    internal const string Equipped80 = "cn-2026.10.06-native-input-clock80-v1";
    internal const string Actual90 = "cn-2026.10.06-native-input-clock90-v1";
    internal const string ActualMnk100 = "cn-2026.10.06-native-mnk-input-clock100-v1";
    public string Profile { get; }
    public double Origin { get; }
    public double Current { get; private set; }
    public bool Faulted { get; private set; }
    private bool advancing;

    private CombatPlayerModelClock(string profile, double now)
    {
        if (!double.IsFinite(now) || now < 0) throw new ArgumentOutOfRangeException(nameof(now));
        Profile = profile; Origin = Current = now;
    }

    internal static CombatPlayerModelClock ForEquipment(CombatEquipment90 equipment, uint job, int level, double now)
    {
        if (equipment.Practice.JobId != job || equipment.Practice.Level != level || equipment.Sync.Equipment().Level != level)
            throw new InvalidOperationException("Player clock and selected equipment must have the same job and level.");
        return equipment.Sync.IsLevel80() ? new(Equipped80, now) : Select(job, level, true, false, now)!;
    }

    internal static CombatPlayerModelClock? Select(uint job, int level, bool actualDsr, bool actualMnk100, double now)
    {
        if (!actualDsr && !actualMnk100) return null;
        if (actualDsr && !actualMnk100 && level == 90 && CombatJobCatalog.Find(job) != null)
            return new(Actual90, now);
        if (actualMnk100 && !actualDsr && job == 20 && level == 100)
            return new(ActualMnk100, now);
        throw new InvalidOperationException("A selected player clock requires its matching actual-equipment owner.");
    }

    internal void AdvanceTo(double now, Action<double> advance)
    {
        if (Faulted || advancing) throw new InvalidOperationException("The player clock cannot replay an uncertain or reentrant advance.");
        var elapsed = now - Current;
        if (!double.IsFinite(now) || elapsed < 0 || elapsed > 30)
        {
            Faulted = true;
            throw new ArgumentOutOfRangeException(nameof(now));
        }
        if (elapsed == 0) return;
        // Reserve elapsed time before effects call back; a partial advance must never be replayed.
        Current = now; advancing = true;
        try { advance(elapsed); }
        catch { Faulted = true; throw; }
        finally { advancing = false; }
    }

    internal double SourceEventTime(double worldTime, double sourceTime)
    {
        if (Faulted || !double.IsFinite(worldTime) || !double.IsFinite(sourceTime) || sourceTime < 0)
            throw new InvalidOperationException("The event requires a valid selected player clock and source snapshot.");
        return sourceTime + (worldTime - Current);
    }
}
