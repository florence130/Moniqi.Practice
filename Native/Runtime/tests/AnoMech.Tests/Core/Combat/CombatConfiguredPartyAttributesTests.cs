using AnoMech.Core.Combat;

namespace AnoMech.Tests.Core.Combat;

public sealed class CombatConfiguredPartyAttributesTests
{
    [TestCaseSource(typeof(CombatAttributeProfileTests),nameof(CombatAttributeProfileTests.Jobs))]
    public void NpcCompositionMatchesTheIndependentConfiguredEquipmentArithmetic(uint job)
    {
        Assert.That(NpcCombatPresets.TryGet(job, out var baseline), Is.True);
        var original = baseline!;
        foreach (var jobs in new uint[][] { [job], [job, 19], [job, 19, 24, 22, 23, 25] })
        {
            var expected = CombatActualDsrProfile.Create(CombatAttributeProfile.Compose(
                CombatAttributeProfileTests.Request(job) with { PartyBonusPercent = CombatConfiguredPartyAttributes.Bonus(jobs) }));
            var selected = CombatConfiguredPartyAttributes.ComposeNpc(original, jobs);
            Assert.Multiple(() =>
            {
                Assert.That(selected.Profile.MainStat, Is.EqualTo(expected.Attributes.Numeric.MainStat));
                Assert.That(selected.Vitality, Is.EqualTo(expected.Attributes.Attributes[3]));
                Assert.That(selected.MaxHealth, Is.EqualTo(expected.Practice.MaxHealth));
                Assert.That(selected.Profile with { MainStat = original.Profile.MainStat, Source = original.Profile.Source }, Is.EqualTo(original.Profile));
                Assert.That(selected.EquipmentSource, Does.Contain(CombatConfiguredPartyAttributes.NpcContract90));
            });
        }
        NpcCombatPresets.TryGet(job, out var retained);
        Assert.That(retained, Is.EqualTo(original));
    }

    [TestCase(70)] [TestCase(80)] [TestCase(100)]
    public void NpcCompositionCannotPromoteAnotherLevel(int level)
    {
        NpcCombatPresets.TryGet(22, out var preset);
        Assert.Throws<InvalidOperationException>(() => CombatConfiguredPartyAttributes.ComposeNpc(
            preset! with { Profile = preset.Profile with { Level = level } }, [22, 19, 24, 23, 25]));
    }

    [Test]
    public void NpcCompositionCannotCompoundOrApplyToAnUnseatedOrModifiedPreset()
    {
        NpcCombatPresets.TryGet(22, out var preset);
        var jobs = new uint[] { 22, 19, 24, 23, 25 };
        var selected = CombatConfiguredPartyAttributes.ComposeNpc(preset!, jobs);
        Assert.Throws<InvalidOperationException>(() => CombatConfiguredPartyAttributes.ComposeNpc(selected, jobs));
        Assert.Throws<InvalidOperationException>(() => CombatConfiguredPartyAttributes.ComposeNpc(preset!, [19, 24]));
        Assert.Throws<InvalidOperationException>(() => CombatConfiguredPartyAttributes.ComposeNpc(preset! with { Vitality = preset.Vitality + 1 }, jobs));
        Assert.Throws<InvalidOperationException>(() => CombatConfiguredPartyAttributes.ComposeNpc(preset!, [22, 36]));
    }

    [TestCaseSource(typeof(CombatAttributeProfileTests),nameof(CombatAttributeProfileTests.Jobs))]
    public void EveryJobReplacesOutsidePartyAndReconstructsExactConfiguredStats(uint job)
    {
        var request=CombatAttributeProfileTests.Request(job) with{PartyBonusPercent=5};
        var captured=CombatAttributeProfile.Compose(request);
        foreach(var jobs in new uint[][]{[job],[job,19],[job,19,24,22,23,25]})
        {
            var bonus=jobs.Length==1?0:CombatConfiguredPartyAttributes.Bonus(jobs);
            var expected=CombatActualDsrProfile.Create(CombatAttributeProfile.Compose(request with{PartyBonusPercent=bonus}));
            var selected=CombatActualDsrProfile.CreateForParty(captured,jobs);
            Assert.Multiple(()=>
            {
                Assert.That(selected.Attributes.Attributes,Is.EquivalentTo(expected.Attributes.Attributes));
                Assert.That(selected.Attributes.PartyBonuses,Is.EquivalentTo(expected.Attributes.PartyBonuses));
                Assert.That(selected.Attributes.PartyBonusPercent,Is.EqualTo(bonus));
                Assert.That(selected.Practice.MaxHealth,Is.EqualTo(expected.Practice.MaxHealth));
                Assert.That(selected.AutoAttack,Is.EqualTo(expected.AutoAttack));
                Assert.That(selected.NativeAttributes,Is.EquivalentTo(expected.NativeAttributes));
                Assert.That(selected.Attributes.HitAttributes,Is.EqualTo(captured.HitAttributes));
                Assert.That(selected.Attributes.Numeric with{Source=""},Is.EqualTo(expected.Attributes.Numeric with{Source=""}));
                Assert.That(selected.ConfiguredPartyJobs,Is.EqualTo(jobs));
                Assert.That(selected.Attributes.Source,Does.Contain(CombatConfiguredPartyAttributes.Contract));
                Assert.That(captured.PartyBonusPercent,Is.EqualTo(5));
            });
            new CombatAttributeTimeline(selected.Attributes).Validate(selected.Attributes.Numeric,selected.Attributes.HitAttributes);
        }
    }

    [TestCase(new uint[]{19},0)]
    [TestCase(new uint[]{19,19},1)]
    [TestCase(new uint[]{19,21,32,37,19,21,32,37},1)]
    [TestCase(new uint[]{19,24,22,23,25},5)]
    [TestCase(new uint[]{40,33,28,24},1)]
    [TestCase(new uint[]{41,42},2)]
    public void BonusCountsDistinctRolesAndSoloHasNone(uint[] jobs,int expected)
        =>Assert.That(CombatConfiguredPartyAttributes.Bonus(jobs),Is.EqualTo(expected));

    [Test]
    public void MissingUnknownOrOversizedPartiesCannotBecomeAReferenceProfile()
    {
        var captured=CombatAttributeProfile.Compose(CombatAttributeProfileTests.Request());
        foreach(var jobs in new uint[][]{[],[36],[0],[99],Enumerable.Repeat(22u,9).ToArray()})
            Assert.Throws<InvalidOperationException>(()=>CombatConfiguredPartyAttributes.Bonus(jobs));
        foreach(var jobs in new uint[][]{[],[36],[0],[99],Enumerable.Repeat(22u,9).ToArray(),[19,24]})
            Assert.Throws<InvalidOperationException>(()=>CombatActualDsrProfile.CreateForParty(captured,jobs));
    }

    [Test]
    public void NewSelectionFreezesItsRosterAndRetainsOriginalSelectionBehavior()
    {
        var captured=CombatAttributeProfile.Compose(CombatAttributeProfileTests.Request() with{PartyBonusPercent=3});
        var roster=new uint[]{22,19,24};var selected=CombatActualDsrProfile.CreateForParty(captured,roster);
        roster[0]=25;
        Assert.That(selected.ConfiguredPartyJobs,Is.EqualTo(new uint[]{22,19,24}));
        Assert.That(CombatActualDsrProfile.Create(captured).Attributes,Is.SameAs(captured));
        Assert.That(CombatActualDsrProfile.Create(captured).ConfiguredPartyJobs,Is.Null);
    }

    [Test]
    public void ConsumablesAndOtherLevelsRequireTheirOwnRuntimeContract()
    {
        var request=CombatAttributeProfileTests.Request();
        var food=CombatAttributeRules.Embedded.Consumables.First(c=>c.Kind=="food");
        foreach(var changed in new[]{request with{Food=new(food.ItemId,false)},request with{Medicine=new(39727,true)},
            request with{Profile=CombatAttributeProfile.Unsynced90},request with{Profile=CombatAttributeProfile.Unsynced100}})
            Assert.Throws<InvalidOperationException>(()=>CombatActualDsrProfile.CreateForParty(CombatAttributeProfile.Compose(changed),new uint[]{22}));
    }
}
