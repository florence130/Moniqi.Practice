using AnoMech.Core.Native.Implementations;

namespace AnoMech.Tests;

public sealed class NativeRestoreWaitTests
{
    [Test]
    public void ASlowNativeReloadKeepsContainmentUntilAllExistingChecksVerify()
    {
        foreach (var seconds in new[] { 0d, 1, 3.04, 10, 30, 59.99 })
            Assert.That(NativeRestoreWait.Evaluate(true, true, false, true, seconds),
                Is.EqualTo(NativeRestoreDisposition.WaitContained));
        Assert.That(NativeRestoreWait.Evaluate(false, false, false, true, 32),
            Is.EqualTo(NativeRestoreDisposition.Verified));
    }

    [Test]
    public void FinishingTheLoadDoesNotForgiveAnUnverifiedRestoration()
    {
        Assert.That(NativeRestoreWait.Evaluate(true, true, false, true, 12),
            Is.EqualTo(NativeRestoreDisposition.WaitContained));
        Assert.That(NativeRestoreWait.Evaluate(true, false, false, true, 12),
            Is.EqualTo(NativeRestoreDisposition.StopContained));
    }

    [TestCase(true, true)] [TestCase(false, false)]
    public void AnUnsafeStayOrSynchronousUnloadCannotWaitForLoading(bool mustStop, bool mayRetry)
        => Assert.That(NativeRestoreWait.Evaluate(true, true, mustStop, mayRetry, .01),
            Is.EqualTo(NativeRestoreDisposition.StopContained));

    [TestCase(60d)] [TestCase(100d)] [TestCase(double.NaN)] [TestCase(double.PositiveInfinity)] [TestCase(-1d)]
    public void AnUnfinishedOrInvalidLoadNeverAuthorizesRelease(double seconds)
        => Assert.That(NativeRestoreWait.Evaluate(true, true, false, true, seconds),
            Is.EqualTo(NativeRestoreDisposition.StopContained));

    [Test]
    public void NonLoadingBlockersKeepTheirOriginalShortDeadline()
    {
        Assert.That(NativeRestoreWait.Evaluate(true, false, false, true, 2.99),
            Is.EqualTo(NativeRestoreDisposition.WaitContained));
        Assert.That(NativeRestoreWait.Evaluate(true, false, false, true, 3),
            Is.EqualTo(NativeRestoreDisposition.StopContained));
    }
}
