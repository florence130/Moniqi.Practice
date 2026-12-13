using AnoMech.Core.Game;

namespace AnoMech.Tests;

public sealed class OpeningCountdownClockTests
{
    [Test]
    public void LoadingFrameCountsDuringOpeningOnly()
    {
        Assert.That(PullCountdown.OpeningStep(1.525f, .25f, 15, 1), Is.EqualTo(1.525f));
        Assert.That(PullCountdown.OpeningStep(3, .25f, 2, 2), Is.EqualTo(1));
        Assert.That(PullCountdown.OpeningStep(3, .25f, 0, 1), Is.EqualTo(.25f));
        Assert.That(PullCountdown.OpeningStep(3, .25f, 2, 0), Is.EqualTo(.25f));
    }

    [TestCase(13f, 13)]
    [TestCase(12.01f, 13)]
    [TestCase(12f, 12)]
    [TestCase(3.4f, 4)]
    [TestCase(0f, 0)]
    [TestCase(-1f, 0)]
    public void DisplaysOnlyCurrentSecond(float remaining, int expected) =>
        Assert.That(PullCountdown.DisplaySeconds(remaining), Is.EqualTo(expected));
}
