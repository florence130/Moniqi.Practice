using AnoMech.Core.Native.Implementations;

namespace AnoMech.Tests;

public sealed class DamageFlyTextTests
{
    [TestCase(0, 510)]
    [TestCase(0x20, 511)]
    [TestCase(0x40, 448)]
    [TestCase(0x60, 451)]
    public void DirectHitUsesNamedSkillLogMessage(int flags, int expected)
        => Assert.That(BattleCharaProxy.DamageLogMessage((byte)flags), Is.EqualTo(expected));
}
