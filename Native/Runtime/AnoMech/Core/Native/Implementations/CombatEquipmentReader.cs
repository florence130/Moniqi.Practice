#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using AnoMech.Core.Combat;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using Lumina.Excel.Sheets;
using static AnoMech.Core.Native.Implementations.CombatEquipmentSheet;

namespace AnoMech.Core.Native.Implementations;

public sealed record EquipmentMateriaObservation(int Socket, uint MateriaId, byte Grade, uint StatId, int NominalValue, int EffectiveValue,
    bool IsRelicStat = false);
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
    internal static bool AttributeItemResolved(bool unresolvedRelic, uint specialBonus, int specialParameter, int condition, int equipLevel) =>
        !unresolvedRelic && specialBonus<=1 && specialParameter==0 && condition>0 && equipLevel is >0 and <=100;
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
    public bool TryRead(out CombatEquipmentObservation? result, out string reason, int targetItemLevel = 605)
        => ReadCore(out result,out reason,targetItemLevel,false);

    public bool TryReadAttributes(out CombatEquipmentObservation? result,out string reason,int targetItemLevel=605)
        => ReadCore(out result,out reason,targetItemLevel,true);

    internal static CombatEquipmentSlotReader InstalledSlots() => new(Plugin.DataManager.GetExcelSheet<Item>(),
        Plugin.DataManager.GetExcelSheet<ItemLevel>(), Plugin.DataManager.GetExcelSheet<BaseParam>(),
        Plugin.DataManager.GetExcelSheet<Materia>(), Plugin.DataManager.GetExcelSheet<MandervilleWeaponEnhance>(),
        Plugin.DataManager.GetExcelSheet<ResistanceWeaponAdjust>());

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
            var reader = InstalledSlots();
            foreach (var slot in Slots)
            {
                var observed = reader.Read(slot, inventory->Items[slot.Index], stats.ClassJobId, target, attributeContract, errors);
                if (observed != null) observations.Add(observed);
            }
            var sync=EquipmentSyncCalculator.Calculate(targetItemLevel,observations.Select(x=>x.Item).ToArray(),Slots.Select(x=>x.Name).ToArray());
            if(Plugin.ObjectTable.LocalPlayer?.EntityId != stats.EntityId) { reason="Player changed during inventory observation"; return false; }
            foreach(var observed in observations)
            {
                var current=inventory->Items[observed.Index];
                if(!SameItem(observed.ItemId,current.ItemId,observed.Condition,current.Condition,observed.HighQuality,
                    (current.Flags & InventoryItem.ItemFlags.HighQuality)!=0)) { errors.Add("Equipment changed during observation"); defenseErrors.Add("Equipment changed during defense observation"); }
                if(current.ItemId==0) continue;
                if (!SameSockets(observed.Materia, current)) errors.Add("Materia or weapon attributes changed during observation: " + observed.Slot);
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

    internal static bool SameSockets(EquipmentMateriaObservation[] captured, InventoryItem current)
    {
        var next = 0;
        for (var i = 0; i < current.Materia.Length; i++)
        {
            if (current.Materia[i] == 0) continue;
            if (next >= captured.Length || captured[next].Socket != i || captured[next].MateriaId != current.Materia[i] ||
                captured[next].Grade != current.MateriaGrades[i]) return false;
            next++;
        }
        return next == captured.Length;
    }
}
