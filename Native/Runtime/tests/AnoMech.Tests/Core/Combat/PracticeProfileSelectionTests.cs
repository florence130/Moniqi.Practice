using AnoMech.Core.Combat;
using AnoMech.Control;
namespace AnoMech.Tests;
public sealed class PracticeProfileSelectionTests
{
    [Test]public void ActiveUnconfirmedOrAlteredOverrideNeverFallsBackToAccountCapture()
    {
        PracticeJobProfile.TryGet(24,90,out var whm);PracticeJobProfile.TryGet(28,90,out var sch);
        var captured=sch!.Profile;
        Assert.That(ClientCombatRuntime.SelectNumericProfile(true,null,captured),Is.Null);
        Assert.That(ClientCombatRuntime.SelectNumericProfile(true,whm! with {MaxMana=1},captured),Is.Null);
        Assert.That(ClientCombatRuntime.SelectNumericProfile(true,whm,captured),Is.SameAs(whm!.Profile));
        Assert.That(ClientCombatRuntime.SelectNumericProfile(true,whm,null),Is.SameAs(whm.Profile));
    }
    [Test]
    public void SelectedDragoonWaitsForTheRosterAndUsesItsSinglePartyBonus()
    {
        PracticeJobProfile.TryGet(22, 90, out var dragoon);
        var solo = dragoon!.Profile;
        Assert.That(ClientCombatRuntime.SelectNumericProfile(true, dragoon, solo, _ => null), Is.Null);
        var roster = new uint[] { 21, 19, 24, 28, 34, 22, 23, 25 };
        var selected = ClientCombatRuntime.SelectNumericProfile(true, dragoon, null,
            preset => CombatConfiguredPartyAttributes.ComposeNpc(preset, roster));
        Assert.That(selected!.MainStat, Is.EqualTo(solo.MainStat * 105 / 100));
        Assert.That(selected.Determination, Is.EqualTo(solo.Determination));
        Assert.That(ClientCombatRuntime.SelectNumericProfile(false, dragoon, solo, _ => throw new System.Exception()), Is.SameAs(solo));
        Assert.That(ClientCombatRuntime.SelectNumericProfile(true, dragoon, null,
            preset => CombatConfiguredPartyAttributes.ComposeNpc(preset, [22]))!.MainStat, Is.EqualTo(solo.MainStat));
    }
    [Test]public void NormalModePreservesActualCaptureAndNeverSubstitutesBenchmarkForMissingCapture()
    {
        PracticeJobProfile.TryGet(24,90,out var whm);PracticeJobProfile.TryGet(28,90,out var sch);
        Assert.That(ClientCombatRuntime.SelectNumericProfile(false,whm,sch!.Profile),Is.SameAs(sch.Profile));
        Assert.That(ClientCombatRuntime.SelectNumericProfile(false,whm,null),Is.Null);
    }
}
