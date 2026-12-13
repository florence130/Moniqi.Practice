using AnoMech.Core.Combat;

namespace AnoMech.Tests.Core.Combat;

public class CombatActualDsrProfileTests
{
    [TestCaseSource(typeof(CombatAttributeProfileTests),nameof(CombatAttributeProfileTests.Jobs))]
    public void AllJobsBindActualPrimaryAlternatePrimaryAndSpeed(uint job)
    {
        var request=CombatAttributeProfileTests.Request(job);
        var profile=CombatActualDsrProfile.Create(CombatAttributeProfile.Compose(request));
        Assert.That(NpcCombatPresets.TryGet(job,out var expected),Is.True);
        Assert.Multiple(()=>
        {
            Assert.That(profile.Practice.Profile.MainStat,Is.EqualTo(expected!.Profile.MainStat));
            Assert.That(profile.Practice.MaxHealth,Is.EqualTo(expected.MaxHealth));
            Assert.That(profile.Practice.SkillSpeed,Is.EqualTo(expected.SkillSpeed));
            Assert.That(profile.Practice.SpellSpeed,Is.EqualTo(expected.SpellSpeed));
            Assert.That(profile.AutoAttack,Is.EqualTo(CombatAutoAttackProfiles.Find(job)));
            Assert.That(profile.NativeAttributes[27],Is.EqualTo(profile.Attributes.HitAttributes.CriticalHit));
            Assert.That(profile.NativeAttributes[22],Is.EqualTo(profile.Attributes.HitAttributes.DirectHit));
            Assert.That(expected.CriticalHit,Is.GreaterThanOrEqualTo(profile.NativeAttributes[27]));
            Assert.That(expected.DirectHit,Is.GreaterThanOrEqualTo(profile.NativeAttributes[22]));
            Assert.That(profile.NativeAttributes[20],Is.EqualTo(profile.AutoAttack.MainStat));
            Assert.That(profile.NativeAttributes[34],Is.EqualTo(profile.Attributes.Attributes[5]));
            Assert.That(profile.Practice.Globals[72],Is.EqualTo(90));
            Assert.That(PracticeJobProfile.IsReviewed(profile.Practice),Is.False,"Actual equipment must not impersonate a benchmark selection.");
        });
        new CombatAttributeTimeline(profile.Attributes).Validate(profile.Attributes.Numeric,profile.Attributes.HitAttributes);
    }

    [Test]
    public void RuntimeSelectionRequiresDsrSyncAndCannotFreezeConsumables()
    {
        var request=CombatAttributeProfileTests.Request();
        Assert.Throws<InvalidOperationException>(()=>CombatActualDsrProfile.Create(CombatAttributeProfile.Compose(request with{Profile=CombatAttributeProfile.Unsynced100})));
        Assert.Throws<InvalidOperationException>(()=>CombatActualDsrProfile.Create(CombatAttributeProfile.Compose(request with{Profile=CombatAttributeProfile.Unsynced90})));
        var medicated=CombatAttributeProfile.Compose(request with{Medicine=new(39727,true)});
        Assert.Throws<InvalidOperationException>(()=>CombatActualDsrProfile.Create(medicated));
        Assert.Throws<InvalidOperationException>(()=>new CombatAttributeTimeline(medicated));
        var food=CombatAttributeRules.Embedded.Consumables.First(c=>c.Kind=="food");
        var fed=CombatAttributeProfile.Compose(request with{Food=new(food.ItemId,false)});
        Assert.Throws<InvalidOperationException>(()=>CombatActualDsrProfile.Create(fed));
        Assert.Throws<InvalidOperationException>(()=>new CombatAttributeTimeline(fed));
    }
}
