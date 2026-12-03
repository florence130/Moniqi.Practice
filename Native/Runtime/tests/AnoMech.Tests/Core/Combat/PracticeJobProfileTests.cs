using AnoMech.Core.Combat;
namespace AnoMech.Tests;
public sealed class PracticeJobProfileTests
{
    [TestCase(24u)] [TestCase(28u)]
    public void PracticeBenchmarkReusesReviewedEquipmentAndExplicitJobGlobals(uint job)
    {
        Assert.That(PracticeJobProfile.TryGet(job,90,out var profile),Is.True);Assert.That(NpcCombatPresets.TryGet(job,out var npc),Is.True);
        Assert.That(profile!.Profile,Is.EqualTo(npc!.Profile));Assert.That(profile.MaxHealth,Is.EqualTo(npc.MaxHealth));Assert.That(profile.MaxMana,Is.EqualTo(10000));
        Assert.That(profile.Globals[68],Is.EqualTo(job));Assert.That(profile.Globals[72],Is.EqualTo(90));Assert.That(PracticeJobProfile.IsReviewed(profile),Is.True);
        Assert.That(profile.NativeValidated,Is.False);Assert.That(profile.FullJobImplemented,Is.False);
        Assert.That(profile.ActivationRejection(true,true,true,true,job,90,true),Is.Null);
        Assert.That(PracticeJobProfile.IsReviewed(profile with{MaxMana=9999}),Is.False);
    }
    [Test]public void UnsupportedJobsAndUncontainedOrUnrestorableOverrideAreRejected()
    {
        Assert.That(PracticeJobProfile.TryGet(36,90,out _),Is.False);Assert.That(PracticeJobProfile.TryGet(24,100,out _),Is.False);
        PracticeJobProfile.TryGet(24,90,out var profile);
        Assert.That(profile!.ActivationRejection(true,false,true,true,24,90,true),Is.Not.Null);
        Assert.That(profile.ActivationRejection(true,true,false,true,24,90,true),Is.Not.Null);
        Assert.That(profile.ActivationRejection(true,true,true,false,24,90,true),Is.Not.Null);
        Assert.That(profile.ActivationRejection(false,true,true,true,24,90,true),Is.Not.Null);
        Assert.That(profile.ActivationRejection(true,true,true,true,28,90,true),Is.Not.Null);
        Assert.That(profile.ActivationRejection(true,true,true,true,24,80,true),Is.Not.Null);
        Assert.That(profile.ActivationRejection(true,true,true,true,24,90,false),Is.Not.Null);
    }
}
