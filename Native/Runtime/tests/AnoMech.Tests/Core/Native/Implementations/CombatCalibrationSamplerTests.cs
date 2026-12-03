using System.Buffers.Binary;
using System.Collections.Immutable;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;

namespace AnoMech.Tests.Core.Native.Implementations;

public class CombatCalibrationSamplerTests
{
    private sealed class Clock : TimeProvider
    {
        public long Seconds;
        public override long TimestampFrequency => 1;
        public override long GetTimestamp() => Seconds;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddSeconds(Seconds);
    }
    private Clock clock = null!;
    private CombatCalibrationWindow window = null!;
    private static readonly CalibrationPlayerIdentity Player = new(1, 20, 0x10000, 0x10001, 0, 0x20000);
    private static CombatStatsSnapshot Profile() => new(Player.EntityId, Player.ContentId, 28,
        90, 0, false, 90, 100, 100, 100, 100, 2769, 400, 1754, 800, 400, 400, 400, 400, 100, 100, 2769,
        5, 2769, 0, 0, 0, new(1, true, 30000, 615, 122, 122, 3120, 0, 0), DateTimeOffset.UnixEpoch, []);
    private CalibrationReadback Frame(uint sequence = 1, uint source = 0x10001, uint? response = null, bool sourceConfirmed = false, bool targetConfirmed = false)
    {
        var entries = Enumerable.Range(0, 32).Select(i =>
        {
            var raw = new byte[120]; var effects = new byte[64];
            if (i == 0)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(raw, sequence);
                raw[9] = 1; BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(12), 190);
                BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(24), source);
                raw[32] = sourceConfirmed ? (byte)1 : (byte)0;
                BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(40), Player.EntityId);
                raw[48] = targetConfirmed ? (byte)1 : (byte)0;
                effects[0] = 4; BinaryPrimitives.WriteUInt16LittleEndian(effects.AsSpan(6), 10423);
                effects.CopyTo(raw, 56);
            }
            return new CalibrationEffectSlot(i, i == 0 ? sequence : 0, 0, i == 0 ? (byte)1 : (byte)0, i == 0 ? 190u : 0,
                0, i == 0 ? source : 0, sourceConfirmed, i == 0 ? Player.EntityId : 0, targetConfirmed,
                ImmutableArray.CreateRange(raw), ImmutableArray.CreateRange(effects));
        }).ToImmutableArray();
        var cast = new byte[368]; var responseSequence = response ?? sequence;
        cast[68] = 1; BinaryPrimitives.WriteUInt32LittleEndian(cast.AsSpan(72), 190);
        BinaryPrimitives.WriteUInt32LittleEndian(cast.AsSpan(76), responseSequence);
        BinaryPrimitives.WriteUInt32LittleEndian(cast.AsSpan(80), sequence + 100);
        BinaryPrimitives.WriteUInt64LittleEndian(cast.AsSpan(88), Player.EntityId); cast[344] = 1;
        return new(clock.GetUtcNow(), Player, true, 10000, 20000, 10000,
            new(0, 1, 190, responseSequence, sequence + 100, 1, 0, ImmutableArray.Create<ulong>(Player.EntityId), ImmutableArray.CreateRange(cast)), entries,
            Profile(), ImmutableDictionary<int, uint>.Empty.Add(68, 28).Add(72, 90));
    }
    [SetUp] public void Setup() { clock = new(); window = new(clock); }
    private void Arm()
    {
        Assert.That(window.Arm(Frame(), Frame(), out _), Is.True);
        Assert.That(window.Baseline, Is.Not.Null);
        Assert.That(window.Baseline!.ArmId, Is.EqualTo(window.Status.ArmId));
        Assert.That(window.Baseline.First.Slots[0].GlobalSequence, Is.EqualTo(1));
    }

    [Test]
    public void ExistingResidualsAndConfirmationChangesCannotBecomeFreshSamples()
    {
        Arm(); var old = Frame(1, sourceConfirmed: true, targetConfirmed: true);
        Assert.That(window.ShouldInspect(old), Is.False);
        Assert.That(window.Observe(old, old), Is.Null);
        Assert.That(window.Samples, Is.Empty);
    }
    [Test]
    public void NewMatchingSequenceRetainsTwoIndependentRawCopiesOnlyOnce()
    {
        Arm(); var first = Frame(2); var second = Frame(2) with { Profile = Profile() with { CapturedAt = DateTimeOffset.UnixEpoch.AddMilliseconds(1) } };
        Assert.That(window.ShouldInspect(first), Is.True);
        var sample = window.Observe(first, second);
        Assert.That(sample, Is.Not.Null);
        Assert.That(sample!.First.Slots[0].RawEightEffects[0], Is.EqualTo(4));
        Assert.That(sample.First.Slots[0].RawEntry, Is.EqualTo(sample.Second.Slots[0].RawEntry));
        Assert.That(sample.First.Slots[0].RawEntry.Equals(sample.Second.Slots[0].RawEntry), Is.False);
        Assert.That(window.Observe(first, second), Is.Null);
        Assert.That(window.Samples, Has.Count.EqualTo(1));
    }
    [Test]
    public void OtherSourceAndMismatchedCastResponseAreRejected()
    {
        Arm(); var wrongSource = Frame(2, source: 0x10002); var wrongSequence = Frame(3, response: 4);
        Assert.That(window.ShouldInspect(wrongSource), Is.False);
        Assert.That(window.Observe(wrongSource, wrongSource), Is.Null);
        Assert.That(window.ShouldInspect(wrongSequence), Is.False);
        Assert.That(window.Observe(wrongSequence, wrongSequence), Is.Null);
    }
    [Test]
    public void ChangedRawCopiesAreSkippedPermanentlyForThatSequence()
    {
        Arm(); var first = Frame(2); var second = Frame(2, targetConfirmed: true);
        Assert.That(window.Observe(first, second), Is.Null);
        Assert.That(window.Status.SkippedCount, Is.EqualTo(1));
        Assert.That(window.Observe(second, second), Is.Null);
    }
    [Test]
    public void DifferentProfileOrGlobalsCannotMixWithArmedCalibration()
    {
        Arm(); var changed = Frame(2) with { Profile = Profile() with { Mind = 2770, PrimaryStat = 2770 } };
        Assert.That(window.Observe(changed, changed), Is.Null);
        var globals = Frame(3) with { GlobalNumbers = Frame().GlobalNumbers.SetItem(72, 85) };
        Assert.That(window.Observe(globals, globals), Is.Null);
        Assert.That(window.Samples, Is.Empty);
    }
    [Test]
    public void ProfileChangesBetweenCopiesAreRejected()
    {
        Arm(); var first = Frame(2); var second = Frame(2) with { Profile = Profile() with { CriticalHit = 801 } };
        Assert.That(window.Observe(first, second), Is.Null);
    }
    [Test]
    public void CountdownStartsAtFirstValidResponseAndCompletesAtFiveSamples()
    {
        Arm(); clock.Seconds = 3600;
        Assert.That(window.Status.State, Is.EqualTo("waiting-first-action"));
        Assert.That(window.Status.SamplingStartedAt, Is.Null);
        Assert.That(window.Status.RemainingSeconds, Is.Null);
        Assert.That(window.Observe(Frame(2), Frame(2)), Is.Not.Null);
        Assert.That(window.Status.State, Is.EqualTo("sampling"));
        Assert.That(window.Status.SamplingStartedAt, Is.EqualTo(clock.GetUtcNow()));
        Assert.That(window.Status.RemainingSeconds, Is.EqualTo(90));
        clock.Seconds += 90;
        Assert.That(window.ShouldInspect(Frame(3)), Is.False);
        Assert.That(window.Status.State, Is.EqualTo("expired"));
        Assert.That(window.Arm(Frame(), Frame(), out _), Is.True);
        for (uint sequence = 2; sequence <= 6; sequence++) Assert.That(window.Observe(Frame(sequence), Frame(sequence)), Is.Not.Null);
        Assert.That(window.Status.State, Is.EqualTo("complete"));
        Assert.That(window.Samples, Has.Count.EqualTo(5));
        Assert.That(window.Status.RequiredSamples, Is.EqualTo(5));
        Assert.That(window.Observe(Frame(7), Frame(7)), Is.Null);
    }
    [Test]
    public void OfflineOrChangedIdentityStopsWithoutNativeOwnershipOperations()
    {
        Arm(); Assert.That(window.ShouldInspect(Frame(2) with { NormalOnline = false }), Is.False);
        Assert.That(window.Status.State, Is.EqualTo("unavailable"));
        Assert.That(window.Arm(Frame(), Frame(), out _), Is.True);
        var moved = Frame(2) with { Player = Player with { Address = 0x30000 } };
        Assert.That(window.ShouldInspect(moved), Is.False);
        Assert.That(window.Status.State, Is.EqualTo("unavailable"));
    }
    [Test]
    public void UnstableBaselineOrMissingGlobalsCannotArm()
    {
        Assert.That(window.Arm(Frame(1), Frame(2), out _), Is.False);
        var missing = Frame() with { GlobalNumbers = ImmutableDictionary<int, uint>.Empty };
        Assert.That(window.Arm(missing, missing, out _), Is.False);
        Assert.That(window.Status.State, Is.EqualTo("idle"));
    }

    [Test]
    public void OldResidualsWrongSourcesAndUnstableFirstResponseDoNotStartCountdown()
    {
        Arm(); clock.Seconds = 6000;
        Assert.That(window.ShouldInspect(Frame(1, sourceConfirmed: true)), Is.False);
        Assert.That(window.ShouldInspect(Frame(2, source: 0x10002)), Is.False);
        Assert.That(window.Arm(Frame(), Frame(), out _), Is.False);
        Assert.That(window.Observe(Frame(3), Frame(3, targetConfirmed: true)), Is.Null);
        Assert.That(window.Status.State, Is.EqualTo("waiting-first-action"));
        Assert.That(window.Status.SamplingStartedAt, Is.Null);
        Assert.That(window.Samples, Is.Empty);
        clock.Seconds += 6000;
        Assert.That(window.Observe(Frame(3), Frame(3)), Is.Null);
        Assert.That(window.Observe(Frame(4), Frame(4)), Is.Not.Null);
        Assert.That(window.Status.SamplingStartedAt, Is.EqualTo(clock.GetUtcNow()));
        Assert.That(window.Samples, Has.Count.EqualTo(1));
    }

    [TestCase(false)] [TestCase(true)]
    public void SessionEpochChangeDiscardsWaitingOrSamplingEvenWhenPlayerIdentityIsReused(bool sampling)
    {
        Arm();
        if (sampling) Assert.That(window.Observe(Frame(2), Frame(2)), Is.Not.Null);
        Assert.That(window.ShouldInspect(Frame(3) with { SessionEpoch = 1 }), Is.False);
        Assert.That(window.Status.State, Is.EqualTo("discarded"));
        Assert.That(window.Observe(Frame(4), Frame(4)), Is.Null);
    }

    [Test]
    public void DifferentRuntimeOwnerCannotReuseAWaitingCalibration()
    {
        Arm();
        Assert.That(window.ShouldInspect(Frame(2) with { Player = Player with { RuntimeId = Guid.NewGuid() } }), Is.False);
        Assert.That(window.Status.State, Is.EqualTo("unavailable"));
        Assert.That(window.Samples, Is.Empty);
    }

    [Test]
    public void AReusedPlayerEntityInAnotherProcessCannotSupplyTheFifthSample()
    {
        Arm();
        for (uint sequence = 2; sequence <= 5; sequence++) Assert.That(window.Observe(Frame(sequence), Frame(sequence)), Is.Not.Null);
        var foreign = Frame(6) with { Player = Player with { ProcessId = 2, ProcessStartUtcTicks = 30 } };
        Assert.That(window.Observe(foreign, foreign), Is.Null);
        Assert.That(window.Status.State, Is.EqualTo("unavailable"));
        Assert.That(window.Samples, Has.Count.EqualTo(4));
    }

    [Test]
    public void WaitingCanBeCancelledAndOnlyExplicitRearmCreatesANewWindow()
    {
        Arm(); var oldArm = window.Status.ArmId;
        window.Stop("stopped", "Cancelled by the user.");
        clock.Seconds = 7200;
        Assert.That(window.ShouldInspect(Frame(2)), Is.False);
        Assert.That(window.Status.State, Is.EqualTo("stopped"));
        Assert.That(window.Arm(Frame(2), Frame(2), out _), Is.True);
        Assert.That(window.Status.ArmId, Is.Not.EqualTo(oldArm));
        Assert.That(window.ShouldInspect(Frame(2)), Is.False);
        Assert.That(window.Status.State, Is.EqualTo("waiting-first-action"));
        Assert.That(window.Observe(Frame(3), Frame(3)), Is.Not.Null);
    }

    [Test]
    public void TenMinuteBudgetIsMeasuredAfterFirstResponseOnly()
    {
        window = new(clock, TimeSpan.FromMinutes(10)); Arm();
        clock.Seconds = 86400;
        Assert.That(window.Observe(Frame(2), Frame(2)), Is.Not.Null);
        Assert.That(window.Status.RemainingSeconds, Is.EqualTo(600));
        clock.Seconds += 599;
        Assert.That(window.Status.RemainingSeconds, Is.EqualTo(1));
        Assert.That(window.Observe(Frame(3), Frame(3)), Is.Not.Null);
        clock.Seconds++;
        Assert.That(window.Observe(Frame(4), Frame(4)), Is.Null);
        Assert.That(window.Status.State, Is.EqualTo("expired"));
        Assert.That(window.Samples, Has.Count.EqualTo(2));
    }

    [Test]
    public void ChangedProfileDiscardsInsteadOfWaitingForAnUnrelatedProfileForever()
    {
        Arm(); var changed = Frame(2) with { Profile = Profile() with { Mind = 2770, PrimaryStat = 2770 } };
        Assert.That(window.Observe(changed, changed), Is.Null);
        Assert.That(window.Status.State, Is.EqualTo("discarded"));
        Assert.That(window.Status.SamplingStartedAt, Is.Null);
    }
}
