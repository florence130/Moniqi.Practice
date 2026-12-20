#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel;
using Lumina.Excel.Sheets;
using static AnoMech.Core.Native.Implementations.CombatEquipmentSheet;

namespace AnoMech.Core.Native.Implementations;

// Reads a copy of the equipped item. The framework caller rechecks its identity and sockets after capture.
internal sealed class CombatEquipmentSlotReader(ExcelSheet<Item> items, ExcelSheet<ItemLevel> levels,
    ExcelSheet<BaseParam> parameters, ExcelSheet<Materia> materia, ExcelSheet<MandervilleWeaponEnhance> enhancements,
    ExcelSheet<ResistanceWeaponAdjust> adjustments)
{
    internal EquipmentSlotObservation? Read((int Index, string Name, string Category, string Percent) slot,
        InventoryItem raw, uint jobId, ItemLevel target, bool attributeContract, List<string> errors)
    {
        if (raw.IsSymbolic || raw.Slot != slot.Index || raw.Container != InventoryType.EquippedItems)
        {
            errors.Add("Invalid equipped slot " + slot.Name);
            return null;
        }
        var basis = new Dictionary<uint, int>();
        var melds = new Dictionary<uint, int>();
        var caps = new Dictionary<uint, int>();
        if (raw.ItemId == 0)
            return new(slot.Index, slot.Name, 0, false, 0, 0, [],
                new(slot.Name, 0, 0, basis, melds, caps, true, "Explicit empty native slot",
                    new(0, 0, 0, 0, "Explicit empty native slot defense")), 0, 0);
        if (!items.TryGetRow(raw.ItemId, out var item) || !levels.TryGetRow(item.LevelItem.RowId, out var nativeLevel))
        {
            errors.Add("Missing item source " + raw.ItemId);
            return null;
        }

        var initialErrors = errors.Count;
        void Reject(string detail) => errors.Add($"{slot.Name} ({item.RowId}): {detail}");
        int Cap(uint stat, ItemLevel level) => SlotCap(item, parameters.GetRow(stat), level, slot.Percent);
        var hq = (raw.Flags & InventoryItem.ItemFlags.HighQuality) != 0;
        var category = item.EquipSlotCategory.Value;
        if (Field(category, slot.Category) <= 0 || Slots.Any(other => other.Index != slot.Index && other.Index != 1 &&
            !(slot.Index >= 11 && other.Index >= 11) && Field(category, other.Category) != 0))
            Reject("item does not match the equipped slot");
        if (attributeContract && (hq && !item.CanBeHq || CombatJobCatalog.Find(jobId) is not { } job ||
            typeof(ClassJobCategory).GetProperty(job.Key)?.GetValue(item.ClassJobCategory.Value) is not true))
            Reject("invalid quality or class/job");
        for (var i = 0; i < item.BaseParam.Count; i++)
            if (item.BaseParam[i].RowId != 0) basis[item.BaseParam[i].RowId] = item.BaseParamValue[i];
        if (hq)
            for (var i = 0; i < item.BaseParamSpecial.Count; i++)
            {
                var stat = item.BaseParamSpecial[i].RowId;
                if (stat != 0) basis[stat] = basis.GetValueOrDefault(stat) + item.BaseParamValueSpecial[i];
            }

        var enhanced = enhancements.TryGetRow(item.RowId, out var enhancement);
        var adjusted = adjustments.TryGetRow(item.RowId, out var adjustment);
        var relic = enhanced || adjusted;
        var sockets = new List<EquipmentMateriaObservation>();
        for (var i = 0; i < raw.Materia.Length; i++)
        {
            var id = raw.Materia[i];
            if (id == 0) continue;
            var grade = raw.MateriaGrades[i];
            if (!materia.TryGetRow(id, out var row) || grade >= row.Value.Count)
            {
                sockets.Add(new(i, id, grade, 0, 0, 0, relic));
                Reject($"unknown materia or weapon attribute {id}/{grade}");
                continue;
            }
            var stat = row.BaseParam.RowId;
            var value = (int)row.Value[grade];
            if (!StatFields.ContainsKey(stat))
            {
                sockets.Add(new(i, id, grade, stat, value, 0, relic));
                Reject("unmodelled socket attribute " + stat);
                continue;
            }
            if (relic)
            {
                sockets.Add(new(i, id, grade, stat, value, value, true));
                continue;
            }
            var contribution = CombatEquipmentReader.MateriaContribution(value, Cap(stat, nativeLevel),
                basis.GetValueOrDefault(stat), melds.GetValueOrDefault(stat));
            melds[stat] = melds.GetValueOrDefault(stat) + contribution;
            caps[stat] = Cap(stat, target);
            sockets.Add(new(i, id, grade, stat, value, contribution));
        }

        // The old level-90 delta reader has no current-panel check. Keep its original eligibility.
        var source = "Native equipped inventory + installed CN Item/BaseParam/ItemLevel/Materia";
        string? relicError = null;
        if (attributeContract && relic)
        {
            source += enhanced ? " + MandervilleWeaponEnhance" : " + ResistanceWeaponAdjust";
            relicError = slot.Index is not (0 or 1) || item.MateriaSlotCount != 0 || enhanced == adjusted
                ? "ambiguous custom weapon definition"
                : ValidateRelic(sockets, basis, enhanced ? enhancement : null, adjustment);
            if (relicError != null) Reject(relicError);
            else
                // The item stores these base attributes in its socket array. Ordinary melds alone disappear on sync.
                foreach (var socket in sockets) basis.Add(socket.StatId, socket.NominalValue);
        }
        var eligible = attributeContract
            ? CombatEquipmentReader.AttributeItemResolved(relicError != null, item.ItemSpecialBonus.RowId,
                item.ItemSpecialBonusParam, raw.Condition, item.LevelEquip)
            : CombatEquipmentReader.BasicItemResolved(relic, item.ItemSpecialBonus.RowId,
                item.ItemSpecialBonusParam, raw.Condition, item.LevelEquip);
        if (!eligible && relicError == null)
            Reject(raw.Condition == 0 ? "broken equipment" : "unsupported item bonus, equipment level or legacy relic projection");

        var allBaseStats = new Dictionary<uint, int>(basis);
        foreach (var stat in basis.Keys.ToArray())
        {
            if (StatFields.ContainsKey(stat)) caps[stat] = Cap(stat, target);
            else
            {
                basis.Remove(stat);
                if (stat is not (12 or 13 or 14 or 21 or 24)) Reject("unmodelled base attribute " + stat);
            }
        }
        var defense = CombatEquipmentReader.ItemDefense(item.DefensePhys, item.DefenseMag, !hq || item.CanBeHq, allBaseStats, null, null);
        try { defense = defense with { TargetPhysicalCap = Cap(21, target), TargetMagicalCap = Cap(24, target) }; }
        catch (Exception error) { defense = defense with { Source = defense.Source + "; defense cap unsupported: " + error.Message }; }
        return new(slot.Index, slot.Name, raw.ItemId, hq, raw.Condition, item.LevelItem.RowId, sockets.ToArray(),
            new(slot.Name, raw.ItemId, (int)item.LevelItem.RowId, basis, melds, caps, errors.Count == initialErrors,
                source + "; excludes base params12/13/14/21/24 from combat attribute delta", defense, (int)target.RowId),
            item.DamagePhys, item.DamageMag, allBaseStats);
    }

    private static string? ValidateRelic(List<EquipmentMateriaObservation> sockets, Dictionary<uint, int> basis,
        MandervilleWeaponEnhance? enhancement, ResistanceWeaponAdjust adjustment)
    {
        if (sockets.Count == 0) return "missing custom weapon attributes";
        var seen = new HashSet<uint>();
        var large = 0;
        var total = 0;
        foreach (var socket in sockets)
        {
            if (socket.StatId is not (6 or 19 or 22 or 27 or 44 or 45 or 46) || socket.NominalValue <= 0 ||
                basis.ContainsKey(socket.StatId) || !seen.Add(socket.StatId))
                return "invalid or repeated custom weapon attribute " + socket.StatId;
            if (enhancement is { } weapon)
            {
                var matched = false;
                foreach (var choice in weapon.Materias)
                {
                    if (choice.Materia.RowId != socket.MateriaId) continue;
                    if (socket.Grade == choice.MateriaBigValueIndex) large++;
                    else if (socket.Grade != choice.MateriaSmallValueIndex) break;
                    matched = true;
                    break;
                }
                if (!matched) return $"weapon does not allow attribute {socket.MateriaId}/{socket.Grade}";
            }
            else
            {
                // CN Resistance allocations use seven consecutive blocks of 22 value rows (1..220).
                var allowed = false;
                foreach (var choice in adjustment.BaseParam)
                    if (choice.RowId == socket.StatId) allowed = true;
                total += socket.NominalValue;
                if (!allowed || socket.MateriaId is < 1249 or > 1402 ||
                    socket.NominalValue > adjustment.MaxEachStat || total > adjustment.MaxTotalStats)
                    return "invalid Resistance weapon allocation";
            }
        }
        return enhancement != null && (sockets.Count != 3 || large != 2)
            ? "expected two large and one small weapon attributes" : null;
    }
}
