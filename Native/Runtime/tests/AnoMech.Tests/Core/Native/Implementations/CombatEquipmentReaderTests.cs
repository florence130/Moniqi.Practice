using AnoMech.Core.Native.Implementations;

namespace AnoMech.Tests.Core.Native.Implementations;

public class CombatEquipmentReaderTests
{
    [Test] public void EmptySlotResidualBytesDoNotLookLikeEquipmentChanges() =>
        Assert.That(CombatEquipmentReader.SameItem(0,0,0,30000,false,true),Is.True);
    [Test] public void EmptySpecialBonusRowOneIsOrdinaryGear() =>
        Assert.That(CombatEquipmentReader.BasicItemResolved(false,1,0,24171,90),Is.True);
    [Test] public void ActualCustomRelicRemainsUnsupported() =>
        Assert.That(CombatEquipmentReader.BasicItemResolved(true,0,0,30000,90),Is.False);
    [TestCase(36,275,193,0,36)]
    [TestCase(36,275,193,36,36)]
    [TestCase(36,275,193,72,10)]
    [TestCase(36,275,275,0,0)]
    [TestCase(36,275,280,0,0)]
    public void MateriaUsesRemainingNativeCapAcrossSockets(int nominal,int cap,int basis,int prior,int expected)
    {
        Assert.That(CombatEquipmentReader.MateriaContribution(nominal,cap,basis,prior),Is.EqualTo(expected));
    }
}
