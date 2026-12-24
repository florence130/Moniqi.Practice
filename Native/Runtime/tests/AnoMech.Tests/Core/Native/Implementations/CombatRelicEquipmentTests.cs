using AnoMech.Core.Combat;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Tests.Core.Combat;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina;
using Lumina.Data;
using Lumina.Excel.Sheets;

namespace AnoMech.Tests.Core.Native.Implementations;

// Synthetic equipped slots, real CN sheet rows and the same translation as a framework capture.
[Category("InstalledClientIntegration")]
public sealed class CombatRelicEquipmentTests
{
    private Lumina.GameData data = null!;
    private CombatEquipmentSlotReader reader = null!;

    [OneTimeSetUp]
    public void OpenSheets()
    {
        var path = Environment.GetEnvironmentVariable("MONIQI_INSTALLED_CN_SQPACK");
        if (!Directory.Exists(path)) Assert.Ignore("Set MONIQI_INSTALLED_CN_SQPACK for CN equipment validation.");
        data = new(path!, new LuminaOptions { DefaultExcelLanguage = Language.ChineseSimplified });
        reader = new(data.GetExcelSheet<Item>()!, data.GetExcelSheet<ItemLevel>()!, data.GetExcelSheet<BaseParam>()!,
            data.GetExcelSheet<Materia>()!, data.GetExcelSheet<MandervilleWeaponEnhance>()!, data.GetExcelSheet<ResistanceWeaponAdjust>()!);
    }

    [OneTimeTearDown]
    public void CloseSheets() => data?.Dispose();

    private static InventoryItem Weapon(uint id, params (ushort Id, byte Grade)[] entries)
    {
        var raw = new InventoryItem { Container = InventoryType.EquippedItems, ItemId = id, Condition = 30000 };
        for (var i = 0; i < entries.Length; i++)
        {
            raw.Materia[i] = entries[i].Id;
            raw.MateriaGrades[i] = entries[i].Grade;
        }
        return raw;
    }

    [Test]
    public void EveryMandervilleStageUsesTheSameSlotAndSpeedRulesAtEntry()
    {
        var items = data.GetExcelSheet<Item>()!;
        var all = items.Where(i => i.LevelEquip == 90 && i.LevelItem.RowId > 1 &&
            i.EquipSlotCategory.RowId != 0 && i.Name.ExtractText().Contains("曼德维尔")).ToArray();
        Assert.That(all, Has.Length.EqualTo(80));
        foreach (var item in all)
        {
            Assert.That(PracticeEquipmentAlternative.Manderville(item.RowId), Is.True);
            var job = CombatJobCatalog.Jobs.Single(j => typeof(ClassJobCategory).GetProperty(j.Key)!
                .GetValue(item.ClassJobCategory.Value) is true).JobId;
            var raw = Weapon(item.RowId);
            raw.Slot = (short)(item.EquipSlotCategory.Value.OffHand > 0 ? 1 : 0);
            if (data.GetExcelSheet<MandervilleWeaponEnhance>()!.TryGetRow(item.RowId, out var weapon))
            {
                var choices = weapon.Materias.OrderByDescending(m => m.Materia.Value.BaseParam.RowId is 45 or 46).Take(3).ToArray();
                for (var i = 0; i < 3; i++)
                {
                    raw.Materia[i] = (ushort)choices[i].Materia.RowId;
                    raw.MateriaGrades[i] = (byte)(i == 2 ? choices[i].MateriaSmallValueIndex : choices[i].MateriaBigValueIndex);
                }
            }
            foreach (var cap in new[] { 605, 635, 735 })
            {
                var observed = Capture(raw, job, (uint)cap);
                var stats = new Dictionary<int, int> { [1] = 400, [2] = 400, [3] = 400, [4] = 400, [5] = 400, [45] = 400, [46] = 400 };
                LevelSync.ApplyWeaponStats(stats, observed, cap);
                foreach (var stat in new uint[] { 45, 46 })
                {
                    var expected = observed.Item.BaseStats.GetValueOrDefault(stat);
                    if (item.LevelItem.RowId > cap && expected > 0) expected = Math.Min(expected, observed.Item.TargetCaps[stat]);
                    Assert.That(stats[(int)stat], Is.EqualTo(400 + expected), $"weapon {item.RowId}, cap {cap}, stat {stat}");
                }
                Assert.That(observed.Item.BaseStats.Keys.Where(stat => stat is 1 or 2 or 4 or 5)
                    .Any(stat => stats.TryGetValue((int)stat, out var value) && value > 400),
                    Is.True, $"weapon {item.RowId}, cap {cap}, primary stat");
                if (observed.Item.BaseStats.ContainsKey(3))
                    Assert.That(stats[3], Is.GreaterThan(400), $"weapon {item.RowId}, cap {cap}, vitality");
            }
        }
        Assert.That(PracticeEquipmentAlternative.Manderville(39329), Is.False);
    }

    [Test]
    public void InstalledCompanyActionsAreCoveredAtCombatLevels()
    {
        var ids = data.GetExcelSheet<Lumina.Excel.Sheets.Status>()!
            .Where(s => s.Name.ExtractText().StartsWith("部队特效：")).Select(s => s.RowId).ToArray();
        Assert.That(ids, Has.Length.EqualTo(17));
        foreach (var id in ids)
        {
            ushort[] parameters = id switch
            {
                353 => [5, 10], 361 => [1, 2, 3], 362 or 364 => [20, 30],
                366 => [10, 15, 20], 2932 => [25, 50], _ => [5, 10, 15]
            };
            foreach (var param in parameters)
                Assert.That(CombatAttributeReader.NonCombatStatus((ushort)id, param), Is.True, $"{id}/{param}");
        }
    }

    [Test]
    public void FullReaperLoadoutMatchesThePanelAndCarriesTheThirdStatIntoPractice()
    {
        // The ten NQ non-weapon pieces for job 39 in equipment-90-i635-v1.json, with the reported i665 weapon.
        uint[] ids = [40950, 0, 43128, 43129, 43130, 43131, 43132, 43159, 43164, 43169, 43174, 43097];
        var equipment = new List<EquipmentSyncItem>();
        for (var i = 0; i < ids.Length; i++)
        {
            var slot = CombatEquipmentSheet.Slots[i];
            var raw = i == 0 ? Weapon(ids[i], (1403, 8), (1404, 8), (1405, 2))
                : new InventoryItem { ItemId = ids[i], Container = InventoryType.EquippedItems, Condition = 30000 };
            raw.Slot = (short)slot.Index;
            var errors = new List<string>();
            var observed = reader.Read(slot, raw, 39, data.GetExcelSheet<ItemLevel>()!.GetRow(605), true, errors);
            Assert.That(errors, Is.Empty, slot.Name);
            equipment.Add(observed!.Item);
        }
        const string source = "CN Reaper fixture, no melds, tribe 1, solo";
        var request = new CombatAttributeRequest(CombatAttributeProfile.Unsynced100, CombatAttributeRules.Embedded.GameVersion,
            39, 1, 0, equipment, new(40950, 665, 132, 66, 3200, source), null, null, source);
        var current = CombatAttributeProfile.Compose(request);
        // Independent totals from the retained gear rows and level-100 job/tribe modifiers.
        var panel = new CombatStatsSnapshot(1, 1, 39, 100, 0, false, 100, 4673, 439, 4875, 355, 175, 440,
            1998, 1817, 1968, 420, 656, 420, 4673, 355, 175, 1, 4673, 132, 66, 3200, null, default, []);
        Assert.That(CombatAttributeReader.MatchesCurrent(panel, current), Is.True);
        var fed = request with { Food = CombatAttributeReader.DecodeConsumable(48, 10702),
            Medicine = CombatAttributeReader.DecodeConsumable(49, 10603) };
        var buffed = CombatAttributeProfile.Compose(fed);
        Assert.That(buffed.Attributes[1], Is.GreaterThan(current.Attributes[1]));
        Assert.That(buffed.Attributes[3], Is.GreaterThan(current.Attributes[3]));
        var projected = CombatAttributeReader.PracticeProjection(fed);
        var profile = CombatActualDsrProfile.CreateForParty(projected, [19, 21, 24, 28, 39, 22, 23, 25]);
        Assert.That(profile.Attributes.FoodBonuses, Is.Empty);
        Assert.That(profile.Attributes.MedicineBonuses, Is.Empty);
        Assert.That(profile.Attributes.Attributes[27], Is.EqualTo(
            CombatAttributeProfile.Compose(request with { Profile = CombatAttributeProfile.Dsr90 }).Attributes[27]));
        Assert.That(CombatMedicineProfile.FromSnapshot(profile.Attributes).BoostedNumeric.MainStat,
            Is.GreaterThan(profile.Attributes.Numeric.MainStat));
        Assert.That(CombatAttributeReader.MatchesCurrent(panel with { Determination = 1926 }, current), Is.False);
        Assert.That(CombatAttributeReader.MatchesCurrent(panel with { CriticalHit = 1816 }, current), Is.False);
        var dsr = CombatAttributeProfile.Compose(request with { Profile = CombatAttributeProfile.Dsr90 });
        var job = CombatSyncedJob.Equipped90(CombatActualDsrProfile.Create(dsr), DirectFormula.PhysicalDamage);
        Assert.That(job.Numeric.WeaponDamage, Is.EqualTo(120));
        Assert.That(job.Weapon!.DelayMilliseconds, Is.EqualTo(3200));
        Assert.That(job.Attributes, Is.EqualTo(dsr.HitAttributes));
        var alternate = Capture(Weapon(40950, (1406, 2), (1404, 8), (1403, 8)), 39);
        equipment[0] = alternate.Item;
        Assert.That(CombatAttributeReader.MatchesCurrent(panel, CombatAttributeProfile.Compose(request)), Is.False);
        var changed = CombatAttributeProfile.Compose(request with { Profile = CombatAttributeProfile.Dsr90 });
        Assert.That(dsr.Numeric.Determination - changed.Numeric.Determination, Is.EqualTo(72));
        Assert.That(changed.HitAttributes.SkillSpeed - job.Attributes.SkillSpeed, Is.EqualTo(72));
    }

    private EquipmentSlotObservation Capture(InventoryItem raw, uint job, uint cap = 605)
    {
        var errors = new List<string>();
        var observed = reader.Read(CombatEquipmentSheet.Slots[raw.Slot], raw, job,
            data.GetExcelSheet<ItemLevel>()!.GetRow(cap), true, errors);
        Assert.That(errors, Is.Empty, $"item {raw.ItemId}");
        Assert.That(observed!.Item.ResolvedQualityAndRelicStats, Is.True);
        Assert.That(CombatEquipmentReader.SameSockets(observed.Materia, raw), Is.True);
        return observed;
    }

    private void Reject(InventoryItem raw, uint job, string reason, bool actual = true)
    {
        var errors = new List<string>();
        var observed = reader.Read(CombatEquipmentSheet.Slots[raw.Slot], raw, job,
            data.GetExcelSheet<ItemLevel>()!.GetRow(605), actual, errors)!;
        Assert.That(string.Join(" ", errors), Does.Contain($"{observed.Slot} ({raw.ItemId})").And.Contain(reason));
        Assert.That(CombatEquipmentReader.SameSockets(observed.Materia, raw), Is.True);
        var sync = EquipmentSyncCalculator.Calculate(605, [observed.Item], [observed.Slot]);
        Assert.That(sync.Supported, Is.False);
        Assert.That(sync.StatDelta, Is.Empty);
        Assert.That(sync.Defense!.Supported, Is.False);
    }

    [TestCase(605, 269, 120)]
    [TestCase(635, 287, 126)]
    public void Reaper40950KeepsChosenAttributesAcrossLevelSync(int cap, int major, int damage)
    {
        var raw = Weapon(40950, (1403, 8), (1404, 8), (1405, 2));
        var slot = Capture(raw, 39, (uint)cap);
        Assert.That(slot.Item.BaseStats, Is.EqualTo(new Dictionary<uint, int>
            { [1] = 416, [3] = 458, [27] = 306, [22] = 306, [44] = 72 }));
        Assert.That(slot.AllBaseStats, Is.EqualTo(slot.Item.BaseStats));
        Assert.That(slot.Item.EffectiveMateria, Is.Empty);
        Assert.That(slot.Materia.All(s => s.IsRelicStat), Is.True);
        Assert.That(slot.Item.Source, Does.Contain("MandervilleWeaponEnhance"));
        var baseline = CombatAttributeProfileTests.Request(39);
        var row = data.GetExcelSheet<Item>()!.GetRow(raw.ItemId);
        var request = baseline with
        {
            Profile = cap == 605 ? CombatAttributeProfile.Dsr90 : CombatAttributeProfile.Level90Item635,
            Equipment = baseline.Equipment.Select(i => i.Slot == "mainHand" ? slot.Item : i).ToArray(),
            Weapon = new(raw.ItemId, (int)slot.ItemLevel, slot.PhysicalDamage, slot.MagicDamage, row.Delayms, slot.Item.Source)
        };
        var projected = CombatAttributeProfile.Compose(request);
        Assert.That(projected.Numeric.WeaponDamage, Is.EqualTo(damage));
        Assert.That(projected.Weapon.DelayMilliseconds, Is.EqualTo(3200));
        var sync = EquipmentSyncCalculator.Calculate(cap, request.Equipment, CombatAttributeProfile.Slots);
        Assert.That(sync.SyncedItems["mainHand"][27], Is.EqualTo(major));
        Assert.That(sync.SyncedItems["mainHand"][22], Is.EqualTo(major));
        Assert.That(sync.SyncedItems["mainHand"][44], Is.EqualTo(72));
        foreach (var profile in new[] { CombatAttributeProfile.Unsynced90, CombatAttributeProfile.Unsynced100 })
        {
            var current = CombatAttributeProfile.Compose(request with { Profile = profile });
            var baseDelta = profile == CombatAttributeProfile.Unsynced100 ? 20 : 0;
            Assert.That(current.Numeric.WeaponDamage, Is.EqualTo(132));
            Assert.That(current.Attributes[27] - projected.Attributes[27], Is.EqualTo(306 - major + baseDelta));
            Assert.That(current.Attributes[22] - projected.Attributes[22], Is.EqualTo(306 - major + baseDelta));
            Assert.That(current.Attributes[44] - projected.Attributes[44], Is.EqualTo(baseDelta == 0 ? 0 : 50));
        }
        if (cap != 605) return;
        var solo = CombatActualDsrProfile.CreateForParty(projected, [39]);
        var party = CombatActualDsrProfile.CreateForParty(projected, [19, 21, 24, 28, 39, 22, 23, 25]);
        Assert.That(solo.Attributes.HitAttributes, Is.EqualTo(party.Attributes.HitAttributes));
        Assert.That(party.NativeAttributes[27], Is.EqualTo(projected.Attributes[27]));
        Assert.That(party.NativeAttributes[44], Is.EqualTo(projected.Attributes[44]));
        Assert.That(party.Practice.Profile.MainStat, Is.GreaterThan(solo.Practice.Profile.MainStat));
    }

    [Test]
    public void ReassigningTheSameReaperWeaponChangesTheSelectedSpeedAndInvalidatesTheOldReadback()
    {
        var raw = Weapon(40950, (1403, 8), (1404, 8), (1405, 2));
        var original = Capture(raw, 39);
        raw.Materia[1] = 1406;
        Assert.That(CombatEquipmentReader.SameSockets(original.Materia, raw), Is.False);
        var changed = Capture(raw, 39);
        Assert.That(changed.Item.BaseStats.ContainsKey(22), Is.False);
        Assert.That(changed.Item.BaseStats[45], Is.EqualTo(306));
        raw.MateriaGrades[1] = 2;
        raw.MateriaGrades[2] = 8;
        Assert.That(CombatEquipmentReader.SameSockets(changed.Materia, raw), Is.False);
        var swapped = Capture(raw, 39);
        Assert.That(swapped.Item.BaseStats[45], Is.EqualTo(72));
        Assert.That(swapped.Item.BaseStats[44], Is.EqualTo(306));
        raw.Materia[2] = 0;
        Assert.That(CombatEquipmentReader.SameSockets(swapped.Materia, raw), Is.False);
    }

    [Test]
    public void EveryMandervilleAndPhantomWeaponAcceptsAllTwelveLegalAllocationsIncludingShields()
    {
        var count = 0;
        var jobs = new HashSet<uint>();
        var items = data.GetExcelSheet<Item>()!;
        foreach (var weapon in data.GetExcelSheet<MandervilleWeaponEnhance>()!)
        {
            var item = items.GetRow(weapon.RowId);
            var job = CombatJobCatalog.Jobs.Single(j => typeof(ClassJobCategory).GetProperty(j.Key)!
                .GetValue(item.ClassJobCategory.Value) is true).JobId;
            jobs.Add(job);
            Assert.That(weapon.Materias.Count, Is.EqualTo(4));
            for (var small = 0; small < 4; small++)
            for (var omit = 0; omit < 4; omit++)
            {
                if (omit == small) continue;
                var raw = Weapon(item.RowId);
                raw.Slot = (short)(item.EquipSlotCategory.Value.OffHand > 0 ? 1 : 0);
                for (var i = 0; i < 4; i++)
                {
                    if (i == omit) continue;
                    var choice = weapon.Materias[i];
                    raw.Materia[i] = checked((ushort)choice.Materia.RowId);
                    raw.MateriaGrades[i] = checked((byte)(i == small ? choice.MateriaSmallValueIndex : choice.MateriaBigValueIndex));
                }
                var slot = Capture(raw, job);
                Assert.That(slot.Item.EffectiveMateria, Is.Empty);
                Assert.That(slot.Materia.Length, Is.EqualTo(3));
                var sync = EquipmentSyncCalculator.Calculate(605, [slot.Item], [slot.Slot]);
                Assert.That(sync.Supported, Is.True);
                foreach (var selected in slot.Materia)
                    Assert.That(sync.SyncedItems[slot.Slot][selected.StatId],
                        Is.EqualTo(Math.Min(selected.NominalValue, slot.Item.TargetCaps[selected.StatId])));
                count++;
            }
        }
        Assert.That(jobs.Count, Is.EqualTo(21));
        Assert.That(count, Is.EqualTo(62 * 12));
    }

    [Test]
    public void PaladinSwordAndShieldHaveSeparateAllowancesAndGradeZeroIsValid()
    {
        var sword = Capture(Weapon(40932, (1403, 6), (1405, 6), (1408, 1)), 19);
        var raw = Weapon(40951, (1403, 4), (1405, 4), (1408, 0));
        raw.Slot = 1;
        var shield = Capture(raw, 19);
        Assert.That((sword.Item.BaseStats[27], shield.Item.BaseStats[27]), Is.EqualTo((219, 87)));
        Assert.That((sword.Item.BaseStats[19], shield.Item.BaseStats[19]), Is.EqualTo((51, 21)));
        var sync = EquipmentSyncCalculator.Calculate(605, [sword.Item, shield.Item], ["mainHand", "offHand"]);
        Assert.That(sync.SyncedItems["mainHand"][27], Is.EqualTo(192));
        Assert.That(sync.SyncedItems["offHand"][27], Is.EqualTo(77));
        Assert.That(sync.StatDelta[19], Is.Zero);
        raw.MateriaGrades[0] = 6;
        Reject(raw, 19, "does not allow");
    }

    [Test]
    public void ResistancePointsHavePerParameterAndTotalLimitsAndRemainBelowTheDutyCap()
    {
        var slot = Capture(Weapon(33463, (1357, 9), (1291, 9), (1319, 7)), 20);
        Assert.That(slot.Item.Source, Does.Contain("ResistanceWeaponAdjust"));
        Assert.That(slot.Item.EffectiveMateria, Is.Empty);
        Assert.That(slot.Item.BaseStats[27], Is.EqualTo(210));
        Assert.That(slot.Item.BaseStats[44], Is.EqualTo(210));
        Assert.That(slot.Item.BaseStats[22], Is.EqualTo(48));
        var sync = EquipmentSyncCalculator.Calculate(605, [slot.Item], [slot.Slot]);
        Assert.That(sync.SyncedItems[slot.Slot], Is.EqualTo(slot.Item.BaseStats));
        Reject(Weapon(33463, (1358, 0), (1291, 9), (1319, 6)), 20, "invalid Resistance");
        Reject(Weapon(33463, (1357, 9), (1291, 9), (1319, 8)), 20, "invalid Resistance");
        Reject(Weapon(33463, (1357, 9), (1291, 9), (1253, 7)), 20, "invalid Resistance");
        Reject(Weapon(33463, (1403, 2)), 20, "invalid Resistance");
    }

    [Test]
    public void AllResistanceWeaponsAcceptAFullAllocationAtTheirOwnLimits()
    {
        var codes = data.GetExcelSheet<Materia>()!.Where(m => m.RowId is >= 1249 and <= 1402)
            .SelectMany(m => Enumerable.Range(0, 10).Select(g => (m.BaseParam.RowId, Amount: (int)m.Value[g],
                Id: (ushort)m.RowId, Grade: (byte)g))).ToDictionary(p => (p.RowId, p.Amount));
        Assert.That(codes.Count, Is.EqualTo(7 * 220));
        var count = 0;
        foreach (var weapon in data.GetExcelSheet<ResistanceWeaponAdjust>()!.Where(w => w.RowId != 0))
        {
            var item = data.GetExcelSheet<Item>()!.GetRow(weapon.RowId);
            var job = CombatJobCatalog.Jobs.Single(j => typeof(ClassJobCategory).GetProperty(j.Key)!
                .GetValue(item.ClassJobCategory.Value) is true).JobId;
            var raw = Weapon(item.RowId);
            raw.Slot = (short)(item.EquipSlotCategory.Value.OffHand > 0 ? 1 : 0);
            for (var i = 0; i < 3; i++)
            {
                var value = i == 2 ? weapon.MaxTotalStats - 2 * weapon.MaxEachStat : weapon.MaxEachStat;
                var code = codes[(weapon.BaseParam[i].RowId, value)];
                raw.Materia[i] = code.Id;
                raw.MateriaGrades[i] = code.Grade;
            }
            var slot = Capture(raw, job);
            Assert.That(slot.Materia.Sum(m => slot.Item.BaseStats[m.StatId]), Is.EqualTo(weapon.MaxTotalStats));
            Assert.That(slot.Item.EffectiveMateria, Is.Empty);
            count++;
        }
        Assert.That(count, Is.EqualTo(36));
    }

    [Test]
    public void PhantomWeaponAt735PreservesTheSmallerAttribute()
    {
        var slot = Capture(Weapon(51017, (1410, 7), (1411, 2), (1412, 7)), 39, 735);
        Assert.That(slot.Item.BaseStats[27], Is.EqualTo(447));
        var sync = EquipmentSyncCalculator.Calculate(735, [slot.Item], [slot.Slot]);
        Assert.That(sync.Supported, Is.True);
        var stats = sync.SyncedItems[slot.Slot];
        Assert.That((stats[27], stats[22], stats[44]), Is.EqualTo((393, 108, 393)));
    }

    [Test]
    public void InvalidAllocationsCannotYieldAnApplicableDeltaOrBypassEquipmentChecks()
    {
        Reject(Weapon(40950), 39, "missing custom");
        Reject(Weapon(40950, (1403, 8), (1405, 8)), 39, "two large");
        Reject(Weapon(40950, (1403, 8), (1403, 8), (1405, 2)), 39, "repeated");
        Reject(Weapon(40950, (1403, 8), (1404, 8), (1405, 8)), 39, "two large");
        Reject(Weapon(40950, (1403, 7), (1404, 8), (1405, 2)), 39, "does not allow");
        Reject(Weapon(40950, (1403, 8), (1407, 8), (1405, 2)), 39, "does not allow");
        Reject(Weapon(40950, (1403, 8), (1411, 7), (1405, 2)), 39, "does not allow");
        Reject(Weapon(40950, (1403, 8), (65535, 2), (1405, 2)), 39, "unknown materia");
        Reject(Weapon(40950, (1403, 8), (1404, 255), (1405, 2)), 39, "unknown materia");
        var raw = Weapon(40950, (1403, 8), (1404, 8), (1405, 2));
        Reject(raw, 20, "class/job");
        Reject(raw, 39, "legacy", actual: false);
        raw.Flags = InventoryItem.ItemFlags.HighQuality;
        Reject(raw, 39, "quality");
        raw.Flags = 0;
        raw.Condition = 0;
        Reject(raw, 39, "broken");
    }

    [Test]
    public void OrdinaryWeaponMeldsStillDisappearOnlyAboveTheCap()
    {
        var determination = data.GetExcelSheet<Materia>()!.Single(m => m.Item[9].RowId == 33933);
        var socket = (checked((ushort)determination.RowId), (byte)9);
        var raw = Weapon(39169, socket, socket, socket);
        foreach (var cap in new uint[] { 605, 635 })
        {
            var observed = Capture(raw, 30, cap);
            Assert.That(observed.Materia.All(m => !m.IsRelicStat), Is.True);
            Assert.That(observed.Item.EffectiveMateria[44], Is.EqualTo(108));
            var sync = EquipmentSyncCalculator.Calculate((int)cap, [observed.Item], [observed.Slot]);
            Assert.That(sync.SyncedItems["mainHand"][44], Is.EqualTo(cap == 635 ? 108 : 0));
        }
    }
}
