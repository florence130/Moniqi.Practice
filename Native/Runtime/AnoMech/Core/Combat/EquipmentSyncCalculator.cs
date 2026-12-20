using System;
using System.Collections.Generic;
using System.Linq;

namespace AnoMech.Core.Combat;

public sealed record EquipmentSyncItem(string Slot, uint ItemId, int ItemLevel,
    IReadOnlyDictionary<uint, int> BaseStats, IReadOnlyDictionary<uint, int> EffectiveMateria,
    IReadOnlyDictionary<uint, int> TargetCaps, bool ResolvedQualityAndRelicStats, string Source,
    EquipmentDefenseItem? Defense = null, int? TargetItemLevel = null);
public sealed record EquipmentDefenseItem(int? PhysicalDefense, int? MagicalDefense, int? TargetPhysicalCap,
    int? TargetMagicalCap, string Source, int? SheetPhysicalDefense = null, int? SheetMagicalDefense = null,
    int? QualityPhysicalBonus = null, int? QualityMagicalBonus = null);
public sealed record EquipmentDefenseSyncResult(bool Supported, int? CurrentEquipmentPhysical, int? CurrentEquipmentMagical,
    int? ProjectedEquipmentPhysical, int? ProjectedEquipmentMagical, int? PhysicalDelta, int? MagicalDelta, string[] Unsupported,
    int? TargetItemLevel = null);
public sealed record EquipmentDefenseProjection(int? ActualPhysicalDefense, int? ActualMagicalDefense,
    int? ProjectedPhysicalDefense, int? ProjectedMagicalDefense, bool Supported, string[] Unsupported, string Source,
    int? TargetItemLevel = null);
public sealed record EquipmentSyncResult(bool Supported, IReadOnlyDictionary<uint, int> StatDelta,
    IReadOnlyDictionary<string, IReadOnlyDictionary<uint, int>> SyncedItems, string[] Unsupported,
    bool FullCharacterProfile = false, EquipmentDefenseSyncResult? Defense = null);

public static class EquipmentSyncCalculator
{
    public static int CalculateSlotCap(int itemLevelModifier, int meldPercent, int slotPercent)
        => SlotCap(itemLevelModifier, meldPercent, slotPercent, false);

    public static int CalculateDefenseSlotCap(int itemLevelModifier, int meldPercent, int slotPercent)
        => SlotCap(itemLevelModifier, meldPercent, slotPercent, true);

    private static int SlotCap(int itemLevelModifier, int meldPercent, int slotPercent, bool allowZeroSlot)
    {
        if (itemLevelModifier < 0 || itemLevelModifier > 1000000 || meldPercent <= 0 || meldPercent > 1000 ||
            slotPercent < 0 || slotPercent > 1000 || slotPercent == 0 && !allowZeroSlot)
            throw new ArgumentOutOfRangeException(nameof(itemLevelModifier));
        var jobAdjusted = decimal.Floor(itemLevelModifier * (decimal)meldPercent / 100);
        var slotAdjusted = decimal.Floor(jobAdjusted * slotPercent / 100);
        return (int)decimal.Round(slotAdjusted / 10, 0, MidpointRounding.AwayFromZero);
    }
    public static EquipmentSyncResult Calculate(int targetItemLevel, IReadOnlyList<EquipmentSyncItem> items,
        IReadOnlyCollection<string> requiredSlots)
    {
        var errors = new List<string>();
        var delta = new Dictionary<uint, int>();
        var synced = new Dictionary<string, IReadOnlyDictionary<uint, int>>();
        if (targetItemLevel <= 0) errors.Add("Missing target item level");
        if (requiredSlots.Count == 0 || requiredSlots.Distinct().Count() != requiredSlots.Count)
            errors.Add("Required slot inventory is missing or duplicated");
        foreach (var slot in requiredSlots)
            if (items.Count(x => x.Slot == slot) != 1) errors.Add("Expected exactly one item or explicit empty slot: " + slot);
        foreach (var item in items)
        {
            if (!requiredSlots.Contains(item.Slot) || synced.ContainsKey(item.Slot)) { errors.Add("Unexpected or duplicate slot: " + item.Slot); continue; }
            if (!item.ResolvedQualityAndRelicStats || string.IsNullOrWhiteSpace(item.Source))
                errors.Add("Unresolved quality/relic stats or provenance: " + item.Slot);
            if (item.ItemId == 0 && (item.BaseStats.Count > 0 || item.EffectiveMateria.Count > 0)) errors.Add("Empty slot carries attributes: " + item.Slot);
            if (item.ItemId != 0 && item.ItemLevel <= 0) errors.Add("Missing source item level: " + item.Slot);
            if (item.ItemLevel > targetItemLevel && item.TargetItemLevel is { } capLevel && capLevel != targetItemLevel)
                errors.Add("Slot caps belong to a different item level: " + item.Slot);
            var result = new Dictionary<uint, int>();
            foreach (var stat in item.BaseStats.Keys.Concat(item.EffectiveMateria.Keys).Distinct())
            {
                var original = item.BaseStats.GetValueOrDefault(stat);
                var materia = item.EffectiveMateria.GetValueOrDefault(stat);
                if (original < 0 || materia < 0 || original > 100000 || materia > 100000) { errors.Add("Invalid attribute amount: " + item.Slot); continue; }
                var value = original + materia;
                if (item.ItemLevel > targetItemLevel)
                {
                    if (!item.TargetCaps.TryGetValue(stat, out var cap) || cap < 0) { errors.Add("Missing target cap: " + item.Slot + "/" + stat); continue; }
                    value = Math.Min(original, cap);
                }
                result[stat] = value;
                delta[stat] = delta.GetValueOrDefault(stat) + value - original - materia;
            }
            synced[item.Slot] = result;
        }
        // Incomplete inventory must never expose a plausible-looking partial delta for application.
        var defense = CalculateDefense(targetItemLevel, items, requiredSlots);
        return errors.Count > 0 ? new(false, new Dictionary<uint, int>(), synced, errors.ToArray(), Defense: defense) :
            new(true, delta, synced, Array.Empty<string>(), Defense: defense);
    }

    private static EquipmentDefenseSyncResult CalculateDefense(int targetItemLevel, IReadOnlyList<EquipmentSyncItem> items,
        IReadOnlyCollection<string> requiredSlots)
    {
        var errors = new List<string>();
        EquipmentDefenseSyncResult Reject() => new(false, null, null, null, null, null, null, errors.ToArray(), targetItemLevel > 0 ? targetItemLevel : null);
        if (items.Count > 32 || requiredSlots.Count > 32)
        { errors.Add("Defense inventory exceeds the supported slot bound."); return Reject(); }
        if (targetItemLevel <= 0 || requiredSlots.Count == 0 || requiredSlots.Distinct().Count() != requiredSlots.Count)
            errors.Add("Defense projection requires a target item level and unique complete required slots.");
        foreach (var slot in requiredSlots)
            if (items.Count(item => item.Slot == slot) != 1) errors.Add("Defense projection requires one explicit item/empty slot: " + slot);
        if (items.Any(item => !requiredSlots.Contains(item.Slot)) || items.Select(item => item.Slot).Distinct().Count() != items.Count)
            errors.Add("Defense inventory has duplicate or unexpected slots.");
        var currentPhysical = 0; var currentMagical = 0; var projectedPhysical = 0; var projectedMagical = 0;
        foreach (var item in items)
        {
            var defense = item.Defense;
            if (!item.ResolvedQualityAndRelicStats || string.IsNullOrWhiteSpace(item.Source) || defense == null ||
                string.IsNullOrWhiteSpace(defense.Source) || defense.PhysicalDefense is not (>= 0 and <= 100000) ||
                defense.MagicalDefense is not (>= 0 and <= 100000) || item.ItemId != 0 && item.ItemLevel <= 0)
            { errors.Add("Missing or unresolved actual item defense/quality/source: " + item.Slot + "; " + defense?.Source); continue; }
            var physical = defense.PhysicalDefense.Value; var magical = defense.MagicalDefense.Value;
            if (item.ItemId == 0 && (physical != 0 || magical != 0))
            { errors.Add("An empty slot cannot carry armor defense: " + item.Slot); continue; }
            var nextPhysical = physical; var nextMagical = magical;
            if (item.ItemLevel > targetItemLevel)
            {
                if (item.TargetItemLevel is { } capLevel && capLevel != targetItemLevel)
                { errors.Add("Defense caps belong to a different item level: " + item.Slot); continue; }
                if (defense.TargetPhysicalCap is not (>= 0 and <= 100000) || defense.TargetMagicalCap is not (>= 0 and <= 100000))
                { errors.Add("Missing source-backed target defense cap: " + item.Slot); continue; }
                nextPhysical = Math.Min(physical, defense.TargetPhysicalCap.Value);
                nextMagical = Math.Min(magical, defense.TargetMagicalCap.Value);
            }
            currentPhysical += physical; currentMagical += magical;
            projectedPhysical += nextPhysical; projectedMagical += nextMagical;
        }
        if (currentPhysical > 100000 || currentMagical > 100000) errors.Add("Equipment defense total is outside the supported range.");
        return errors.Count != 0 ? Reject() : new(true, currentPhysical, currentMagical, projectedPhysical, projectedMagical,
            projectedPhysical - currentPhysical, projectedMagical - currentMagical, [], targetItemLevel);
    }

    public static EquipmentDefenseProjection ProjectDefense(int? actualPhysical, int? actualMagical,
        EquipmentDefenseSyncResult? equipment, bool contextKnown, string contextReason)
    {
        var errors = new List<string>();
        const string source = "Actual current native defense plus complete source-backed equipment-only defense delta; no client writes or native calibration";
        if (actualPhysical is not (>= 0 and <= 100000) || actualMagical is not (>= 0 and <= 100000))
        {
            errors.Add("Actual native DEF/MDef is missing or invalid.");
            if (actualPhysical is not (>= 0 and <= 100000)) actualPhysical = null;
            if (actualMagical is not (>= 0 and <= 100000)) actualMagical = null;
        }
        if (equipment?.Supported != true) errors.AddRange(equipment?.Unsupported ?? ["Equipment defense coverage is unavailable."]);
        else if (equipment.TargetItemLevel is not > 0 || equipment.CurrentEquipmentPhysical == null || equipment.CurrentEquipmentMagical == null ||
            equipment.ProjectedEquipmentPhysical == null || equipment.ProjectedEquipmentMagical == null ||
            equipment.PhysicalDelta != equipment.ProjectedEquipmentPhysical - equipment.CurrentEquipmentPhysical ||
            equipment.MagicalDelta != equipment.ProjectedEquipmentMagical - equipment.CurrentEquipmentMagical)
            errors.Add("Defense equipment totals and deltas are incomplete or inconsistent.");
        if (equipment?.Supported == true && (actualPhysical < equipment.CurrentEquipmentPhysical || actualMagical < equipment.CurrentEquipmentMagical))
            errors.Add("Actual defense is below the complete equipment total; baseline modifier/quality decomposition is unresolved.");
        if (!contextKnown) errors.Add(string.IsNullOrWhiteSpace(contextReason) ? "Defense projection context is unresolved." : contextReason);
        if (errors.Count != 0) return new(actualPhysical, actualMagical, null, null, false, errors.ToArray(), source, equipment?.TargetItemLevel);
        var physical = actualPhysical!.Value + equipment!.PhysicalDelta!.Value;
        var magical = actualMagical!.Value + equipment.MagicalDelta!.Value;
        if (physical is < 0 or > 100000 || magical is < 0 or > 100000)
            return new(actualPhysical, actualMagical, null, null, false, ["Projected defense is outside the supported range."], source, equipment.TargetItemLevel);
        return new(actualPhysical, actualMagical, physical, magical, true, [], source, equipment.TargetItemLevel);
    }
}
