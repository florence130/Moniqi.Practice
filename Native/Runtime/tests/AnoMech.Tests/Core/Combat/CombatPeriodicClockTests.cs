using AnoMech.Core.Combat;
namespace AnoMech.Tests;

public sealed class CombatPeriodicClockTests
{
    private static readonly Guid Run = Guid.NewGuid();
    private static CombatPeriodicKey Key() => new(Run, Guid.NewGuid(), Guid.NewGuid(), 100);
    private static CombatPeriodicClock Clock(int capacity = 4, int reservations = 8)
    { var clock = new CombatPeriodicClock(capacity, reservations); clock.Reset(Run, 1); return clock; }
    private static void Add(CombatPeriodicClock clock, CombatPeriodicKey key, double applied = 0, double expiry = 10, bool include = true)
        => Assert.That(clock.TryUpsert(key, 1, applied, 2, 1, expiry, include, "fixture explicit timing, not game calibration", out _), Is.True);

    [TestCase(true, 3)] [TestCase(false, 2)]
    public void ExplicitPhaseAndExpiryBoundary(bool include, int count)
    {
        var clock = Clock(); Add(clock, Key(), expiry: 5, include: include);
        var ticks = clock.ReserveUntil(20, 8);
        Assert.That(ticks.Count, Is.EqualTo(count));
        Assert.That(ticks.Select(t => t.At), Is.EqualTo(include ? new[] { 1d, 3, 5 } : new[] { 1d, 3 }));
        foreach (var tick in ticks) { Assert.That(clock.TryConsume(tick), Is.True); Assert.That(clock.TryConsume(tick), Is.False); }
        Assert.That(clock.EffectCount, Is.Zero);
    }

    [Test]
    public void LargeDeltaDrainsBoundedBacklogWithoutDuplicateOrLostTicks()
    {
        var clock = Clock(reservations: 2); Add(clock, Key(), expiry: 9);
        var seen = new List<double>();
        while (clock.EffectCount > 0)
        {
            var ticks = clock.ReserveUntil(100, 1000);
            Assert.That(ticks.Count, Is.InRange(1, 2));
            Assert.That(clock.ReserveUntil(100, 1).Count, Is.Zero);
            foreach (var tick in ticks) { seen.Add(tick.At); Assert.That(clock.TryConsume(tick), Is.True); }
        }
        Assert.That(seen, Is.EqualTo(new[] { 1d, 3, 5, 7, 9 }));
    }

    [Test]
    public void RefreshInvalidatesOldQueueButIndependentSourceCoexists()
    {
        var clock = Clock(); var key = Key(); var other = key with { SourceId = Guid.NewGuid() };
        Add(clock, key); Add(clock, other);
        var first = clock.ReserveUntil(1, 8);
        Add(clock, key, applied: 1, expiry: 9);
        Assert.That(clock.TryConsume(first.Single(t => t.Effect.Key == key)), Is.False);
        Assert.That(clock.TryConsume(first.Single(t => t.Effect.Key == other)), Is.True);
        var next = clock.ReserveUntil(3, 8);
        Assert.That(next.Count, Is.EqualTo(2));
        Assert.That(next.Select(t => t.At), Is.All.EqualTo(3));
        Assert.That(clock.Cancel(key), Is.True);
        Assert.That(clock.TryConsume(next.Single(t => t.Effect.Key == key)), Is.False);
        Assert.That(clock.TryConsume(next.Single(t => t.Effect.Key == other)), Is.True);
        var later = clock.ReserveUntil(5, 8).Single();
        clock.Reset(Run, 2);
        Assert.That(clock.IsCurrent(later), Is.False);
        Assert.That(clock.TryConsume(later), Is.False);
        Assert.That(clock.EffectCount, Is.Zero);
        Assert.That(clock.TryUpsert(key, 1, 0, 2, 1, 10, true, "stale run", out _), Is.False);
    }

    [Test]
    public void InvalidTimingIdentityCapacityAndReversedClockAreRejected()
    {
        var clock = Clock(1); var key = Key(); Add(clock, key);
        Assert.That(clock.TryUpsert(Key(), 1, 0, 2, 1, 10, true, "capacity", out _), Is.False);
        foreach (var interval in new[] { 0d, -1, double.NaN, double.PositiveInfinity })
            Assert.That(clock.TryUpsert(key, 1, 0, interval, 1, 10, true, "bad interval", out _), Is.False);
        Assert.That(clock.TryUpsert(key, 1, 0, 2, double.NaN, 10, true, "bad phase", out _), Is.False);
        Assert.That(clock.TryUpsert(key, 1, 0, 2, 1, double.PositiveInfinity, true, "bad expiry", out _), Is.False);
        Assert.That(clock.TryUpsert(key, 1, 0, 2, 1, 10, true, "", out _), Is.False);
        Assert.That(clock.TryUpsert(key with { RunId = Guid.NewGuid() }, 1, 0, 2, 1, 10, true, "wrong run", out _), Is.False);
        clock.ReserveUntil(4, 1);
        Assert.Throws<ArgumentOutOfRangeException>(() => clock.ReserveUntil(3, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => clock.ReserveUntil(double.NaN, 1));
        Assert.That(clock.TryUpsert(key, 1, 3, 2, 1, 10, true, "retroactive", out _), Is.False);
        Assert.That(clock.EffectCount, Is.EqualTo(1));
    }
}

