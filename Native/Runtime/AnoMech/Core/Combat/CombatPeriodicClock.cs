using System;
using System.Collections.Generic;
using System.Linq;

namespace AnoMech.Core.Combat;

public readonly record struct CombatPeriodicKey(Guid RunId, Guid SourceId, Guid TargetId, uint StatusId);
public sealed record CombatPeriodicEffect(CombatPeriodicKey Key, long Generation, long Revision,
    double AppliedAt, double Interval, double PhaseOrigin, double ExpiresAt, bool IncludeExpiryTick, string SourceReference);
public sealed record CombatPeriodicTick(CombatPeriodicEffect Effect, long Ordinal, double At);

/// <summary>Explicit reference timing only; reservations neither apply effects nor establish native/server timing.</summary>
public sealed class CombatPeriodicClock
{
    private sealed class Entry(CombatPeriodicEffect effect, long ordinal)
    {
        public readonly CombatPeriodicEffect Effect = effect;
        public long NextOrdinal = ordinal;
        public bool Exhausted;
        public double NextAt => Effect.PhaseOrigin + NextOrdinal * Effect.Interval;
    }
    private readonly Dictionary<CombatPeriodicKey, Entry> effects = new();
    private readonly HashSet<CombatPeriodicTick> pending = new(ReferenceEqualityComparer.Instance);
    private readonly int capacity;
    private readonly int reservationCapacity;
    private Guid runId;
    private long generation;
    private long revision;
    private double observedAt = double.NegativeInfinity;
    public int EffectCount => effects.Count;
    public int PendingCount => pending.Count;

    public CombatPeriodicClock(int capacity, int reservationCapacity)
    {
        if (capacity <= 0 || reservationCapacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
        this.capacity = capacity; this.reservationCapacity = reservationCapacity;
    }

    public void Reset(Guid runId, long generation)
    {
        if (runId == Guid.Empty || generation < 0) throw new ArgumentException("A run identity and nonnegative generation are required.");
        effects.Clear(); pending.Clear(); this.runId = runId; this.generation = generation;
        observedAt = double.NegativeInfinity;
    }

    public bool TryUpsert(CombatPeriodicKey key, long generation, double appliedAt, double interval,
        double phaseOrigin, double expiresAt, bool includeExpiryTick, string sourceReference, out CombatPeriodicEffect? effect)
    {
        effect = null;
        PruneCompleted();
        if (runId == Guid.Empty || key.RunId != runId || generation != this.generation || key.SourceId == Guid.Empty ||
            key.TargetId == Guid.Empty || key.StatusId == 0 || string.IsNullOrWhiteSpace(sourceReference) ||
            !double.IsFinite(appliedAt) || !double.IsFinite(interval) || !double.IsFinite(phaseOrigin) ||
            !double.IsFinite(expiresAt) || interval <= 0 || expiresAt <= appliedAt || appliedAt < observedAt ||
            !effects.ContainsKey(key) && effects.Count >= capacity) return false;
        var first = Math.Floor((appliedAt - phaseOrigin) / interval) + 1;
        if (!double.IsFinite(first) || first < long.MinValue || first >= long.MaxValue) return false;
        var ordinal = (long)first;
        var next = phaseOrigin + ordinal * interval;
        if (!double.IsFinite(next) || next <= appliedAt) return false;
        Cancel(key);
        effect = new(key, generation, ++revision, appliedAt, interval, phaseOrigin, expiresAt, includeExpiryTick, sourceReference);
        effects.Add(key, new(effect, ordinal));
        observedAt = appliedAt;
        return true;
    }

    public bool HasPendingThrough(CombatPeriodicKey key, double now) => pending.Any(t => t.Effect.Key == key && t.At <= now) ||
        effects.TryGetValue(key, out var e) && !e.Exhausted && e.NextAt <= now &&
        (e.Effect.IncludeExpiryTick ? e.NextAt <= e.Effect.ExpiresAt : e.NextAt < e.Effect.ExpiresAt);

    public bool Cancel(CombatPeriodicKey key)
    {
        pending.RemoveWhere(t => t.Effect.Key == key);
        return effects.Remove(key);
    }

    public bool IsCurrent(CombatPeriodicTick tick) => effects.TryGetValue(tick.Effect.Key, out var entry) &&
        ReferenceEquals(entry.Effect, tick.Effect) && tick.Effect.Generation == generation;

    public bool TryConsume(CombatPeriodicTick tick)
    {
        if (!IsCurrent(tick) || !pending.Remove(tick)) return false;
        PruneCompleted();
        return true;
    }

    private void PruneCompleted()
    {
        foreach (var pair in effects.Where(p =>
            (p.Value.Exhausted || (p.Value.Effect.IncludeExpiryTick ? p.Value.NextAt > p.Value.Effect.ExpiresAt : p.Value.NextAt >= p.Value.Effect.ExpiresAt)) &&
            !pending.Any(t => t.Effect.Key == p.Key)).ToArray()) effects.Remove(pair.Key);
    }

    public IReadOnlyList<CombatPeriodicTick> ReserveUntil(double now, int maxTicks)
    {
        if (!double.IsFinite(now) || now < observedAt || maxTicks <= 0) throw new ArgumentOutOfRangeException(nameof(now));
        observedAt = now;
        var result = new List<CombatPeriodicTick>();
        var available = Math.Min(maxTicks, reservationCapacity - pending.Count);
        while (result.Count < available)
        {
            var entry = effects.Values.Where(e => !e.Exhausted && e.NextAt <= now && double.IsFinite(e.NextAt) &&
                    (e.Effect.IncludeExpiryTick ? e.NextAt <= e.Effect.ExpiresAt : e.NextAt < e.Effect.ExpiresAt))
                .OrderBy(e => e.NextAt).ThenBy(e => e.Effect.Revision).FirstOrDefault();
            if (entry == null) break;
            var tick = new CombatPeriodicTick(entry.Effect, entry.NextOrdinal, entry.NextAt);
            pending.Add(tick); result.Add(tick);
            if (entry.NextOrdinal == long.MaxValue) entry.Exhausted = true;
            else
            {
                entry.NextOrdinal++;
                if (entry.NextAt <= tick.At) entry.Exhausted = true;
            }
        }
        PruneCompleted();
        return result;
    }
}
