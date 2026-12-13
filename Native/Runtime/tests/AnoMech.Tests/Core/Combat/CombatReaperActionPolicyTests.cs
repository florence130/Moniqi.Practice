using AnoMech.Core.Combat;

namespace AnoMech.Tests;

public sealed class CombatReaperActionPolicyTests
{
    [TestCase(24394u, true, false, true)]
    [TestCase(24385u, true, false, true)]
    [TestCase(24394u, false, true, true)]
    [TestCase(24394u, false, false, false)]
    [TestCase(24398u, true, false, false)]
    [TestCase(36973u, false, true, false)]
    public void PreserveEarnedFinishers(uint requested, bool enshrouded, bool perfectioReady, bool held)
    {
        Assert.That(CombatReaperActionPolicy.HoldsGenerator(requested, enshrouded, perfectioReady), Is.EqualTo(held));
    }
}
