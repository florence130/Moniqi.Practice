using System;
using System.Collections.Generic;
using AnoMech.Core.Combat;
using Lumina.Excel.Sheets;

namespace AnoMech.Core.Native.Implementations;

// A saved loadout and the live reader must use the same slot factor, including one-handed swords.
internal static class CombatEquipmentSheet
{
    internal static readonly (int Index, string Name, string Category, string Percent)[] Slots =
    [
        (0,"mainHand","MainHand","TwoHandWeaponPercent"), (1,"offHand","OffHand","OffHandPercent"),
        (2,"head","Head","HeadPercent"), (3,"body","Body","ChestPercent"), (4,"hands","Gloves","HandsPercent"),
        (6,"legs","Legs","LegsPercent"), (7,"feet","Feet","FeetPercent"), (8,"ears","Ears","EarringPercent"),
        (9,"neck","Neck","NecklacePercent"), (10,"wrists","Wrists","BraceletPercent"),
        (11,"rightRing","FingerR","RingPercent"), (12,"leftRing","FingerL","RingPercent")
    ];

    internal static readonly IReadOnlyDictionary<uint,string> StatFields = new Dictionary<uint,string>
    {
        [1]="Strength", [2]="Dexterity", [3]="Vitality", [4]="Intelligence", [5]="Mind", [6]="Piety",
        [19]="Tenacity", [22]="DirectHitRate", [27]="CriticalHit", [44]="Determination", [45]="SkillSpeed", [46]="SpellSpeed"
    };

    internal static int Field(object row, string name) => Convert.ToInt32(row.GetType().GetProperty(name)?.GetValue(row)
        ?? throw new InvalidOperationException("Missing typed sheet property " + name));

    internal static int SlotCap(Item item, BaseParam parameter, ItemLevel level, string slotPercent)
    {
        var stat = parameter.RowId;
        var field = stat == 21 ? "Defense" : stat == 24 ? "MagicDefense" : StatFields.GetValueOrDefault(stat)
            ?? throw new InvalidOperationException("Unsupported attribute " + stat);
        if (item.BaseParamModifier >= parameter.MeldParam.Count) throw new InvalidOperationException("Invalid meld modifier");
        var percent = slotPercent == "TwoHandWeaponPercent" && item.EquipSlotCategory.Value.OffHand == 0
            ? "OneHandWeaponPercent" : slotPercent;
        var meld = parameter.MeldParam[item.BaseParamModifier];
        return stat is 21 or 24
            ? EquipmentSyncCalculator.CalculateDefenseSlotCap(Field(level, field), meld, Field(parameter, percent))
            : EquipmentSyncCalculator.CalculateSlotCap(Field(level, field), meld, Field(parameter, percent));
    }
}
