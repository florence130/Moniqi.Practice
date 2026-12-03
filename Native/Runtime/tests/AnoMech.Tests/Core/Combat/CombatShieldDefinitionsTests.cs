using AnoMech.Core.Combat;
namespace AnoMech.Tests;
public sealed class CombatShieldDefinitionsTests
{
    [Test]
    public void BaselineUsesRecipientMaximumAndExactIntegerArithmetic()
    {
        Assert.That(CombatShieldDefinitions.TryGet(7388,21,90,out var d),Is.True);
        Assert.That(d!.StatusId,Is.EqualTo(1457));Assert.That(d.Radius,Is.EqualTo(30));
        Assert.That(CombatShieldDefinitions.TryComputeBaseline(d,84760,Array.Empty<ushort>(),true,0,out var amount,out _),Is.True);
        Assert.That(amount,Is.EqualTo(12714));
        Assert.That(CombatShieldDefinitions.TryComputeBaseline(d,uint.MaxValue,Array.Empty<ushort>(),true,0,out amount,out _),Is.True);
        Assert.That(amount,Is.EqualTo(644245094));
    }
    [TestCase(87,0,true)] [TestCase(9999,0,true)] [TestCase(0,1,true)] [TestCase(0,0,false)]
    public void UnknownOrConsumedBuffsCannotSilentlyUseBaseline(int status,int consumed,bool complete)
    {
        CombatShieldDefinitions.TryGet(7388,21,90,out var d);
        ushort[] statuses=status==0?[]:[(ushort)status];
        Assert.That(CombatShieldDefinitions.TryComputeBaseline(d!,84760,statuses,complete,consumed,out var hp,out _),Is.False);
        Assert.That(hp,Is.Zero);
    }
    [TestCase(19u,90)] [TestCase(21u,92)]
    public void RoleOrHigherTraitMismatchUnsupported(uint job,int level)
    {Assert.That(CombatShieldDefinitions.TryGet(7388,job,level,out _),Is.False);}
}
