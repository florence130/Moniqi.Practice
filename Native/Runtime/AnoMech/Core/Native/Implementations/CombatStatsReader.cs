#nullable enable
using System;
using System.Collections.Generic;
using AnoMech.Core.Native.Interfaces;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Component.Text;
using FFXIVClientStructs.STD;
using Lumina.Excel.Sheets;
using CSFramework = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework;

namespace AnoMech.Core.Native.Implementations;

public sealed unsafe class CombatStatsReader : ICombatStatsSource
{
    public bool TryRead(out CombatStatsSnapshot? snapshot, out string reason)
    {
        snapshot = null;
        if (!CanRead(out reason)) return false;
        if (UIState.Addresses.Instance.Value == 0) { reason = "UIState static address is unresolved."; return false; }
        var ui = UIState.Instance();
        if (ui == null) { reason = "UIState is unavailable."; return false; }
        var state = &ui->PlayerState;
        var local = Plugin.ObjectTable.LocalPlayer;
        if (local == null || local.Address == 0 || !state->IsLoaded) { reason = "Local player state is not loaded."; return false; }
        var player = (BattleChara*)local.Address;
        if (state->EntityId == 0 || state->EntityId != player->EntityId || state->CurrentClassJobId != player->ClassJob)
        { reason = "PlayerState identity/job does not match the actual local character."; return false; }
        var effective = state->IsLevelSynced ? state->SyncedLevel : state->CurrentLevel;
        if (effective is < 1 or > byte.MaxValue || state->CurrentLevel < effective || player->Level != effective)
        { reason = "Character and PlayerState level/sync context disagree."; return false; }
        try
        {
            if (!Plugin.DataManager.GetExcelSheet<ClassJob>().TryGetRow(state->CurrentClassJobId, out var job)
                || job.PrimaryStat is < 1 or > 6)
            { reason = "A supported ClassJob primary-stat row is unavailable."; return false; }
            int Read(PlayerAttribute attribute) => state->Attributes[(int)attribute];
            var primary = state->Attributes[job.PrimaryStat];
            if (primary <= 0 || Read(PlayerAttribute.Determination) < 0 || Read(PlayerAttribute.CriticalHit) < 0
                || Read(PlayerAttribute.DirectHitRate) < 0 || Read(PlayerAttribute.Tenacity) < 0)
            { reason = "Current combat attributes are invalid or not initialized."; return false; }
            var unsupported = new List<string>
            {
                "Effective weapon damage is unsupported: raw damage attributes and equipment sheet values are exposed separately; no synchronized weapon-damage conversion is assumed.",
                "This snapshot copies actual current client attributes and does not independently certify complete duty item-level synchronization. It does not apply the separately reported equipment-defense projection; an observed synced level or complete offensive profile does not establish i605 DEF/MDef."
            };
            if (!TryCopyDefenses(state->Attributes, out var defense, out var magicDefense, out var defenseReason))
                unsupported.Add(defenseReason);
            var weapon = ReadWeapon(out var weaponReason);
            if (weapon == null) unsupported.Add(weaponReason);
            snapshot = new(player->EntityId, state->ContentId, state->CurrentClassJobId,
                state->CurrentLevel, state->SyncedLevel, state->IsLevelSynced, (byte)effective,
                Read(PlayerAttribute.Strength), Read(PlayerAttribute.Dexterity), Read(PlayerAttribute.Vitality),
                Read(PlayerAttribute.Intelligence), Read(PlayerAttribute.Mind), Read(PlayerAttribute.Piety),
                Read(PlayerAttribute.Determination), Read(PlayerAttribute.CriticalHit), Read(PlayerAttribute.DirectHitRate),
                Read(PlayerAttribute.Tenacity), Read(PlayerAttribute.SkillSpeed), Read(PlayerAttribute.SpellSpeed),
                Read(PlayerAttribute.AttackPower), Read(PlayerAttribute.AttackMagicPotency), Read(PlayerAttribute.HealingMagicPotency),
                job.PrimaryStat, primary, Read(PlayerAttribute.PhysicalDamage), Read(PlayerAttribute.MagicDamage), Read(PlayerAttribute.Delay),
                weapon, DateTimeOffset.UtcNow, unsupported.ToArray(), defense, magicDefense,
                "Actual current local-player UIState.PlayerState.Attributes[PlayerAttribute.Defense/MagicDefense]; no equipment defense projection");
            if (Plugin.ObjectTable.LocalPlayer?.Address != local.Address || player->EntityId != snapshot.EntityId
                || state->CurrentClassJobId != snapshot.ClassJobId || player->Level != snapshot.EffectiveLevel)
            { snapshot = null; reason = "Player identity changed during observation."; return false; }
            reason = "Current native attributes copied; inspect Unsupported before calculating synchronized damage.";
            return true;
        }
        catch (Exception error) { snapshot = null; reason = "Combat stat observation failed: " + error.GetType().Name; return false; }
    }

    internal static bool TryCopyDefenses(ReadOnlySpan<int> attributes, out int? physical, out int? magical, out string reason)
    {
        physical = magical = null;
        var defenseIndex = (int)PlayerAttribute.Defense;
        var magicIndex = (int)PlayerAttribute.MagicDefense;
        if (attributes.Length <= Math.Max(defenseIndex, magicIndex))
        { reason = "Actual defense attributes are unavailable: the typed attribute span is too short."; return false; }
        var defense = attributes[defenseIndex]; var magicDefense = attributes[magicIndex];
        if (defense is >= 0 and <= 100000) physical = defense;
        if (magicDefense is >= 0 and <= 100000) magical = magicDefense;
        reason = physical.HasValue && magical.HasValue
            ? "Actual native defense attributes copied without projection."
            : "Actual DEF/MDef contains an invalid value outside0..100000; invalid fields remain unknown, with no inferred replacement.";
        return physical.HasValue && magical.HasValue;
    }

    private static EquippedWeaponStats? ReadWeapon(out string reason)
    {
        reason = "Equipped main-hand observation is unavailable.";
        if (InventoryManager.Addresses.Instance.Value == 0 || InventoryManager.Addresses.GetInventoryContainer.Value == 0) return null;
        var manager = InventoryManager.Instance();
        if (manager == null) return null;
        var equipped = manager->GetInventoryContainer(InventoryType.EquippedItems);
        if (equipped == null || !equipped->IsLoaded || equipped->Type != InventoryType.EquippedItems || equipped->Size is < 1 or > 32 || equipped->Items == null) return null;
        var weapon = equipped->Items[0];
        if (weapon.IsSymbolic || weapon.Slot != 0 || weapon.Container != InventoryType.EquippedItems || weapon.ItemId == 0) return null;
        if (!Plugin.DataManager.GetExcelSheet<Item>().TryGetRow(weapon.ItemId, out var item)
            || item.EquipSlotCategory.ValueNullable is not { MainHand: > 0 }) return null;
        var hq = (weapon.Flags & InventoryItem.ItemFlags.HighQuality) != 0;
        var physicalBonus = 0; var magicBonus = 0;
        if (hq)
            for (var i = 0; i < item.BaseParamSpecial.Count; i++)
            {
                if (item.BaseParamSpecial[i].RowId == (uint)PlayerAttribute.PhysicalDamage) physicalBonus += item.BaseParamValueSpecial[i];
                if (item.BaseParamSpecial[i].RowId == (uint)PlayerAttribute.MagicDamage) magicBonus += item.BaseParamValueSpecial[i];
            }
        return new(weapon.ItemId, hq, weapon.Condition, item.LevelItem.RowId, item.DamagePhys, item.DamageMag, item.Delayms, physicalBonus, magicBonus);
    }

    public bool TryReadGlobalNumber(int oneBasedIndex, out uint value, out string reason)
    {
        value = 0;
        if (!CanRead(out reason)) return false;
        if (oneBasedIndex is < 1 or > 256) { reason = "Unsupported global-number index."; return false; }
        if (CSFramework.Addresses.Instance.Value == 0) { reason = "Framework static address is unresolved."; return false; }
        var framework = CSFramework.Instance();
        if (framework == null || framework->UIModule == null) { reason = "The UI module is unavailable."; return false; }
        var uiModule = framework->UIModule;
        if (uiModule->VirtualTable == null || uiModule->VirtualTable->GetRaptureTextModule == null)
        { reason = "The typed text-module virtual function is unbound."; return false; }
        var text = uiModule->GetRaptureTextModule();
        if (text == null) { reason = "The text module is unavailable."; return false; }
        ref var globals = ref text->TextModule.MacroDecoder.GlobalParameters;
        return TryCopyGlobalNumber(in globals, oneBasedIndex, out value, out reason);
    }

    internal static bool TryCopyGlobalNumber(in StdDeque<TextParameter> globals, int oneBasedIndex, out uint value, out string reason)
    {
        value = 0;
        if (oneBasedIndex is < 1 or > 256) { reason = "Unsupported global-number index."; return false; }
        if (globals.Map == null || globals.MapSize == 0 || globals.MapSize > 1024 || (globals.MapSize & (globals.MapSize - 1)) != 0
            || globals.MySize < (ulong)oneBasedIndex || globals.MySize > 256 || globals.MyOff > ulong.MaxValue - (ulong)(oneBasedIndex - 1))
        { reason = "The macro global-number deque is unavailable or outside the supported bounds."; return false; }
        // TextParameter occupies a whole deque block in this pinned FFCS layout.
        var block = (globals.MyOff + (ulong)(oneBasedIndex - 1)) & (globals.MapSize - 1);
        if (globals.Map[block] == null) { reason = "The global-number block is unavailable."; return false; }
        var parameter = globals[oneBasedIndex - 1];
        if (parameter.Type != TextParameterType.Integer) { reason = "The macro global parameter is not an initialized integer."; return false; }
        value = unchecked((uint)parameter.IntValue);
        reason = "Copied the raw one-based macro global number; no job/level substitution was performed.";
        return true;
    }

    private static bool CanRead(out string reason)
    {
        reason = "";
        if (!Plugin.Framework.IsInFrameworkUpdateThread) { reason = "Combat stats require the Framework thread."; return false; }
        if (!Plugin.ClientState.IsLoggedIn) { reason = "The client is not logged in."; return false; }
        return true;
    }
}
