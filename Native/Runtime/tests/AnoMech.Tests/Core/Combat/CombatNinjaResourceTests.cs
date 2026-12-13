using AnoMech.Core.Combat;

namespace AnoMech.Tests;

public sealed class CombatNinjaResourceTests
{
    [TestCase(94, true, false)]
    [TestCase(95, false, false)]
    [TestCase(95, true, true)]
    [TestCase(100, false, true)]
    public void ReservesEnoughNinkiForTheNextBunshin(int ninki, bool earnsFive, bool canSpend) =>
        Assert.That(CombatNinja90Rotation.CanPayForBunshinAfterSpender(ninki, earnsFive), Is.EqualTo(canSpend));
}
