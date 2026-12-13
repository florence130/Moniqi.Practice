using System;
using AnoMech.Control;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using Lumina.Excel.Sheets;
using Slot = FFXIVClientStructs.FFXIV.Client.Game.Character.DrawDataContainer.EquipmentSlot;

namespace AnoMech.Core.Native.Implementations;

internal sealed unsafe class PracticeOutfit
{
    private static readonly Slot[] Slots = [Slot.Head, Slot.Body, Slot.Hands, Slot.Legs, Slot.Feet];
    private readonly EquipmentModelId[] original = new EquipmentModelId[Slots.Length];
    private readonly EquipmentModelId[] target = new EquipmentModelId[Slots.Length];
    private readonly bool[] owned = new bool[Slots.Length];
    private (ulong Content, uint Entity, nint Address) owner;
    private int job;
    private bool restoring;

    internal string Update(bool enabled)
    {
        if (!enabled && owner == default) return "使用客户端外观";
        if (Plugin.ObjectTable.LocalPlayer is not { } player || player.Address == 0 ||
            Plugin.PlayerState.ContentId == 0 || player.EntityId is 0 or 0xE0000000)
            return enabled ? "等待本地角色" : "等待恢复原外观";

        var identity = (Plugin.PlayerState.ContentId, player.EntityId, player.Address);
        var actor = (BattleChara*)player.Address;
        if (actor->EntityId != player.EntityId || actor->DrawData.OwnerObject != (Character*)actor)
            return "等待角色绘制数据";
        if (identity != owner) owner = default;
        var current = (int)player.ClassJob.RowId;
        ref var draw = ref actor->DrawData;
        if (owner != default)
        {
            if (!restoring && enabled && job == current)
            {
                for (var i = 0; i < Slots.Length; i++)
                    if (draw.Equipment(Slots[i]).Value != target[i].Value) { restoring = true; break; }
                if (!restoring) return "已应用本地职业装";
            }
            Restore(ref draw);
        }
        if (!enabled) return "使用客户端外观";
        if (!BattleCharaProxy.ReadModelReady(actor) || current == 0) return "等待角色模型";
        var gear = PracticePresentation.Gear(current);
        var sheet = Plugin.DataManager.GetExcelSheet<Item>();
        for (var i = 0; i < Slots.Length; i++)
        {
            var slot = Slots[i];
            var row = slot switch
            {
                Slot.Head => gear.Head, Slot.Body => gear.Body, Slot.Hands => gear.Hands,
                Slot.Legs => gear.Legs, Slot.Feet => gear.Feet, _ => throw new InvalidOperationException()
            };
            if (!sheet.TryGetRow(row, out var item) || (ushort)item.ModelMain == 0 ||
                item.EquipSlotCategory.ValueNullable is not { } category ||
                (slot switch
                {
                    Slot.Head => category.Head, Slot.Body => category.Body, Slot.Hands => category.Gloves,
                    Slot.Legs => category.Legs, Slot.Feet => category.Feet, _ => 0
                }) <= 0)
                throw new InvalidOperationException($"职业装数据无效 · {slot}");
            target[i] = new EquipmentModelId { Id = (ushort)item.ModelMain, Variant = (byte)(item.ModelMain >> 16) };
            original[i] = draw.Equipment(slot);
            owned[i] = false;
        }
        owner = identity;
        job = current;
        restoring = false;
        try
        {
            for (var i = 0; i < Slots.Length; i++)
            {
                if (original[i].Value == target[i].Value) continue;
                owned[i] = true;
                Load(ref draw, Slots[i], target[i]);
            }
        }
        catch
        {
            Restore(ref draw);
            throw;
        }
        return "已应用本地职业装";
    }

    private void Restore(ref DrawDataContainer draw)
    {
        restoring = true;
        Exception? error = null;
        for (var i = Slots.Length - 1; i >= 0; i--)
        {
            if (!owned[i]) continue;
            try
            {
                if (ShouldRestore(draw.Equipment(Slots[i]).Value, target[i].Value))
                    Load(ref draw, Slots[i], original[i]);
                owned[i] = false;
            }
            catch (Exception e) { error ??= e; }
        }
        if (error != null) throw new InvalidOperationException("恢复原外观失败", error);
        owner = default;
    }

    internal static bool ShouldRestore(ulong current, ulong applied) => current == applied;

    private static void Load(ref DrawDataContainer draw, Slot slot, EquipmentModelId model)
    {
        var expected = model.Value;
        draw.LoadEquipment(slot, &model, true);
        if (draw.Equipment(slot).Value != expected) throw new InvalidOperationException($"外观刷新失败 · {slot}");
    }
}
