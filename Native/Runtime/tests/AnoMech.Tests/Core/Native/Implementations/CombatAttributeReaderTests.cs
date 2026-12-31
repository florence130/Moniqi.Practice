using AnoMech.Core.Native.Implementations;

namespace AnoMech.Tests.Core.Native.Implementations;

public class CombatAttributeReaderTests
{
    [TestCase(956)]
    [TestCase(849)]
    [TestCase(2283)]
    public void CollectiveUnconsciousOnlyExemptsKnownPanelContext(int status)
    {
        var id = (ushort)status;
        Assert.That(CombatAttributeReader.StatusContextRejection([(id, 0)], _ => throw new Exception()), Is.Null);
        Assert.That(CombatAttributeReader.NonCombatStatus(id, 0), Is.False);
        Assert.That(CombatNativeStatusPreservation.Retained(id, 0), Is.False);
        Assert.That(CombatAttributeReader.StatusContextRejection([(id, 1)], _ => "Collective"), Does.Contain("parameter=1"));
        Assert.That(CombatAttributeReader.StatusContextRejection([(id, 0), (id, 0)], _ => "Collective"), Does.Contain("duplicate"));
    }

    [Test] public void CollectiveDoesNotHideUnresolvedPanelModifiers()
    {
        Assert.That(CombatAttributeReader.StatusContextRejection([(849, 0), (956, 0), (2283, 0), (48, 11000)],
            _ => throw new Exception()), Is.Null);
        Assert.That(CombatAttributeReader.StatusContextRejection([(956, 0), (43, 0), (9999, 7)], id => id.ToString()),
            Does.Contain("43 (43").And.Contain("9999 (9999").And.Not.Contain("956"));
    }

    [Test] public void EmptyAndUniqueConsumableContextsRemainEligible()
    {
        Assert.That(CombatAttributeReader.StatusContextRejection([], _=>throw new Exception()),Is.Null);
        Assert.That(CombatAttributeReader.StatusContextRejection([(48,11000),(49,11001)], _=>throw new Exception()),Is.Null);
    }

    // The client's jog/walk movement-speed status (4209, parameter 20) changes no combat attribute; with another
    // parameter or another unknown status it is still refused.
    [Test] public void TheJogMovementStatusIsNonCombatOnlyWithItsOwnParameter()
    {
        Assert.That(CombatAttributeReader.StatusContextRejection([(4209,20)], _=>throw new Exception()),Is.Null);
        Assert.That(CombatAttributeReader.StatusContextRejection([(48,11000),(4209,20)], _=>throw new Exception()),Is.Null);
        Assert.That(CombatAttributeReader.StatusContextRejection([(4209,21)], _=>"Jog"),Does.Contain("4209 (Jog; parameter=21)"));
        Assert.That(CombatAttributeReader.StatusContextRejection([(4209,20),(9999,7)], id=>id==9999?"Unknown effect":"Jog"),
            Does.Contain("9999 (Unknown effect; parameter=7)").And.Not.Contain("4209"));
    }

    [Test] public void UnknownEffectIsIdentifiedWithoutLosingItsParameter()
    {
        var reason=CombatAttributeReader.StatusContextRejection([(48,11000),(9999,7)],id=>id==9999?"Unknown effect":"Food");
        Assert.That(reason,Does.Contain("9999 (Unknown effect; parameter=7)"));
        Assert.That(reason,Does.Not.Contain("11000"));
        Assert.That(reason,Does.Contain("No status was removed or altered"));
    }

    [Test] public void DuplicateConsumablesRemainRejectedWithBothParameters()
    {
        var reason=CombatAttributeReader.StatusContextRejection([(48,11000),(48,11001)],_=>"Food");
        Assert.That(reason,Does.Contain("48 (Food; parameter=11000; duplicate)"));
        Assert.That(reason,Does.Contain("48 (Food; parameter=11001; duplicate)"));
    }

    [Test] public void ConfirmedRecruitmentEffectDoesNotBlockPanelReconstruction()
    {
        Assert.That(CombatAttributeReader.StatusContextRejection([(1086,0),(48,11000)],_=>throw new Exception()),Is.Null);
        Assert.That(CombatAttributeReader.NonCombatStatus(1086,0),Is.True);
    }

    // Free Company Reduced Rates (teleport) and Helping Hand (crafting EXP) blocked a DSR start (2026-11-14).
    [Test] public void FreeCompanyTeleportAndCraftingEffectsDoNotBlockPanelReconstruction()
    {
        Assert.That(CombatAttributeReader.StatusContextRejection([(364,30),(368,10),(48,11000)],_=>throw new Exception()),Is.Null);
        Assert.That(CombatAttributeReader.NonCombatStatus(364,31),Is.False);
        Assert.That(CombatAttributeReader.NonCombatStatus(368,0),Is.False);
    }

    [Test]
    public void GearWearAndCompanyEffectsPreserveFoodAndRetainUnknownStatusGuards()
    {
        Assert.That(CombatAttributeReader.StatusContextRejection([(1085, 0), (353, 49), (48, 11000)],
            _ => throw new InvalidOperationException()), Is.Null);
        Assert.That(CombatAttributeReader.StatusContextRejection([(1085, 0), (1085, 30)], _ => "Gear wear"),
            Does.Contain("duplicate"));
        Assert.That(CombatAttributeReader.StatusContextRejection([(353, 49), (43, 0)], _ => "Weakness"),
            Does.Contain("43 (Weakness").And.Not.Contain("353 ("));
    }

    [TestCase(1086,1)]
    [TestCase(1085,1)]
    [TestCase(353,48)]
    [TestCase(353,50)]
    [TestCase(48,0)]
    [TestCase(49,0)]
    [TestCase(43,0)]
    [TestCase(1878,0)]
    [TestCase(365,0)]
    [TestCase(365,1)]
    [TestCase(365,65535)]
    [TestCase(366,0)]
    [TestCase(367,0)]
    public void ActivationExceptionDoesNotAdmitUnknownFoodMedicineWeaknessOrCombatBuff(int id,int parameter)
    {
        Assert.That(CombatAttributeReader.NonCombatStatus((ushort)id,(ushort)parameter),Is.False);
    }

    [Test] public void AllFreeCompanyAndSquadronNonCombatBuffTiersDoNotBlockPanelReconstruction()
    {
        (ushort Id, ushort Param)[] buffs =
        [
            (360, 10), (361, 2), (362, 20), (364, 30), (365, 5),
            (366, 10), (367, 10), (368, 15), (413, 10), (414, 15),
            (902, 10), (1080, 15), (1081, 20), (1082, 20), (1084, 15), (1085, 30), (1411, 0),
            (48, 11000)
        ];
        Assert.That(CombatAttributeReader.StatusContextRejection(buffs, _ => throw new Exception()), Is.Null);
    }

    [Test] public void RecruitmentDoesNotHideUnknownOrDuplicateStatuses()
    {
        Assert.That(CombatAttributeReader.StatusContextRejection([(1086,0),(1086,0)],_=>"Recruitment"),Does.Contain("duplicate"));
        Assert.That(CombatAttributeReader.StatusContextRejection([(1086,0),(1086,1)],_=>"Recruitment"),Does.Contain("parameter=1"));
        Assert.That(CombatAttributeReader.StatusContextRejection([(1086,0),(43,0)],_=>"Weakness"),Does.Contain("43 (Weakness"));
    }

    [Test] public void ObservedBattleExperienceCompanyActionPreservesFoodAndPanelReconstruction()
    {
        Assert.That(CombatAttributeReader.StatusContextRejection([(365,10),(1086,0),(48,11000)],_=>throw new Exception()),Is.Null);
        Assert.That(CombatAttributeReader.NonCombatStatus(365,10),Is.True);
        Assert.That(CombatAttributeReader.StatusContextRejection([(365,10),(365,10)],_=>"Battle EXP"),Does.Contain("duplicate"));
        Assert.That(CombatAttributeReader.StatusContextRejection([(365,10),(43,0)],_=>"Weakness"),Does.Contain("43 (Weakness"));
    }
}
