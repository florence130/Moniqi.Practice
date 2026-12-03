#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using Lumina.Excel.Sheets;

namespace AnoMech.Core.Native.Implementations;

public sealed record EquipmentMateriaObservation(int Socket, uint MateriaId, byte Grade, uint StatId, int NominalValue, int EffectiveValue);
public sealed record EquipmentSlotObservation(int Index, string Slot, uint ItemId, bool HighQuality, ushort Condition,
    uint ItemLevel, EquipmentMateriaObservation[] Materia, EquipmentSyncItem Item, int PhysicalDamage, int MagicDamage,
    IReadOnlyDictionary<uint,int>? AllBaseStats = null);
public sealed record CombatEquipmentObservation(uint EntityId, DateTimeOffset CapturedAt, int TargetItemLevel,
    bool FullCoverage, EquipmentSlotObservation[] Slots, EquipmentSyncResult Sync, string[] Unsupported,
    EquipmentDefenseProjection? Defense = null);

public sealed unsafe class CombatEquipmentReader
{
    internal static string ReadIdentity()
    {
        if(!Plugin.Framework.IsInFrameworkUpdateThread||InventoryManager.Addresses.Instance.Value==0||InventoryManager.Addresses.GetInventoryContainer.Value==0)
            throw new InvalidOperationException("Equipped identity requires the Framework inventory reader.");
        var manager=InventoryManager.Instance();
        var inventory=manager==null?null:manager->GetInventoryContainer(InventoryType.EquippedItems);
        if(inventory==null||!inventory->IsLoaded||inventory->Items==null||inventory->Size is <13 or >32)
            throw new InvalidOperationException("Equipped identity unavailable.");
        var values=new List<string>();
        foreach(var slot in Slots)
        {
            var item=inventory->Items[slot.Index];
            if(item.IsSymbolic||item.Slot!=slot.Index||item.Container!=InventoryType.EquippedItems)
                throw new InvalidOperationException("Equipped item identity is unresolved.");
            values.Add($"{slot.Index}:{item.ItemId}:{item.Flags}:{item.Condition}");
            for(var i=0;i<item.Materia.Length;i++)values.Add($"{item.Materia[i]}:{item.MateriaGrades[i]}");
        }
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join("|",values))));
    }
    internal static int MateriaContribution(int nominal, int cap, int baseValue, int previouslyApplied) =>
        Math.Max(0,Math.Min(nominal,cap-baseValue-previouslyApplied));
    internal static bool BasicItemResolved(bool customRelic, uint specialBonus, int specialParameter, int condition, int equipLevel) =>
        !customRelic && specialBonus<=1 && specialParameter==0 && condition>0 && equipLevel<=90;
    internal static bool AttributeItemResolved(bool customRelic, uint specialBonus, int specialParameter, int condition, int equipLevel) =>
        !customRelic && specialBonus<=1 && specialParameter==0 && condition>0 && equipLevel is >0 and <=100;
    internal static bool SameItem(uint capturedId, uint currentId, ushort capturedCondition, ushort currentCondition, bool capturedHq, bool currentHq) =>
        capturedId==currentId && (capturedId==0 || (capturedCondition==currentCondition && capturedHq==currentHq));
    internal static EquipmentDefenseItem ItemDefense(int sheetPhysical, int sheetMagical, bool qualityKnown,
        IReadOnlyDictionary<uint, int> qualityAdjustedBonuses, int? physicalCap, int? magicalCap)
    {
        const string source = "Installed CN Item.DefensePhys/DefenseMag plus quality-adjusted defense bonuses; installed ItemLevel/BaseParam defense slot caps";
        var physicalBonus = qualityAdjustedBonuses.GetValueOrDefault(21u);
        var magicalBonus = qualityAdjustedBonuses.GetValueOrDefault(24u);
        if (!qualityKnown || sheetPhysical is < 0 or > 100000 || sheetMagical is < 0 or > 100000 ||
            physicalBonus is < 0 or > 100000 || magicalBonus is < 0 or > 100000 ||
            sheetPhysical + physicalBonus > 100000 || sheetMagical + magicalBonus > 100000)
            return new(null, null, physicalCap, magicalCap, source + "; unresolved quality or defense values");
        return new(sheetPhysical + physicalBonus, sheetMagical + magicalBonus, physicalCap, magicalCap, source,
            sheetPhysical, sheetMagical, physicalBonus, magicalBonus);
    }

    private static uint[]? DefenseStatuses(uint entity)
    {
        var local = Plugin.ObjectTable.LocalPlayer;
        if (local == null || local.Address == 0 || local.EntityId != entity) return null;
        var ids = new List<uint>();
        foreach (var status in ((BattleChara*)local.Address)->StatusManager.Status)
            if (status.StatusId != 0) ids.Add(status.StatusId);
        return ids.ToArray();
    }
    static readonly (int Index, string Name, string Category, string Percent)[] Slots = {
        (0,"mainHand","MainHand","TwoHandWeaponPercent"),(1,"offHand","OffHand","OffHandPercent"),
        (2,"head","Head","HeadPercent"),(3,"body","Body","ChestPercent"),(4,"hands","Gloves","HandsPercent"),
        (6,"legs","Legs","LegsPercent"),(7,"feet","Feet","FeetPercent"),(8,"ears","Ears","EarringPercent"),
        (9,"neck","Neck","NecklacePercent"),(10,"wrists","Wrists","BraceletPercent"),
        (11,"rightRing","FingerR","RingPercent"),(12,"leftRing","FingerL","RingPercent") };
    static readonly Dictionary<uint,string> StatFields = new() { [1]="Strength",[2]="Dexterity",[3]="Vitality",[4]="Intelligence",[5]="Mind",[6]="Piety",[19]="Tenacity",[22]="DirectHitRate",[27]="CriticalHit",[44]="Determination",[45]="SkillSpeed",[46]="SpellSpeed" };
    static int Field(object row, string name) => Convert.ToInt32(row.GetType().GetProperty(name)?.GetValue(row) ?? throw new InvalidOperationException("Missing typed sheet property " + name));

    public bool TryRead(out CombatEquipmentObservation? result, out string reason, int targetItemLevel = 605)
        => ReadCore(out result,out reason,targetItemLevel,false);

    public bool TryReadAttributes(out CombatEquipmentObservation? result,out string reason,int targetItemLevel=605)
        => ReadCore(out result,out reason,targetItemLevel,true);

    private bool ReadCore(out CombatEquipmentObservation? result,out string reason,int targetItemLevel,bool attributeContract)
    {
        result = null; reason = "";
        if (!Plugin.Framework.IsInFrameworkUpdateThread || !Plugin.ClientState.IsLoggedIn) { reason="Framework logged-in observation required"; return false; }
        if (!new CombatStatsReader().TryRead(out var stats,out reason) || stats == null) return false;
        if (InventoryManager.Addresses.Instance.Value == 0 || InventoryManager.Addresses.GetInventoryContainer.Value == 0) { reason="Typed inventory functions unresolved"; return false; }
        var manager = InventoryManager.Instance();
        if (manager == null) { reason="Inventory unavailable"; return false; }
        var inventory = manager->GetInventoryContainer(InventoryType.EquippedItems);
        if (inventory == null || !inventory->IsLoaded || inventory->Type != InventoryType.EquippedItems || inventory->Size is < 13 or > 32 || inventory->Items == null) { reason="Equipped inventory unavailable"; return false; }
        try
        {
            var errors = new List<string>(); var observations = new List<EquipmentSlotObservation>();
            var defenseErrors = new List<string>(); var defenseStatuses = DefenseStatuses(stats.EntityId);
            if (attributeContract ? stats.EffectiveLevel is not (90 or 100) || stats.IsLevelSynced : stats.EffectiveLevel != 90 || stats.IsLevelSynced)
                errors.Add(attributeContract?"Attribute capture requires an unchanged actual unsynced90/100 character":"Only unchanged unsynced level90 equipment delta is supported");
            var levels = Plugin.DataManager.GetExcelSheet<ItemLevel>();
            if (!levels.TryGetRow((uint)targetItemLevel,out var target)) { reason="Missing target ItemLevel"; return false; }
            foreach (var slot in Slots)
            {
                var raw = inventory->Items[slot.Index];
                if (raw.IsSymbolic || raw.Slot != slot.Index || raw.Container != InventoryType.EquippedItems) { errors.Add("Invalid equipped slot " + slot.Name); continue; }
                var original = new Dictionary<uint,int>(); var effective = new Dictionary<uint,int>(); var caps = new Dictionary<uint,int>();
                var melds = new List<EquipmentMateriaObservation>();
                var hq = (raw.Flags & InventoryItem.ItemFlags.HighQuality) != 0;
                if (raw.ItemId == 0)
                {
                    observations.Add(new(slot.Index,slot.Name,0,false,0,0,Array.Empty<EquipmentMateriaObservation>(),new(slot.Name,0,0,original,effective,caps,true,"Explicit empty native slot",new(0,0,0,0,"Explicit empty native slot defense")),0,0)); continue;
                }
                if (!Plugin.DataManager.GetExcelSheet<Item>().TryGetRow(raw.ItemId,out var item) || !levels.TryGetRow(item.LevelItem.RowId,out var nativeLevel)) { errors.Add("Missing item source " + raw.ItemId); continue; }
                var category = item.EquipSlotCategory.Value;
                if (Field(category,slot.Category) <= 0) errors.Add("Item/category slot mismatch " + slot.Name);
                var customRelic=Plugin.DataManager.GetExcelSheet<ResistanceWeaponAdjust>().TryGetRow(raw.ItemId,out _) ||
                    Plugin.DataManager.GetExcelSheet<MandervilleWeaponEnhance>().TryGetRow(raw.ItemId,out _);
                bool resolved = attributeContract
                    ? AttributeItemResolved(customRelic,item.ItemSpecialBonus.RowId,item.ItemSpecialBonusParam,raw.Condition,item.LevelEquip)
                    : BasicItemResolved(customRelic,item.ItemSpecialBonus.RowId,item.ItemSpecialBonusParam,raw.Condition,item.LevelEquip);
                if(attributeContract && (hq&&!item.CanBeHq || CombatJobCatalog.Find(stats.ClassJobId) is not{} actualJob ||
                    item.ClassJobCategory.Value.GetType().GetProperty(actualJob.Key)?.GetValue(item.ClassJobCategory.Value) is not true))
                    resolved=false;
                if (Slots.Any(other => other.Index != slot.Index && other.Index != 1 && !(slot.Index>=11 && other.Index>=11) && Field(category,other.Category) != 0)) resolved = false;
                if (!resolved) errors.Add("Relic/special/broken/level-scaled item unsupported: " + raw.ItemId);
                for (int i=0;i<item.BaseParam.Count;i++) if(item.BaseParam[i].RowId != 0) original[item.BaseParam[i].RowId]=item.BaseParamValue[i];
                if(hq) for(int i=0;i<item.BaseParamSpecial.Count;i++) if(item.BaseParamSpecial[i].RowId != 0)
                    original[item.BaseParamSpecial[i].RowId]=original.GetValueOrDefault(item.BaseParamSpecial[i].RowId)+item.BaseParamValueSpecial[i];
                var allBaseStats = new Dictionary<uint,int>(original);
                foreach(var stat in original.Keys.ToArray()) if(!StatFields.ContainsKey(stat))
                {
                    original.Remove(stat);
                    if(stat is not (12 or 13 or 14 or 21 or 24)) { resolved=false; errors.Add("Unmodelled base attribute "+stat+" on "+slot.Name); }
                }
                var percent = slot.Index == 0 && category.OffHand == 0 ? "OneHandWeaponPercent" : slot.Percent;
                int Cap(uint stat, ItemLevel level)
                {
                    var field = stat == 21 ? "Defense" : stat == 24 ? "MagicDefense" : StatFields.GetValueOrDefault(stat)
                        ?? throw new InvalidOperationException("Unsupported attribute " + stat);
                    var bp = Plugin.DataManager.GetExcelSheet<BaseParam>().GetRow(stat);
                    if (item.BaseParamModifier >= bp.MeldParam.Count) throw new InvalidOperationException("Invalid meld modifier");
                    return stat is 21 or 24
                        ? EquipmentSyncCalculator.CalculateDefenseSlotCap(Field(level,field),bp.MeldParam[item.BaseParamModifier],Field(bp,percent))
                        : EquipmentSyncCalculator.CalculateSlotCap(Field(level,field),bp.MeldParam[item.BaseParamModifier],Field(bp,percent));
                }
                var defense = ItemDefense(item.DefensePhys, item.DefenseMag, !hq || item.CanBeHq, allBaseStats, null, null);
                try { defense = defense with { TargetPhysicalCap = Cap(21,target), TargetMagicalCap = Cap(24,target) }; }
                catch (Exception error) { defense = defense with { Source = defense.Source + "; defense cap unsupported: " + error.Message }; }
                foreach(var stat in original.Keys) caps[stat]=Cap(stat,target);
                for(int i=0;i<raw.Materia.Length;i++)
                {
                    if(raw.Materia[i]==0) continue;
                    var grade=raw.MateriaGrades[i];
                    if(!Plugin.DataManager.GetExcelSheet<Materia>().TryGetRow(raw.Materia[i],out var materia) || grade>=materia.Value.Count) { errors.Add("Invalid materia " + slot.Name); continue; }
                    uint stat=materia.BaseParam.RowId; int nominal=materia.Value[grade];
                    if(!StatFields.ContainsKey(stat)) { resolved=false; errors.Add("Unmodelled materia attribute "+stat+" on "+slot.Name); melds.Add(new(i,raw.Materia[i],grade,stat,nominal,0)); continue; }
                    var contribution=MateriaContribution(nominal,Cap(stat,nativeLevel),original.GetValueOrDefault(stat),effective.GetValueOrDefault(stat));
                    effective[stat]=effective.GetValueOrDefault(stat)+contribution; caps[stat]=Cap(stat,target);
                    melds.Add(new(i,raw.Materia[i],grade,stat,nominal,contribution));
                }
                observations.Add(new(slot.Index,slot.Name,raw.ItemId,hq,raw.Condition,item.LevelItem.RowId,melds.ToArray(),
                    new(slot.Name,raw.ItemId,(int)item.LevelItem.RowId,original,effective,caps,resolved,"Native equipped inventory + installed CN Item/BaseParam/ItemLevel/Materia; excludes base params12/13/14/21/24 from combat attribute delta",defense),item.DamagePhys,item.DamageMag,allBaseStats));
            }
            var sync=EquipmentSyncCalculator.Calculate(targetItemLevel,observations.Select(x=>x.Item).ToArray(),Slots.Select(x=>x.Name).ToArray());
            if(Plugin.ObjectTable.LocalPlayer?.EntityId != stats.EntityId) { reason="Player changed during inventory observation"; return false; }
            foreach(var observed in observations)
            {
                var current=inventory->Items[observed.Index];
                if(!SameItem(observed.ItemId,current.ItemId,observed.Condition,current.Condition,observed.HighQuality,
                    (current.Flags & InventoryItem.ItemFlags.HighQuality)!=0)) { errors.Add("Equipment changed during observation"); defenseErrors.Add("Equipment changed during defense observation"); }
                if(current.ItemId==0) continue;
                for(int socket=0;socket<current.Materia.Length;socket++)
                {
                    var captured=observed.Materia.FirstOrDefault(m=>m.Socket==socket);
                    if(current.Materia[socket]!=(captured?.MateriaId ?? 0) ||
                        (captured!=null && current.MateriaGrades[socket]!=captured.Grade)) errors.Add("Materia changed during observation");
                }
            }
            if (stats.EffectiveLevel != 90 || stats.IsLevelSynced) defenseErrors.Add("Defense projection requires an unchanged unsynced level90 baseline.");
            if (Plugin.Game.Zone != null || ZoneControl.Current?.IsContained == true)
                defenseErrors.Add("Capture defense projection before local entry; current local attributes must not be projected again.");
            var finalStatuses = DefenseStatuses(stats.EntityId);
            if (defenseStatuses == null || finalStatuses == null || defenseStatuses.Length != 0 || finalStatuses.Length != 0)
                defenseErrors.Add("Active or unavailable status context requires defense modifier decomposition before projection.");
            if (!new CombatStatsReader().TryRead(out var finalStats, out _) || finalStats == null ||
                finalStats.EntityId != stats.EntityId || finalStats.ClassJobId != stats.ClassJobId || finalStats.EffectiveLevel != stats.EffectiveLevel ||
                finalStats.PhysicalDefense != stats.PhysicalDefense || finalStats.MagicalDefense != stats.MagicalDefense)
                defenseErrors.Add("Native player identity/level/defense changed or could not be verified during equipment capture.");
            var defenseProjection = EquipmentSyncCalculator.ProjectDefense(stats.PhysicalDefense, stats.MagicalDefense,
                sync.Defense, defenseErrors.Count == 0, string.Join("; ", defenseErrors));
            errors.AddRange(sync.Unsupported);
            result=new(stats.EntityId,DateTimeOffset.UtcNow,targetItemLevel,errors.Count==0 && sync.Supported,observations.ToArray(),sync,errors.ToArray(),defenseProjection);
            reason="Read-only full equipment observation; FullCoverage concerns equipment only, not final character buffs/HP";
            return true;
        }
        catch(Exception e) { reason="Equipment observation unsupported: " + e.Message; return false; }
    }
}
