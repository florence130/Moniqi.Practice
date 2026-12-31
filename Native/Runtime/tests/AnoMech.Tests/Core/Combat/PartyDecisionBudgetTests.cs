using AnoMech.Core.Combat;

namespace AnoMech.Tests;

public sealed class PartyDecisionBudgetTests
{
    [TestCase(0)]
    [TestCase(-1)]
    public void AllowanceMustBePositive(int value) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new PartyDecisionBudget(value));

    [Test]
    public void SkippedFramesKeepCreditButOneDecisionPassSpendsUnusedSeats()
    {
        var budget = new PartyDecisionBudget(2);
        Assert.That(budget.Accrue(0), Is.EqualTo(2));
        Assert.That(budget.Accrue(1f / 30), Is.EqualTo(2));
        Assert.That(budget.MustRun, Is.False);
        var allowance = budget.Accrue(2f / 30);
        Assert.That(allowance, Is.EqualTo(4));
        Assert.That(budget.MustRun, Is.True);
        budget.Spend(allowance);
        Assert.That(budget.MustRun, Is.False);
        Assert.That(budget.Accrue(2f / 30), Is.EqualTo(2));
    }

    [Test]
    public void SlowFramesEarnExtraDecisionsUpToFourFrames()
    {
        var budget = new PartyDecisionBudget(3);
        budget.Spend(budget.Accrue(0));
        var slow = budget.Accrue(.1f);
        Assert.That(slow, Is.EqualTo(9));
        budget.Spend(slow);
        Assert.That(budget.Accrue(60), Is.EqualTo(12));
    }

    [Test]
    public void EqualDeadlinesKeepTheRotatedOrderAndCarryTheirOwnCooldown()
    {
        Span<PartyDecisionSeat> seats = stackalloc PartyDecisionSeat[5];
        new PartyDecisionSeat(3, false, 1, 2, 1.3).Insert(seats, 0);
        new PartyDecisionSeat(4, false, 1, 2, 1.1).Insert(seats, 1);
        new PartyDecisionSeat(0, false, 1, 1, 2.2).Insert(seats, 2);
        new PartyDecisionSeat(1, false, 0, 3, 0).Insert(seats, 3);
        new PartyDecisionSeat(2, true, 2, 4, .2).Insert(seats, 4);
        Assert.That(seats.ToArray().Select(seat => seat.Index), Is.EqualTo(new[] { 2, 1, 0, 3, 4 }));
        Assert.That(seats[3].Gcd, Is.EqualTo(1.3));
    }

    [Test]
    public void UnlimitedModeNeverForcesAnExtraPass()
    {
        var budget = new PartyDecisionBudget(int.MaxValue);
        Assert.That(budget.Limited, Is.False);
        budget.Spend(budget.Accrue(0));
        Assert.That(budget.Accrue(60), Is.EqualTo(int.MaxValue));
        Assert.That(budget.MustRun, Is.False);
    }
}
