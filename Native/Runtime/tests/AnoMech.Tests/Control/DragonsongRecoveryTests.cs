using AnoMech.Scenarios.Dragonsong;

namespace AnoMech.Tests;

public sealed class DragonsongRecoveryTests
{
    [TestCase(12.15f, 44u, 0, 25, false)]
    [TestCase(12.15f, 44u, 0, 44, true)]
    [TestCase(12.15f, 44u, 1, 44, false)]
    [TestCase(12.15f, 35u, 0, 25, true)]
    [TestCase(32f, 36u, 0, 40, false)]
    [TestCase(32f, 35u, 0, 40, true)]
    public void KnightPhysickChecksTheNextSwingWithoutPredictingTheOtherHealer(
        float time, uint health, int shield, int nextDamage, bool allowed)
        => Assert.That(DragonsongRecovery.AllowKnightPhysick(time, health, 100, shield, nextDamage), Is.EqualTo(allowed));
}
