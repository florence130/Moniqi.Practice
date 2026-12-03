using System.Text.Json;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Implementations;

namespace AnoMech.Tests.Core.Combat;

public sealed class EquipmentDefenseSyncTests
{
    private static string SourcePath()
    {
        for (var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); directory != null; directory = directory.Parent)
        {
            var path = Path.Combine(directory.FullName, "Sources", "Combat", "cn-equipped-regression-items.json");
            if (File.Exists(path)) return path;
        }
        throw new FileNotFoundException("Pinned CN equipment source is unavailable.");
    }

    private static EquipmentSyncItem Item(uint id, string slot, string percent, bool hq)
    {
        using var json = JsonDocument.Parse(File.ReadAllText(SourcePath())); var root = json.RootElement;
        var row = root.GetProperty("Item").EnumerateArray().Single(item => item.GetProperty("RowId").GetUInt32() == id);
        var target = root.GetProperty("ItemLevel").EnumerateArray().Single(level => level.GetProperty("RowId").GetInt32() == 605);
        var map = new Dictionary<uint, int>();
        void Add(string ids, string values)
        {
            var keys = row.GetProperty(ids); var amounts = row.GetProperty(values);
            for (var i = 0; i < keys.GetArrayLength(); i++)
            {
                var stat = keys[i].GetUInt32(); if (stat != 0) map[stat] = map.GetValueOrDefault(stat) + amounts[i].GetInt32();
            }
        }
        Add("BaseParam", "BaseParamValue"); if (hq) Add("BaseParamSpecial", "BaseParamValueSpecial");
        int Cap(uint stat, string name)
        {
            var bp = root.GetProperty("BaseParam").EnumerateArray().Single(param => param.GetProperty("RowId").GetUInt32() == stat);
            return EquipmentSyncCalculator.CalculateDefenseSlotCap(target.GetProperty(name).GetInt32(),
                bp.GetProperty("MeldParam")[row.GetProperty("BaseParamModifier").GetInt32()].GetInt32(), bp.GetProperty(percent).GetInt32());
        }
        var defense = CombatEquipmentReader.ItemDefense(row.GetProperty("DefensePhys").GetInt32(), row.GetProperty("DefenseMag").GetInt32(),
            !hq || row.GetProperty("CanBeHq").GetBoolean(), map, Cap(21, "Defense"), Cap(24, "MagicDefense"));
        return new(slot, id, row.GetProperty("LevelItem").GetInt32(), new Dictionary<uint, int>(), new Dictionary<uint, int>(),
            new Dictionary<uint, int>(), true, "Pinned installed CN item fixture; quality explicitly selected by test", defense);
    }

    private static EquipmentSyncResult Sync(params EquipmentSyncItem[] items) =>
        EquipmentSyncCalculator.Calculate(605, items, items.Select(item => item.Slot).ToArray());

    [Test]
    public void ActualCnHqArmorUsesIndependentSheetDefensePlusBonusAnd605DefenseCaps()
    {
        var head = Item(39057, "head", "HeadPercent", true); var defense = head.Defense!;
        Assert.That(defense.SheetPhysicalDefense, Is.EqualTo(294)); Assert.That(defense.QualityPhysicalBonus, Is.EqualTo(33));
        Assert.That(defense.PhysicalDefense, Is.EqualTo(327)); Assert.That(defense.MagicalDefense, Is.EqualTo(572));
        Assert.That(defense.TargetPhysicalCap, Is.EqualTo(316)); Assert.That(defense.TargetMagicalCap, Is.EqualTo(553));
        var result = Sync(head);
        Assert.That(result.Supported, Is.True); Assert.That(result.Defense!.Supported, Is.True);
        Assert.That(result.Defense.PhysicalDelta, Is.EqualTo(-11)); Assert.That(result.Defense.MagicalDelta, Is.EqualTo(-19));
        Assert.That(result.StatDelta.ContainsKey(21), Is.False); Assert.That(result.StatDelta.ContainsKey(24), Is.False);
        var nq = Sync(Item(39057, "head", "HeadPercent", false)).Defense!;
        Assert.That(nq.CurrentEquipmentPhysical, Is.EqualTo(294)); Assert.That(nq.PhysicalDelta, Is.Zero);
        Assert.That(nq.CurrentEquipmentMagical, Is.EqualTo(515)); Assert.That(nq.MagicalDelta, Is.Zero);
    }

    [Test]
    public void BaseParamOneNeverReplacesTheActualArmorFieldAndExplicitZeroCapRemainsZero()
    {
        var armor = CombatEquipmentReader.ItemDefense(500, 700, true, new Dictionary<uint, int> { [21] = 1, [24] = 1 }, 400, 600);
        Assert.That(armor.PhysicalDefense, Is.EqualTo(501)); Assert.That(armor.MagicalDefense, Is.EqualTo(701));
        var accessory = Item(39070, "ears", "EarringPercent", true);
        Assert.That(accessory.Defense!.SheetPhysicalDefense, Is.Zero); Assert.That(accessory.Defense.PhysicalDefense, Is.EqualTo(1));
        Assert.That(accessory.Defense.TargetPhysicalCap, Is.Zero); Assert.That(accessory.Defense.TargetMagicalCap, Is.Zero);
        var result = Sync(accessory).Defense!;
        Assert.That(result.Supported, Is.True); Assert.That(result.ProjectedEquipmentPhysical, Is.Zero); Assert.That(result.PhysicalDelta, Is.EqualTo(-1));
        Assert.That(EquipmentSyncCalculator.CalculateDefenseSlotCap(4486, 40, 0), Is.Zero);
        Assert.Throws<ArgumentOutOfRangeException>(() => EquipmentSyncCalculator.CalculateSlotCap(4486, 40, 0));
    }

    [Test]
    public void FullSourceArmorDeltaPreservesExplicitNativeBaselineAndNeverCreatesANpcArmorDefault()
    {
        var items = new[] { Item(39057,"head","HeadPercent",true), Item(39058,"body","ChestPercent",true),
            Item(37789,"hands","HandsPercent",true), Item(39060,"legs","LegsPercent",true), Item(37791,"feet","FeetPercent",true) };
        var result = Sync(items).Defense!;
        Assert.That(result.CurrentEquipmentPhysical, Is.EqualTo(1843)); Assert.That(result.CurrentEquipmentMagical, Is.EqualTo(3224));
        Assert.That(result.ProjectedEquipmentPhysical, Is.EqualTo(1794)); Assert.That(result.ProjectedEquipmentMagical, Is.EqualTo(3141));
        var projection = EquipmentSyncCalculator.ProjectDefense(2000, 4000, result, true, "Explicit unmodified fixture baseline");
        Assert.That(projection.Supported, Is.True); Assert.That(projection.ActualPhysicalDefense, Is.EqualTo(2000));
        Assert.That(projection.TargetItemLevel, Is.EqualTo(605));
        Assert.That(projection.ProjectedPhysicalDefense, Is.EqualTo(1951)); Assert.That(projection.ProjectedMagicalDefense, Is.EqualTo(3917));
        Assert.That(EquipmentSyncCalculator.ProjectDefense(null, null, result, true, "").Supported, Is.False);
        Assert.That(EquipmentSyncCalculator.ProjectDefense(1, 1, result, true, "").Supported, Is.False);
    }

    [Test]
    public void MissingDefenseQualityOrInventoryKeepsProjectionUnknownWithoutDisablingOffensiveSync()
    {
        var head = Item(39057, "head", "HeadPercent", true);
        foreach (var item in new[] { head with { Defense = null }, head with { Defense = head.Defense! with { TargetPhysicalCap = null } },
                     head with { Defense = CombatEquipmentReader.ItemDefense(294,515,false,new Dictionary<uint,int>(),316,553) } })
        {
            var result = Sync(item);
            Assert.That(result.Supported, Is.True); Assert.That(result.Defense!.Supported, Is.False);
            Assert.That(result.Defense.PhysicalDelta, Is.Null); Assert.That(result.Defense.CurrentEquipmentPhysical, Is.Null);
        }
        var missing = EquipmentSyncCalculator.Calculate(605, [head], ["head", "body"]);
        Assert.That(missing.Defense!.Supported, Is.False); Assert.That(missing.Defense.PhysicalDelta, Is.Null);
        var unresolved = Sync(head with { ResolvedQualityAndRelicStats = false });
        Assert.That(unresolved.Defense!.Supported, Is.False);
    }

    [Test]
    public void BuffOrUnstableContextPreservesActualValuesButCannotAdvertiseProjectedDefense()
    {
        var sync = Sync(Item(39057,"head","HeadPercent",true));
        var projection = EquipmentSyncCalculator.ProjectDefense(2000, 4000, sync.Defense, false, "Active defense modifiers or changed native baseline");
        Assert.That(projection.ActualPhysicalDefense, Is.EqualTo(2000)); Assert.That(projection.ProjectedPhysicalDefense, Is.Null);
        Assert.That(projection.Supported, Is.False); Assert.That(projection.Unsupported, Has.Some.Contains("Active defense"));
        var input = new CombatProfileInput("fixture",28,90,false,new Dictionary<uint,int>{[5]=2769,[44]=1754,[19]=400},122,120,
            115,1.3m,"Explicit trait fixture",sync,true,[],Defense:projection);
        var profile = CombatProfileBuilder.Build(input);
        Assert.That(profile.ProjectedCoverage, Is.True); Assert.That(profile.Defense!.Supported, Is.False);
    }

    [Test]
    public void AtTargetArmorNeedsNoCapAndLegacyConstructorsHaveNoInventedDefense()
    {
        var item = Item(39057,"head","HeadPercent",true); item = item with { ItemLevel = 605,
            Defense = item.Defense! with { TargetPhysicalCap = null, TargetMagicalCap = null } };
        Assert.That(Sync(item).Defense!.PhysicalDelta, Is.Zero);
        var legacy = new EquipmentSyncResult(true, new Dictionary<uint,int>(), new Dictionary<string,IReadOnlyDictionary<uint,int>>(), []);
        Assert.That(legacy.Defense, Is.Null);
        var empty = new EquipmentSyncItem("head",0,0,new Dictionary<uint,int>(),new Dictionary<uint,int>(),new Dictionary<uint,int>(),true,
            "Explicit empty",new(0,0,0,0,"Explicit empty defense"));
        Assert.That(Sync(empty).Defense!.CurrentEquipmentPhysical, Is.Zero);
        Assert.That(EquipmentSyncCalculator.ProjectDefense(0,0,Sync(empty).Defense,true,"").ProjectedPhysicalDefense, Is.Zero);
    }
}
