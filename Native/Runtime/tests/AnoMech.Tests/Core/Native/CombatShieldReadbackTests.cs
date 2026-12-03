using AnoMech.Core.Native.Interfaces;
using NUnit.Framework;

namespace AnoMech.Tests;

[TestFixture]
public sealed class CombatShieldReadbackTests
{
    [TestCase((byte)0)]
    [TestCase((byte)15)]
    [TestCase((byte)100)]
    [TestCase(byte.MaxValue)]
    public void StatusListPersistsRawHudByteWithoutInferringAbsoluteHp(byte percent)
    {
        var native = new FakeBattleCharas();
        var proxy = native.LocalPlayer;
        proxy.ReceiveStatusList([], 70000, 9000, percent);
        Assert.That(((ICombatShieldReadback)proxy).ReadCombatShieldPercent(), Is.EqualTo(percent));
        proxy.ReceiveEffectResult(1, 0, 50000);
        Assert.That(((ICombatShieldReadback)proxy).ReadCombatShieldPercent(), Is.EqualTo(percent));
        proxy.ReceiveStatusList([], 50000, 9000, 0);
        Assert.That(((ICombatShieldReadback)proxy).ReadCombatShieldPercent(), Is.Zero);
    }

    [Test]
    public void MissingSlotIsUnknownRatherThanZeroShield()
    {
        var proxy = new FakeBattleChara(new FakeBattleCharas(), 0);
        Assert.That(proxy.ReadCombatShieldPercent(), Is.Null);
        proxy.ReceiveStatusList([], 1, 1, 15);
        Assert.That(proxy.ReadCombatShieldPercent(), Is.Null);
    }
}
