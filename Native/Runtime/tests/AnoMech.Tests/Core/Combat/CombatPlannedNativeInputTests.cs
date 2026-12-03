using System.Numerics;
using AnoMech.Core.Combat;

namespace AnoMech.Tests.Core.Combat;

public sealed class CombatPlannedNativeInputTests
{
    [TestCase(true, true)] [TestCase(false, true)] [TestCase(true, false)]
    public void OriginalNativeAdmissionAndCurrentOwnerAreRequiredBeforeCallingInput(bool current, bool nativeReady)
    {
        ushort sequence = 10; var calls = 0;
        var input = CombatPlannedNativeInput.Submit(16536, 100, null, () => current, () => nativeReady, () => sequence,
            () => { calls++; sequence++; return true; }, _ => null, _ => false, () => false);
        Assert.That(calls, Is.EqualTo(current && nativeReady ? 1 : 0));
        Assert.That(input != null, Is.EqualTo(current && nativeReady));
        Assert.That(input?.CommandConfirmed ?? false, Is.False, "Accepting a native request is not a source confirmation.");
    }

    [TestCase(17215u, false, 11, 11, 3.0, true)] [TestCase(25798u, false, 11, 11, 3.0, true)]
    [TestCase(17215u, false, 11, 10, 3.0, false)] [TestCase(17215u, false, 12, 12, 3.0, false)]
    [TestCase(17215u, false, 11, 11, 2.0, false)] [TestCase(17215u, true, 11, 11, 3.0, false)]
    [TestCase(185u, false, 11, 11, 3.0, false)]
    public void OpeningPetRetriesOnlyAnAcknowledgedMissingSummon(uint action, bool observed, int used, int handled, double elapsed, bool expected)
    {
        ushort sequence = 10;
        var input = CombatPlannedNativeInput.Submit(action, 100, null, () => true, () => true, () => sequence,
            () => { sequence++; return true; }, _ => observed ? new(action, 100, "native-one") : null, _ => false, () => false)!;
        Assert.That(input.CanRetryUnobservedSummon((ushort)used, (ushort)handled, elapsed, 2), Is.EqualTo(expected));
    }

    [Test]
    public void OwnerRetiredDuringAdmissionCannotSubmit()
    {
        var current = true; var calls = 0;
        var input = CombatPlannedNativeInput.Submit(16536, 100, null, () => current, () => { current = false; return true; }, () => 10,
            () => { calls++; return true; }, _ => null, _ => true, () => false);
        Assert.That(input, Is.Null); Assert.That(calls, Is.Zero);
    }

    [TestCase(true, (ushort)10)] [TestCase(false, (ushort)11)] [TestCase(true, (ushort)0)]
    public void AmbiguousOrZeroSourceSequenceCannotConfirmOrBeRetriedAsARefusal(bool accepted, ushort after)
    {
        ushort sequence = 10;
        var input = CombatPlannedNativeInput.Submit(16536, 100, null, () => true, () => true, () => sequence,
            () => { sequence = after; return accepted; }, _ => new(16536, 100, "native-one"), _ => true, () => false)!;
        Assert.That(input.Failed, Is.True); Assert.That(input.CommandConfirmed, Is.False);
        Assert.That(input.State, Is.EqualTo(CombatPlannedNativeState.Uncertain));
    }

    [Test]
    public void DefinitiveNativeRefusalHasNoSourceConfirmation()
    {
        var input = CombatPlannedNativeInput.Submit(16536, 100, null, () => true, () => true, () => 10,
            () => false, _ => new(16536, 100, "native-one"), _ => true, () => false)!;
        Assert.That(input.NativeRequestAccepted, Is.False); Assert.That(input.Failed, Is.False);
        Assert.That(input.CommandConfirmed, Is.False); Assert.That(input.State, Is.EqualTo(CombatPlannedNativeState.NativeRejected));
    }

    [TestCase(16536u, 101ul, "native-one")]
    [TestCase(16545u, 100ul, "native-one")]
    [TestCase(16536u, 100ul, "")]
    public void OnlyTheSameNativeSequenceActionTargetAndSourceIdentityCanConfirm(uint action, ulong target, string sourceSequence)
    {
        ushort sequence = 10;
        var input = CombatPlannedNativeInput.Submit(16536, 100, null, () => true, () => true, () => sequence,
            () => { sequence++; return true; }, n => n == 11 ? new(action, target, sourceSequence) : null, _ => true, () => false)!;
        Assert.That(input.Failed, Is.True); Assert.That(input.CommandConfirmed, Is.False);
    }

    [Test]
    public void DelayedMatchingReceiptConfirmsOnceButCannotRetargetTheRetainedSequence()
    {
        ushort sequence = 10; CombatPlannedSourceInput? source = null; var confirmed = false;
        var input = CombatPlannedNativeInput.Submit(16536, 100, null, () => true, () => true, () => sequence,
            () => { sequence++; return true; }, _ => source, _ => confirmed, () => false)!;
        Assert.That(input.CommandConfirmed, Is.False);
        source = new(16536, 100, "native-one"); Assert.That(input.CommandConfirmed, Is.False);
        confirmed = true; Assert.That(input.CommandConfirmed, Is.True); Assert.That(input.CommandConfirmed, Is.True);
        source = source with { Sequence = "native-two" };
        Assert.That(input.CommandConfirmed, Is.False); Assert.That(input.Failed, Is.True);
    }

    [Test]
    public void OriginalSourceCancellationInvalidatesConfirmation()
    {
        ushort sequence = 10; var confirmed = true;
        var input = CombatPlannedNativeInput.Submit(16536, 100, null, () => true, () => true, () => sequence,
            () => { sequence++; return true; }, _ => new(16536, 100, "native-one"), _ => confirmed, () => false)!;
        Assert.That(input.CommandConfirmed, Is.True);
        confirmed = false; Assert.That(input.CommandConfirmed, Is.False); Assert.That(input.Failed, Is.True);
    }

    [TestCase(0f, 30f, true)] [TestCase(0f, 30.01f, false)] [TestCase(float.NaN, 1f, false)]
    [TestCase(0f, float.PositiveInfinity, false)]
    public void GroundPlacementPreservesOriginalFiniteWorldRange(float sourceX, float pointX, bool expected)
        => Assert.That(CombatPlannedNativeInput.GroundInRange(new(sourceX, 0, 0), new(pointX, 0, 0), 30), Is.EqualTo(expected));

    [Test]
    public void GroundConfirmationMustMatchOriginalHookPointAndSentinelTarget()
    {
        ushort sequence = 10; var point = new Vector3(2, 0, 7);
        var input = CombatPlannedNativeInput.Submit(25862, CombatPlannedNativeInput.GroundTarget, point, () => true, () => true, () => sequence,
            () => { sequence++; return true; }, _ => new(25862, CombatPlannedNativeInput.GroundTarget, "ground", point + Vector3.UnitX), _ => true, () => false)!;
        Assert.That(input.CommandConfirmed, Is.False); Assert.That(input.Failed, Is.True);
    }
}
