using System.Text.Json;
using AnoMech.Core.Combat;
using AnoMech.Core.Native.Implementations;
using Lumina;
using Lumina.Data;
using Lumina.Excel.Sheets;

internal static class Equipment635Export
{
    internal static void Write(string destination, bool tea = false)
    {
        var sqpack = Environment.GetEnvironmentVariable("MONIQI_INSTALLED_CN_SQPACK")
            ?? throw new InvalidOperationException("Set MONIQI_INSTALLED_CN_SQPACK to the CN game data directory.");
        var build = File.ReadAllText(Path.Combine(sqpack, "..", "ffxivgame.ver")).Trim();
        using var data = new GameData(sqpack, new LuminaOptions { DefaultExcelLanguage = Language.ChineseSimplified });
        var duty = data.GetExcelSheet<ContentFinderCondition>()!.GetRow(tea ? 694u : 908u);
        var target = data.GetExcelSheet<ItemLevel>()!.GetRow(duty.ItemLevelSync);
        if (build != "2026.11.25.0000.0000" || duty.TerritoryType.RowId != (tea ? 887 : 1122) || duty.ClassJobLevelSync != (tea ? 80 : 90) ||
            target.RowId != (tea ? 475 : 635) || target.PhysicalDamage != (tea ? 100 : 126) || target.MagicalDamage != (tea ? 100 : 126))
            throw new InvalidDataException("Review the installed CN duty and equipment rows before changing the reference.");

        var items = data.GetExcelSheet<Item>()!;
        var parameters = data.GetExcelSheet<BaseParam>()!;
        // One unmelded NQ reference per job. The second ring comes from a different set.
        var pieces = Enumerable.Range(43096, 82).Select(id => items.GetRow((uint)id)).ToArray();
        var gear = new SortedDictionary<uint, object>();
        var loadouts = new SortedDictionary<uint, uint[]>();
        foreach (var job in CombatJobCatalog.Jobs)
        {
            var eligible = pieces.Where(item => typeof(ClassJobCategory).GetProperty(job.Key)?
                .GetValue(item.ClassJobCategory.Value) is true).ToArray();
            var ids = new List<uint>();
            foreach (var slot in CombatEquipmentSheet.Slots)
            {
                if (slot.Name == "offHand" && job.Key != "PLD") { ids.Add(0); continue; }
                var item = eligible.Single(i => CombatEquipmentSheet.Field(i.EquipSlotCategory.Value, slot.Category) > 0 &&
                    (slot.Name == "leftRing") == (i.RowId < 43101));
                if (item.LevelItem.RowId is not (730 or 735) || item.CanBeHq || item.ItemSpecialBonus.RowId > 1 ||
                    item.ItemSpecialBonusParam != 0 || ids.Contains(item.RowId) ||
                    data.GetExcelSheet<ResistanceWeaponAdjust>()!.TryGetRow(item.RowId, out _) ||
                    data.GetExcelSheet<MandervilleWeaponEnhance>()!.TryGetRow(item.RowId, out _))
                    throw new InvalidDataException($"Unresolved equipment at {job.Key} {slot.Name}.");
                ids.Add(item.RowId);
                if (gear.ContainsKey(item.RowId)) continue;
                int Cap(uint stat) => CombatEquipmentSheet.SlotCap(item, parameters.GetRow(stat), target, slot.Percent);
                var stats = new SortedDictionary<uint, int>();
                var physical = (int)item.DefensePhys;
                var magical = (int)item.DefenseMag;
                for (var i = 0; i < item.BaseParam.Count; i++)
                {
                    var stat = item.BaseParam[i].RowId;
                    if (stat == 0) continue;
                    if (stat == 21) physical += item.BaseParamValue[i];
                    else if (stat == 24) magical += item.BaseParamValue[i];
                    else if (CombatEquipmentSheet.StatFields.ContainsKey(stat)) stats.Add(stat, item.BaseParamValue[i]);
                    else throw new InvalidDataException($"Unresolved parameter {stat} on {item.RowId}.");
                }
                gear.Add(item.RowId, new
                {
                    Slot = slot.Name, Level = item.LevelItem.RowId, Stats = stats, Caps = stats.Keys.ToDictionary(stat => stat, Cap),
                    Defense = new[] { physical, magical, Cap(21), Cap(24) },
                    Weapon = slot.Name == "mainHand" ? new int[] { item.DamagePhys, item.DamageMag, item.Delayms, item.Unknown3 } : null
                });
            }
            loadouts.Add(job.JobId, ids.ToArray());
        }

        using var output = new StreamWriter(File.Open(destination, FileMode.CreateNew, FileAccess.Write));
        output.NewLine = "\n";
        output.WriteLine("{");
        output.WriteLine($"  \"Build\": \"{build}\", \"Level\": {duty.ClassJobLevelSync}, \"ItemLevel\": {target.RowId}, \"Duty\": {duty.RowId},");
        output.WriteLine("  \"Jobs\": {");
        output.WriteLine(string.Join(",\n", loadouts.Select(kv => $"    \"{kv.Key}\": {JsonSerializer.Serialize(kv.Value)}")));
        output.WriteLine("  },\n  \"Gear\": {");
        output.WriteLine(string.Join(",\n", gear.Select(kv => $"    \"{kv.Key}\": {JsonSerializer.Serialize(kv.Value)}")));
        output.WriteLine("  }\n}");
    }
}
