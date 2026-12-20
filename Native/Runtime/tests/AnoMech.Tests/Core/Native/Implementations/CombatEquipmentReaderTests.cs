using AnoMech.Core.Native.Implementations;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace AnoMech.Tests.Core.Native.Implementations;

public class CombatEquipmentReaderTests
{
    [Test] public void EmptySlotResidualBytesDoNotLookLikeEquipmentChanges() =>
        Assert.That(CombatEquipmentReader.SameItem(0,0,0,30000,false,true),Is.True);
    [Test] public void EmptySpecialBonusRowOneIsOrdinaryGear() =>
        Assert.That(CombatEquipmentReader.BasicItemResolved(false,1,0,24171,90),Is.True);
    [Test] public void LegacyDeltaReaderStillRequiresOrdinaryGear() =>
        Assert.That(CombatEquipmentReader.BasicItemResolved(true,0,0,30000,90),Is.False);

    [Test]
    public void RecheckIncludesAWeaponAttributeAfterAGapAndIgnoresUnusedGradeBytes()
    {
        var item = new InventoryItem { ItemId = 40950 };
        item.Materia[0] = 1403;
        item.MateriaGrades[0] = 8;
        item.MateriaGrades[1] = 7;
        item.Materia[2] = 1404;
        item.MateriaGrades[2] = 8;
        item.Materia[4] = 1405;
        item.MateriaGrades[4] = 2;
        EquipmentMateriaObservation[] entries =
            [new(0, 1403, 8, 27, 306, 306, true), new(2, 1404, 8, 22, 306, 306, true), new(4, 1405, 2, 44, 72, 72, true)];
        Assert.That(CombatEquipmentReader.SameSockets(entries, item), Is.True);
        item.MateriaGrades[4] = 8;
        Assert.That(CombatEquipmentReader.SameSockets(entries, item), Is.False);
        item.MateriaGrades[4] = 2;
        item.Materia[1] = 1406;
        Assert.That(CombatEquipmentReader.SameSockets(entries, item), Is.False);
        item.Materia[1] = 0;
        item.Materia[4] = 0;
        Assert.That(CombatEquipmentReader.SameSockets(entries, item), Is.False);
    }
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
