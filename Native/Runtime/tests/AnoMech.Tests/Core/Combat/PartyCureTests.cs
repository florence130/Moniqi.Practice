using AnoMech.Core.Combat;

namespace AnoMech.Tests;

public sealed class PartyCureTests
{
    [TestCase(100, false, false)]
    [TestCase(96, false, false)]
    [TestCase(65, false, true)]
    [TestCase(65, true, false)]
    [TestCase(40, true, true)]
    [TestCase(0, false, false)]
    public void OnlyCommitUsefulBasicCures(int health, bool pending, bool expected)
    {
        Assert.That(NpcHealingPolicy.NeedsCure((uint)health, 100, pending), Is.EqualTo(expected));
        Assert.That(NpcHealingPolicy.BasicCure(135) && NpcHealingPolicy.BasicCure(190), Is.True);
        Assert.That(NpcHealingPolicy.BasicCure(185) || NpcHealingPolicy.BasicCure(137), Is.False);
    }
}
