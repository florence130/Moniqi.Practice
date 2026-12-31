using AnoMech.Control;

namespace AnoMech.Tests;

public sealed class PracticeAcknowledgementTests
{
    [TestCase(true, false, 0f, false, false)]
    [TestCase(false, true, 0f, false, false)]
    [TestCase(false, false, .1f, false, false)]
    [TestCase(false, false, float.NaN, false, false)]
    [TestCase(false, false, 0f, true, false)]
    [TestCase(false, false, 0f, false, true)]
    public void BusyInputRestartsTheIdleWindow(bool cast, bool queue, float animation, bool timed, bool ground)
    {
        var watch = new PracticeAcknowledgement();
        bool Idle(double now) => watch.Ready(now, 9, 9, 8, false, false, 0, false, false);
        Assert.That(Idle(0), Is.False);
        Assert.That(watch.Ready(1, 9, 9, 8, cast, queue, animation, timed, ground), Is.False);
        Assert.That(Idle(2), Is.False);
        Assert.That(Idle(2.99), Is.False);
        Assert.That(Idle(3), Is.True);
    }

    [Test]
    public void ANewRequestOrResponseCannotInheritThePreviousTimeout()
    {
        var watch = new PracticeAcknowledgement();
        bool Ready(double now, ushort used, ushort handled) => watch.Ready(now, 9, used, handled, false, false, 0, false, false);
        Assert.That(Ready(0, 9, 7), Is.False);
        Assert.That(Ready(2, 9, 8), Is.False);
        Assert.That(Ready(4, 10, 8), Is.False);
        Assert.That(Ready(6, 9, 8), Is.False);
        Assert.That(Ready(8, 9, 9), Is.False);
    }
}
