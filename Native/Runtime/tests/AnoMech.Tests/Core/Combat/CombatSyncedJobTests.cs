using AnoMech.Core.Combat;
using AnoMech.Core.Native.Implementations;
using AnoMech.Scenarios;

namespace AnoMech.Tests.Core.Combat;

public sealed class CombatSyncedJobTests
{
    public static IEnumerable<uint> Jobs => CombatJobCatalog.Jobs.Select(job => job.JobId);

    private static NpcCombatPreset Preset(uint job) => NpcCombatPresets.TryGet(job, out var preset) && preset != null
        ? preset : throw new InvalidOperationException($"Missing preset for {job}");

    private static CombatHitSettlementContext CheckManual(CombatSyncedJob model, uint job, int level)
    {
        var hits = model.Settlement(new Rng(1079).Fork);
        var sync = level == 90;
        Assert.That(model.Job.JobId, Is.EqualTo(job));
        Assert.That(model.Numeric.Level, Is.EqualTo(level));
        Assert.That(hits.ProfileId, Is.EqualTo(sync ? CombatHitSettlement.Level90 : CombatHitSettlement.Level100));
        Assert.That(hits.HealingProfileId, Is.EqualTo(sync ? CombatHealingSettlement.Level90 : CombatHealingSettlement.Level100));
        Assert.That(hits.PeriodicProfileId, Is.EqualTo(sync ? CombatPeriodicSettlement.Level90 : CombatPeriodicSettlement.Level100));
        Assert.That(hits.AutoProfileId, Is.EqualTo(sync ? CombatAutoSettlement.Level90 : CombatAutoSettlement.Level100));
        Assert.That(hits.PetProfileId != null, Is.EqualTo(job is 27 or 31 or 32));
        Assert.That(hits.SmnAutoApplicationProfileId != null, Is.EqualTo(job == 27));
        Assert.That(hits.BarrageProfileId != null, Is.EqualTo(job == 23));
        Assert.That(hits.DreamProfileId != null, Is.EqualTo(job == 30));
        var medicine = hits.Medicine ?? hits.Timeline?.At(0).Medicine;
        Assert.That(medicine, Is.Not.Null);
        medicine!.Validate(model.Numeric, hits.Attributes);
        var selection = sync ? CombatMedicineProfile.DsrSelection(job)
            : new CombatConsumableSelection(CombatGear100.For(job).MedicineItem, true);
        Assert.That(CombatAttributeReader.DecodeConsumable(49, medicine.StatusParameter), Is.EqualTo(selection));
        Assert.That(medicine.BoostedNumeric.MainStat, Is.GreaterThan(model.Numeric.MainStat));
        return hits;
    }

    [TestCaseSource(nameof(Jobs))]
    public void Level90ManualCapabilitiesSurviveRosterAndGearChanges(uint job)
    {
        var preset = Preset(job);
        var solo = CombatSyncedJob.Preset90(preset, [job], true);
        var grouped = CombatSyncedJob.Preset90(CombatConfiguredPartyAttributes.ComposeNpc(preset, [job]), [job], true);
        uint[] roster = [job, 19, 32, 24, 28, 22, 38, 35];
        var full = CombatSyncedJob.Preset90(CombatConfiguredPartyAttributes.ComposeNpc(preset, roster), roster, true);
        var gear = CombatActualDsrProfile.Create(CombatAttributeProfile.Compose(CombatAttributeProfileTests.Request(job)));
        var equipped = CombatSyncedJob.Equipped90(gear, preset.Action.Formula);
        var a = CheckManual(solo, job, 90);
        var b = CheckManual(grouped, job, 90);
        CheckManual(full, job, 90);
        CheckManual(equipped, job, 90);
        var standalone = CombatSyncedJob.Equipped90(gear, preset.Action.Formula, enableMedicine: false).Settlement(new Rng(1079).Fork);
        Assert.That(standalone.Medicine, Is.Null);
        Assert.That(standalone.Timeline!.At(0).Medicine, Is.Null);
        Assert.That(grouped.Numeric with { Source = solo.Numeric.Source }, Is.EqualTo(solo.Numeric));
        Assert.That(full.Numeric.MainStat, Is.EqualTo(solo.Numeric.MainStat * 105 / 100));
        Assert.That(full.Attributes, Is.EqualTo(solo.Attributes));
        Assert.That(grouped.Weapon, Is.EqualTo(solo.Weapon));
        Assert.That(equipped.Weapon, Is.EqualTo(gear.AutoAttack));
        Assert.That(a.Roll(), Is.EqualTo(b.Roll()));
        Assert.That(a.AutoRoll!(), Is.EqualTo(b.AutoRoll!()));
        Assert.That(a.HealingRoll!(), Is.EqualTo(b.HealingRoll!()));
        Assert.That(a.PetRoll?.Invoke(), Is.EqualTo(b.PetRoll?.Invoke()));
    }

    [TestCaseSource(nameof(Jobs))]
    public void BothLevelsUseTheSameJobAndVersionWithDistinctEffectiveStats(uint job)
    {
        var stats = CombatGear100.Find(job, 100)!;
        Assert.That(stats, Is.Not.Null);
        Assert.That(stats.Job, Is.EqualTo(job));
        Assert.That(CombatGear100.Find(job, 90), Is.Null);
        Assert.That(stats, Is.SameAs(CombatGear100.For(job)));
        var max = CombatSyncedJob.Preset100(CombatJobCatalog.Find(stats.Job)!, player: true);
        var synced = CombatSyncedJob.Preset90(Preset(job), [job], player: true);
        var hits = CheckManual(max, job, 100);
        Assert.That(max.Job, Is.EqualTo(synced.Job));
        Assert.That(max.Numeric.GameVersion, Is.EqualTo(synced.Numeric.GameVersion));
        Assert.That(max.Numeric.WeaponDamage, Is.EqualTo(146));
        Assert.That(synced.Numeric.WeaponDamage, Is.EqualTo(120));
        Assert.That(hits.Weapon100, Is.EqualTo(CombatGear100.Weapon(stats)));
        Assert.That(hits.RecordedPetOwner?.Job, Is.EqualTo(job is 27 or 31 or 32 ? job : (uint?)null));
        var party = CombatSyncedJob.Preset100(CombatJobCatalog.Find(stats.Job)!, player: false).Settlement(new Rng(1079).Fork);
        Assert.That(hits.Attributes, Is.EqualTo(party.Attributes));
        Assert.That(hits.AutoRoll!(), Is.EqualTo(party.AutoRoll!()));
        Assert.That(hits.PetProfileId, Is.EqualTo(party.PetProfileId));
    }

    [Test]
    public void RejectsStaleEquipmentRosterOrPetBeforeStartingAnActor()
    {
        var preset = Preset(31);
        var grouped = CombatConfiguredPartyAttributes.ComposeNpc(preset, [31, 19]);
        Assert.Throws<InvalidOperationException>(() => CombatSyncedJob.Preset90(grouped, [31, 24], true));
        var stats = CombatGear100.For(31);
        var max = CombatSyncedJob.Preset100(CombatJobCatalog.Find(stats.Job)!, player: true);
        void Bind(CombatNumericProfile numeric, CombatAutoAttackProfile weapon, CombatPetOwnerStats? owner) =>
            CombatSyncedJob.Gear100(31, numeric, max.Attributes, weapon, stats.Piety, stats.MedicineItem, owner, true);
        Assert.Throws<InvalidOperationException>(() => Bind(preset.Profile, max.Weapon!, CombatGear100.MachinistQueenOwner));
        Assert.Throws<InvalidOperationException>(() => Bind(max.Numeric, CombatAutoAttackProfiles.Find(31)!, CombatGear100.MachinistQueenOwner));
        Assert.Throws<InvalidOperationException>(() => Bind(max.Numeric, max.Weapon!, CombatGear100.DarkKnightShadowOwner));
        Assert.Throws<InvalidOperationException>(() => Bind(max.Numeric, max.Weapon!, null));
    }
}
