using AnoMech.Core.Combat;
using AnoMech.Core.Native.Implementations;
using AnoMech.Tests.Core.Combat;
using Lumina;
using Lumina.Data;
using Lumina.Excel.Sheets;
using System.Text.Json;

namespace AnoMech.Tests.Core.Native.Implementations;

public sealed class InstalledEquipment635Tests
{
    [Test, Category("InstalledClientIntegration")]
    public void EveryPracticeLoadoutUsesItsOwnCnItemsAndUnmeldedSlotCaps()
    {
        var path = Environment.GetEnvironmentVariable("MONIQI_INSTALLED_CN_SQPACK");
        if (!Directory.Exists(path)) Assert.Ignore("Set MONIQI_INSTALLED_CN_SQPACK for CN equipment validation.");
        using var data = new Lumina.GameData(path!, new LuminaOptions { DefaultExcelLanguage = Language.ChineseSimplified });
        var duty = data.GetExcelSheet<ContentFinderCondition>()!.GetRow(908);
        var limit = data.GetExcelSheet<ItemLevel>()!.GetRow((uint)duty.ItemLevelSync);
        var parameters = data.GetExcelSheet<BaseParam>()!;
        var items = data.GetExcelSheet<Item>()!;
        using var stream = typeof(CombatGear635).Assembly.GetManifestResourceStream("Moniqi.Combat.Equipment90.i635.v1.json")!;
        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;
        Assert.That(root.GetProperty("Duty").GetUInt32(), Is.EqualTo(duty.RowId));
        Assert.That(root.GetProperty("Level").GetInt32(), Is.EqualTo((int)duty.ClassJobLevelSync));
        Assert.That(root.GetProperty("ItemLevel").GetUInt32(), Is.EqualTo(limit.RowId));
        var all = root.GetProperty("Gear");
        var used = new HashSet<uint>();
        foreach (var job in CombatJobCatalog.Jobs)
        {
            var ids = root.GetProperty("Jobs").GetProperty(job.JobId.ToString()).Deserialize<uint[]>()!;
            Assert.That(ids, Has.Length.EqualTo(CombatEquipmentSheet.Slots.Length));
            for (var index = 0; index < ids.Length; ++index)
            {
                var slot = CombatEquipmentSheet.Slots[index];
                var id = ids[index];
                if (index == 1 && job.Key != "PLD")
                {
                    Assert.That(id, Is.Zero);
                    continue;
                }
                var item = items.GetRow(id);
                var source = all.GetProperty(id.ToString());
                var label = $"{job.Key} {slot.Name} {id}";
                Assert.That(CombatEquipmentSheet.Field(item.ClassJobCategory.Value, job.Key), Is.Positive, label);
                Assert.That(CombatEquipmentSheet.Field(item.EquipSlotCategory.Value, slot.Category), Is.Positive, label);
                Assert.That(source.GetProperty("Slot").GetString(), Is.EqualTo(slot.Name), label);
                Assert.That(source.GetProperty("Level").GetUInt32(), Is.EqualTo(item.LevelItem.RowId), label);
                if (!used.Add(id)) continue;
                var stats = Enumerable.Range(0, item.BaseParam.Count).Where(i => item.BaseParam[i].RowId != 0)
                    .ToDictionary(i => item.BaseParam[i].RowId, i => (int)item.BaseParamValue[i]);
                int Cap(uint stat) => CombatEquipmentSheet.SlotCap(item, parameters.GetRow(stat), limit, slot.Percent);
                Assert.That(source.GetProperty("Stats").Deserialize<Dictionary<uint, int>>(), Is.EqualTo(stats), label);
                Assert.That(source.GetProperty("Caps").Deserialize<Dictionary<uint, int>>(),
                    Is.EqualTo(stats.Keys.ToDictionary(k => k, Cap)), label);
                Assert.That(source.GetProperty("Defense").Deserialize<int[]>(),
                    Is.EqualTo(new int[] { item.DefensePhys, item.DefenseMag, Cap(21), Cap(24) }), label);
                var weapon = source.GetProperty("Weapon").Deserialize<int[]>();
                if (index == 0)
                    Assert.That(weapon, Is.EqualTo(new int[] { item.DamagePhys, item.DamageMag, item.Delayms, item.Unknown3 }), label);
                else Assert.That(weapon, Is.Null, label);
            }
        }
        Assert.That(used.Count, Is.EqualTo(82));
        Assert.That(all.EnumerateObject().Count(), Is.EqualTo(used.Count));
    }

    // NIN positions 3 and 4 in the archived ultimate/top.json. The only change is the weapon.
    private static readonly (uint Id, uint[] Melds)[] Common =
    [
        (0, []), (40785, [33932, 33932]), (46673, []), (46674, []), (46598, []),
        (40789, [33931, 33931]), (38138, [33932, 33932]), (38143, [33933, 33931]),
        (38073, [33932, 33933]), (38078, [33931, 33931]), (38078, [33931, 33931])
    ];

    private static CombatAttributeRequest Read(Lumina.GameData data, bool atCap, CombatJobSync contract)
    {
        var target = contract.Equipment90();
        var levels = data.GetExcelSheet<ItemLevel>()!;
        var level = levels.GetRow((uint)target.ItemLevel);
        var parameters = data.GetExcelSheet<BaseParam>()!;
        var items = data.GetExcelSheet<Item>()!;
        var materia = data.GetExcelSheet<Materia>()!.SelectMany(m => Enumerable.Range(0, m.Item.Count)
            .Where(i => m.Item[i].RowId is 33931 or 33932 or 33933)
            .Select(i => (Id: m.Item[i].RowId, Stat: m.BaseParam.RowId, Amount: (int)m.Value[i]))).ToDictionary(m => m.Id);
        (uint Id, uint[] Melds) weapon = atCap ? (39169u, [33933, 33933, 33933]) : (46639u, []);
        var inventory = new[] { weapon }.Concat(Common).ToArray();
        var slots = new List<EquipmentSyncItem>();
        const string source = "Installed CN rows, archived NIN 3/4, NQ";
        for (var n = 0; n < inventory.Length; n++)
        {
            var slot = CombatEquipmentSheet.Slots[n];
            var (id, sockets) = inventory[n];
            if (id == 0)
            {
                var empty = new Dictionary<uint, int>();
                slots.Add(new(slot.Name, 0, 0, empty, empty, empty, true, source, new(0, 0, 0, 0, source)));
                continue;
            }
            var item = items.GetRow(id);
            Assert.That(item.ClassJobCategory.Value.NIN && !item.CanBeHq, Is.True);
            Assert.That(CombatEquipmentSheet.Field(item.EquipSlotCategory.Value, slot.Category), Is.Positive);
            Assert.That(item.MateriaSlotCount, Is.GreaterThanOrEqualTo(sockets.Length));
            var stats = Enumerable.Range(0, item.BaseParam.Count).Where(i => item.BaseParam[i].RowId != 0)
                .ToDictionary(i => item.BaseParam[i].RowId, i => (int)item.BaseParamValue[i]);
            var melds = new Dictionary<uint, int>();
            int Cap(uint stat, ItemLevel limit) => CombatEquipmentSheet.SlotCap(item, parameters.GetRow(stat), limit, slot.Percent);
            foreach (var socket in sockets)
            {
                var m = materia[socket];
                var previous = melds.GetValueOrDefault(m.Stat);
                melds[m.Stat] = previous + CombatEquipmentReader.MateriaContribution(m.Amount, Cap(m.Stat, item.LevelItem.Value),
                    stats.GetValueOrDefault(m.Stat), previous);
            }
            var caps = stats.Keys.Union(melds.Keys).ToDictionary(stat => stat, stat => Cap(stat, level));
            slots.Add(new(slot.Name, id, (int)item.LevelItem.RowId, stats, melds, caps, true, source,
                CombatEquipmentReader.ItemDefense(item.DefensePhys, item.DefenseMag, true, stats, Cap(21, level), Cap(24, level)), target.ItemLevel));
        }
        var main = items.GetRow(weapon.Id);
        return new(target.ItemLevel == 635 ? CombatAttributeProfile.Level90Item635 : CombatAttributeProfile.Dsr90,
            CombatAttributeRules.Embedded.GameVersion, 30, 1, 5, slots,
            new(main.RowId, (int)main.LevelItem.RowId, main.DamagePhys, main.DamageMag, main.Delayms, source),
            new(49240, true), null, source);
    }

    [Test, Category("InstalledClientIntegration")]
    public void SameNinjaSetsKeepOnlyEligibleMeldsAndUseTheSelectedWeaponCeiling()
    {
        var path = Environment.GetEnvironmentVariable("MONIQI_INSTALLED_CN_SQPACK");
        if (!Directory.Exists(path)) Assert.Ignore("Set MONIQI_INSTALLED_CN_SQPACK for CN equipment validation.");
        using var data = new Lumina.GameData(path!, new LuminaOptions { DefaultExcelLanguage = Language.ChineseSimplified });
        var duty = data.GetExcelSheet<ContentFinderCondition>()!.GetRow(908);
        Assert.That((duty.TerritoryType.RowId, (int)duty.ClassJobLevelSync, (int)duty.ItemLevelSync), Is.EqualTo((1122u, 90, 635)));
        foreach (var sync in new[] { CombatJobSync.Level90Item635V1, CombatJobSync.Level90Item605V1 })
        {
            var cap = sync.Equipment90().ItemLevel;
            var a = Read(data, true, sync);
            var b = Read(data, false, sync);
            var capped = EquipmentSyncCalculator.Calculate(cap, a.Equipment, CombatAttributeProfile.Slots);
            var above = EquipmentSyncCalculator.Calculate(cap, b.Equipment, CombatAttributeProfile.Slots);
            Assert.That(capped.Supported && above.Supported, Is.True);
            Assert.That(capped.Defense!.Supported, Is.True);
            Assert.That(capped.Defense, Is.EqualTo(above.Defense));
            Assert.That(a.Equipment[0].EffectiveMateria[44], Is.EqualTo(108));
            Assert.That(capped.SyncedItems["mainHand"][44], Is.EqualTo(cap == 635 ? 108 : 0));
            Assert.That(above.SyncedItems["mainHand"][22], Is.EqualTo(cap == 635 ? 287 : 269));
            var first = CombatAttributeProfile.Compose(a);
            var second = CombatAttributeProfile.Compose(b);
            Assert.That(first.Attributes[2], Is.EqualTo(second.Attributes[2]));
            Assert.That(first.Attributes[3], Is.EqualTo(second.Attributes[3]));
            Assert.That(first.Attributes[27], Is.EqualTo(second.Attributes[27]));
            Assert.That(first.BaseAndGear[44] - second.BaseAndGear[44], Is.EqualTo(cap == 635 ? 108 : 0));
            Assert.That(second.Attributes[22] - first.Attributes[22], Is.EqualTo(cap == 635 ? 86 : 68));
            Assert.That(first.FoodBonuses[3], Is.Positive);
            var direct = new List<uint>();
            foreach (var owner in new[] { first, second })
            {
                Assert.That(owner.Numeric.WeaponDamage, Is.EqualTo(cap == 635 ? 126 : 120));
                Assert.That(owner.Weapon.DelayMilliseconds, Is.EqualTo(2560));
                var rolls = new CombatHitRolls(.999m, .999m, 1);
                var hit = CombatHitSettlement.Direct(owner.Numeric, DirectFormula.PhysicalDamage, new(
                    CombatHitSettlement.Level90, 1, "direct", 400, 0, 400, [], 1, 0, 0,
                    false, false, true, true, false, false, false, 0, 0, .6, owner.HitAttributes), rolls);
                direct.Add(hit.Amount);
                var swing = CombatAutoSettlement.Damage(CombatAutoSettlement.Level90, owner.Numeric, owner,
                    CombatAutoSettlementTests.Input(owner), rolls);
                Assert.That(swing.Steps["weaponDamage"], Is.EqualTo(owner.Numeric.WeaponDamage));
                TestContext.Out.WriteLine($"i{cap} weapon {owner.Weapon.ItemId}, direct {hit.Amount}, auto {swing.Amount}, DEF {capped.Defense.ProjectedEquipmentPhysical}");
            }
            if (cap == 635) Assert.That(direct[0], Is.GreaterThan(direct[1]));
            else Assert.That(direct[0], Is.EqualTo(direct[1]));
        }
    }
}
