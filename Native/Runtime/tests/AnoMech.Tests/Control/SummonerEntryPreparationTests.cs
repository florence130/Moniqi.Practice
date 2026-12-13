using System;
using AnoMech.Control;
using NUnit.Framework;

namespace AnoMech.Tests.Control;

[TestFixture]
public class SummonerEntryPreparationTests
{
    [Test]
    public void WaitsForClientRegistrationAndEntryReadinessWithoutRepeatingTheCast()
    {
        var now = DateTime.UtcNow;
        var prep = new SummonerEntryPreparation(now);
        int summons = 0, entries = 0;
        bool Step(bool registered, bool ready) => prep.Advance(now, true, () => registered, () => ready,
            () => summons++, () => entries++);
        Assert.That(Step(false, false), Is.False);
        Assert.That(summons, Is.Zero);
        Assert.That(Step(false, true), Is.False);
        Assert.That(Step(false, true), Is.False);
        Assert.That(Step(true, false), Is.False);
        Assert.That(entries, Is.Zero);
        Assert.That(Step(true, true), Is.True);
        Assert.That(Step(true, true), Is.True);
        Assert.That((summons, entries), Is.EqualTo((1, 1)));
    }

    [Test]
    public void AlreadyRegisteredPetEntersWithoutRecasting()
    {
        var now = DateTime.UtcNow;
        var entered = false;
        Assert.That(new SummonerEntryPreparation(now).Advance(now, true, () => true, () => true,
            () => Assert.Fail("unexpected cast"), () => entered = true), Is.True);
        Assert.That(entered, Is.True);
    }

    [TestCase(true, 10)]
    [TestCase(false, 1)]
    public void TimeoutOrChangeOfPlayerStopsPendingEntry(bool samePlayer, int seconds)
    {
        var now = DateTime.UtcNow;
        var prep = new SummonerEntryPreparation(now);
        Assert.That(prep.Advance(now, true, () => false, () => true, () => {}, () => Assert.Fail()), Is.False);
        Assert.Throws<InvalidOperationException>(() => prep.Advance(now.AddSeconds(seconds), samePlayer,
            () => true, () => true, () => Assert.Fail(), () => Assert.Fail()));
    }
}
