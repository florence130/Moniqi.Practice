using AnoMech.Core.Combat;
using AnoMech.Core.Combat.Player;
using AnoMech.Scenarios;

namespace AnoMech.Tests.Core.Combat;

public sealed class CombatGear635Tests
{
    [TestCaseSource(typeof(CombatSyncedJobTests), nameof(CombatSyncedJobTests.Jobs))]
    public void BothNinetiesShareActionsAndKeepSeparateEquipment(uint job)
    {
        var solo = CombatGear635.For(job, [job]);
        var party = CombatGear635.For(job, [job, 21, 24, 22, 23, 25]);
        var a = solo.Attributes;
        var b = party.Attributes;
        Assert.That(a.Profile, Is.EqualTo(CombatAttributeProfile.Level90Item635));
        Assert.That(a.NativeValidated, Is.False);
        Assert.That(a.ItemLevel, Is.EqualTo(635));
        Assert.That(a.Numeric.WeaponDamage, Is.EqualTo(126));
        Assert.That(a.Numeric.Level, Is.EqualTo(90));
        Assert.That(a.PartyBonusPercent, Is.Zero);
        Assert.That(b.PartyBonusPercent, Is.EqualTo(5));
        Assert.That(b.Numeric.MainStat, Is.EqualTo(a.Numeric.MainStat * 105 / 100));
        Assert.That(b.HitAttributes, Is.EqualTo(a.HitAttributes));
        Assert.That(party.Practice.MaxHealth, Is.GreaterThan(solo.Practice.MaxHealth));
        Assert.That(party.NativeAttributes[3], Is.EqualTo(b.Attributes[3]));
        Assert.That(party.NativeAttributes[20], Is.EqualTo(party.AutoAttack.MainStat));
        Assert.That(party.AutoAttack.PhysicalDamage, Is.EqualTo(126));
        var range = job is 23 or 31 or 38 ? 25 : 3;
        Assert.That(party.AutoAttack.Range, Is.EqualTo(range));
        var weaponAction = new CombatJobActionMetadata(party.AutoAttack.ActionId, -1, 1);
        Assert.That(PlayerTargeting.WithWeaponRange(weaponAction, job, party.Sync).Range, Is.EqualTo(range));
        Assert.That(PlayerTargeting.WithWeaponRange(weaponAction with { Range = 20 }, job, party.Sync).Range, Is.EqualTo(20));
        Assert.That(PlayerTargeting.WithWeaponRange(weaponAction, job, CombatJobSync.Level90Item605V1).Range,
            Is.EqualTo(CombatAutoAttackProfiles.Find(job)!.Range));
        Assert.That(party.AutoAttack.DelayMilliseconds, Is.EqualTo(CombatGear100.Weapon(CombatGear100.For(job)).DelayMilliseconds));
        Assert.That(party.PhysicalDefense, Is.Positive);
        Assert.That(party.MagicalDefense, Is.Positive);
        Assert.That(NpcCombatPresets.TryGet(job, out var preset), Is.True);
        var original = CombatSyncedJob.Preset90(preset!, [job], true);
        var model = CombatSyncedJob.Equipped90(party, preset!.Action.Formula);
        Assert.That(original.Contract, Is.EqualTo(CombatJobSync.Level90Item605V1));
        Assert.That(original.Numeric.WeaponDamage, Is.EqualTo(120));
        Assert.That(model.Contract, Is.EqualTo(CombatJobSync.Level90Item635V1));
        Assert.That(model.Weapon, Is.EqualTo(party.AutoAttack));
        Assert.That(model.Job, Is.EqualTo(original.Job));
        Assert.That(model.Numeric.MainStat, Is.GreaterThan(original.Numeric.MainStat));
        var effects = model.Settlement(new Rng(1122).Fork, managed: true);
        Assert.That(effects.ProfileId, Is.EqualTo(CombatHitSettlement.Level90));
        Assert.That(effects.HealingProfileId, Is.EqualTo(CombatHealingSettlement.Level90));
        var npc = CombatSyncedJob.Equipped90(party, preset.Action.Formula, player: false)
            .Settlement(new Rng(1122).Fork, managed: true);
        Assert.That(npc.HealingProfileId, Is.EqualTo(effects.HealingProfileId));
        Assert.That(npc.HealingRoll!(), Is.EqualTo(effects.HealingRoll!()));
        Assert.That(npc.PeriodicHealingRoll!(), Is.EqualTo(effects.PeriodicHealingRoll!()));
        Assert.That(effects.PeriodicProfileId, Is.EqualTo(CombatPeriodicSettlement.Level90));
        Assert.That(effects.AutoProfileId, Is.EqualTo(CombatAutoSettlement.Level90));
        Assert.That(effects.PetProfileId != null, Is.EqualTo(job is 27 or 31 or 32));
        Assert.That(effects.BunshinProfileId != null, Is.EqualTo(job == 30));
        var frame = effects.Timeline!.At(0);
        Assert.That(frame.Attributes, Is.SameAs(b));
        Assert.That(frame.Medicine!.BoostedNumeric.MainStat, Is.GreaterThan(b.Numeric.MainStat));
        var swing = CombatAutoSettlement.Damage(effects.AutoProfileId!, model.Numeric, b,
            CombatAutoSettlementTests.Input(b), new(.999m, .999m, 1));
        Assert.That(swing.Steps["weaponDamage"], Is.EqualTo(126));
        Assert.That(swing.Steps["weaponDelayMilliseconds"], Is.EqualTo(party.AutoAttack.DelayMilliseconds));
        Assert.Throws<InvalidOperationException>(() => CombatActualDsrProfile.Create(b));
        Assert.Throws<InvalidOperationException>(() => CombatActualDsrProfile.CreateForParty(b, [job]));
    }

    [Test]
    public void StaleCapsAndWrongOwnersCannotCrossTheTwoEquipmentContracts()
    {
        var legacy = CombatAttributeProfileTests.Request(30);
        var over = legacy.Equipment.Select(i => i.Slot == "mainHand" ? i with
            { ItemLevel = 735, TargetCaps = i.BaseStats, TargetItemLevel = 605 } : i).ToArray();
        var invalid = legacy with { Profile = CombatAttributeProfile.Level90Item635, Equipment = over,
            Weapon = legacy.Weapon with { ItemLevel = 735 } };
        Assert.Throws<InvalidOperationException>(() => CombatAttributeProfile.Compose(invalid));
        Assert.Throws<InvalidOperationException>(() => CombatAttributeProfile.Compose(invalid with
            { Equipment = over.Select(i => i with { TargetItemLevel = null }).ToArray() }));
        Assert.Throws<InvalidOperationException>(() => CombatAttributeProfile.Compose(legacy with
            { Equipment = over.Select(i => i with { TargetItemLevel = 635 }).ToArray(), Weapon = invalid.Weapon }));
        Assert.Throws<InvalidDataException>(() => CombatGear635.For(30, [19, 20]));
        Assert.Throws<InvalidDataException>(() => CombatGear635.For(99, [99]));
        Assert.Throws<InvalidOperationException>(() => CombatJobContracts.ForEquipment90(
            CombatGear635.For(30, [30]).Attributes with { ItemLevel = 605 }));
        Assert.That(CombatJobContracts.ForLevel(90), Is.EqualTo(CombatJobSync.Level90Item605V1));
        Assert.That(CombatJobContracts.ForLevel(100), Is.EqualTo(CombatJobSync.Level100Item735V1));
        var rules = CombatJobNativeData.LoadEmbedded();
        Assert.That(CombatJobSync.Level90Item635V1.Rules(rules), Is.SameAs(rules));
        Assert.Throws<InvalidOperationException>(() => CombatJobSync.Level90Item635V1.Rules(rules.WithLevel100Rules()));
        Assert.That(CombatJobSync.Standalone.IsLevel90(), Is.False);
    }

    [Test]
    public void MantraUsesTheSameRoomAdmissionForBothLevelNineties()
    {
        var mantra = CombatMantraRules.Embedded.Rule;
        foreach (var sync in new[] { CombatJobSync.Level90Item605V1, CombatJobSync.Level90Item635V1 })
        {
            Assert.That(HealingStatusRules.AllowsRoomGrant(20, sync, mantra.StatusId, 1, 1, false), Is.True);
            Assert.That(HealingStatusRules.AllowsRoomGrant(30, sync, mantra.StatusId, 1, 1, false), Is.False);
        }
        Assert.That(HealingStatusRules.AllowsRoomGrant(20, CombatJobSync.Standalone, mantra.StatusId, 1, 1, false), Is.False);
    }
}
