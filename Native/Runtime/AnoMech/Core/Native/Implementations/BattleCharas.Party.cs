using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using AnoMech.Core.Combat;
using AnoMech.Core.Game.Party;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Network;
using Lumina.Excel;
using Lumina.Excel.Sheets;
using Slot = FFXIVClientStructs.FFXIV.Client.Game.Character.DrawDataContainer.EquipmentSlot;

namespace AnoMech.Core.Native.Implementations;

internal sealed unsafe partial class BattleCharas
{
    private PartyModelCatalog? partyCatalog;

    public PartyAppearance? ReadPartyAppearance()
    {
        if (Plugin.ObjectTable.LocalPlayer is not { Address: not 0 } player) return null;
        var actor = (BattleChara*)player.Address;
        if (actor->EntityId != player.EntityId || actor->DrawData.OwnerObject != (Character*)actor ||
            !BattleCharaProxy.ReadModelReady(actor)) return null;
        ref var draw = ref actor->DrawData;
        Span<byte> equipment = stackalloc byte[PartyAppearance.EquipmentBytes];
        for (var i = 0; i < PartyAppearance.Slots; i++)
        {
            var entry = equipment.Slice(i * PartyAppearance.SlotBytes, PartyAppearance.SlotBytes);
            var item = i == (int)Slot.Head && draw.IsHatHidden ? default : draw.Equipment((Slot)i);
            BinaryPrimitives.WriteUInt16LittleEndian(entry, item.Id);
            entry[2] = item.Variant;
            entry[3] = item.Stain0;
            entry[4] = item.Stain1;
        }
        var look = new PartyAppearance((byte)player.ClassJob.RowId, Convert.ToBase64String(draw.CustomizeData.Data),
            Convert.ToBase64String(equipment), draw.Weapon(DrawDataContainer.WeaponSlot.MainHand).ModelId.Value,
            draw.Weapon(DrawDataContainer.WeaponSlot.OffHand).ModelId.Value);
        return look.Valid ? look : null;
    }

    // The only mutable voice field here belongs to a simulated party actor.
    // Slot reuse or another owner changing it invalidates our restore.
    public void UpdateDoppelVoice(int slot, uint entityId, bool mute, ref ushort? original)
    {
        var manager = CharacterManager.Instance();
        if (manager == null || (uint)slot >= manager->BattleCharas.Length || entityId != DoppelEntityIdBase + (uint)slot) return;
        var actor = BattleCharaProxy.PtrAt(slot);
        if (actor == null || actor->EntityId != entityId) return;
        ApplyDoppelVoice(ref actor->Vfx.VoiceId, mute, ref original);
    }

    internal static void ApplyDoppelVoice(ref ushort voice, bool mute, ref ushort? original)
    {
        if (mute)
        {
            if (voice != 0) original = voice;
            voice = 0;
            return;
        }
        if (original.HasValue && voice == 0) voice = original.Value;
        original = null;
    }

    private void DressDoppel(ref CommonSpawnData common, PartyMemberPreset preset, ExcelSheet<Item> items)
    {
        if (preset.Appearance is not { } look) return;
        Span<byte> face = stackalloc byte[PartyAppearance.FaceBytes];
        Span<byte> gear = stackalloc byte[PartyAppearance.EquipmentBytes];
        if (!look.TryRead(face, gear)) return;
        if (preset.BotModel == 2)
        {
            // My character is a local choice. The bot keeps its own job gear.
            face.CopyTo(common.CustomizeData.Data);
            return;
        }
        try
        {
            var catalog = partyCatalog ??= new PartyModelCatalog(items, Plugin.DataManager.GetExcelSheet<ClassJobCategory>(),
                Plugin.DataManager.GetExcelSheet<CharaMakeType>(), Plugin.DataManager.GetExcelSheet<Stain>());
            if (!catalog.AllowsFace(face)) return;
            face.CopyTo(common.CustomizeData.Data);
            catalog.ApplyGear(ref common, gear);
            catalog.ApplyWeapons(ref common, preset.ClassJob, look);
        }
        catch (Exception e)
        {
            DiagnosticLog.Warn($"[Party] Could not resolve room gear ({e.GetType().Name}). Retaining the job preset.");
        }
    }
}

// Resolve display models against the receiving client's installed sheets. Modded,
// unknown or wrong-slot models cannot replace the matching local job fallback.
internal sealed class PartyModelCatalog
{
    private const ulong WeaponMask = 0x0000_FFFF_FFFF_FFFF;
    private readonly HashSet<(int Slot, uint Model)> equipment = new();
    private readonly Dictionary<(bool OffHand, ulong Model), HashSet<uint>> weapons = new();
    private readonly HashSet<(uint Race, uint Tribe, int Gender)> faces = new();
    private readonly HashSet<byte> dyes = [0];
    private readonly ExcelSheet<ClassJobCategory> classes;

    internal PartyModelCatalog(ExcelSheet<Item> items, ExcelSheet<ClassJobCategory> classes,
        ExcelSheet<CharaMakeType> types, ExcelSheet<Stain> stains)
    {
        this.classes = classes;
        foreach (var type in types)
            faces.Add((type.Race.RowId, type.Tribe.RowId, type.Gender));
        foreach (var dye in stains)
            if (dye.RowId <= byte.MaxValue) dyes.Add((byte)dye.RowId);
        foreach (var item in items)
        {
            if (item.ModelMain == 0 || item.EquipSlotCategory.ValueNullable is not { } slot) continue;
            if (slot.MainHand > 0)
            {
                AddWeapon(false, item.ModelMain, item.ClassJobCategory.RowId);
                AddWeapon(true, item.ModelSub, item.ClassJobCategory.RowId);
            }
            else if (slot.OffHand > 0) AddWeapon(true, item.ModelMain, item.ClassJobCategory.RowId);
            else
            {
                uint model = (uint)item.ModelMain & 0xFFFFFF;
                if (slot.Head > 0) equipment.Add((0, model));
                if (slot.Body > 0) equipment.Add((1, model));
                if (slot.Gloves > 0) equipment.Add((2, model));
                if (slot.Legs > 0) equipment.Add((3, model));
                if (slot.Feet > 0) equipment.Add((4, model));
                if (slot.Ears > 0) equipment.Add((5, model));
                if (slot.Neck > 0) equipment.Add((6, model));
                if (slot.Wrists > 0) equipment.Add((7, model));
                if (slot.FingerR > 0) equipment.Add((8, model));
                if (slot.FingerL > 0) equipment.Add((9, model));
            }
        }
    }

    private void AddWeapon(bool offHand, ulong model, uint category)
    {
        if (model == 0) return;
        var key = (offHand, model & WeaponMask);
        if (!weapons.TryGetValue(key, out var set)) weapons[key] = set = new();
        set.Add(category);
    }

    private bool CanEquip(bool offHand, ulong model, byte job)
    {
        if (!weapons.TryGetValue((offHand, model & WeaponMask), out var categories) ||
            CombatJobCatalog.Find(job) is not { } identity) return false;
        var property = typeof(ClassJobCategory).GetProperty(identity.Key);
        foreach (var id in categories)
            if (classes.TryGetRow(id, out var row) && property?.GetValue(row) is true) return true;
        return false;
    }

    internal bool AllowsFace(ReadOnlySpan<byte> face) => faces.Contains((face[0], face[4], face[1]));
    private byte Dye(byte id) => dyes.Contains(id) ? id : (byte)0;
    private ulong Weapon(ulong model) => (model & WeaponMask) | ((ulong)Dye((byte)(model >> 48)) << 48) |
        ((ulong)Dye((byte)(model >> 56)) << 56);

    internal void ApplyWeapons(ref CommonSpawnData common, byte job, PartyAppearance look)
    {
        if (job != look.Job || !CanEquip(false, look.MainHand, job)) return;
        common.MainhandWeaponModel.Value = Weapon(look.MainHand);
        if (CanEquip(true, look.OffHand, job)) common.OffhandWeaponModel.Value = Weapon(look.OffHand);
    }

    internal void ApplyGear(ref CommonSpawnData common, ReadOnlySpan<byte> gear)
    {
        for (int i = 0; i < PartyAppearance.Slots; i++)
        {
            var data = gear.Slice(i * PartyAppearance.SlotBytes, PartyAppearance.SlotBytes);
            var model = BinaryPrimitives.ReadUInt32LittleEndian(data) & 0xFFFFFF;
            if (model != 0 && !equipment.Contains((i, model))) continue;
            common.EquipmentModelIds[i] = new() { Id = (ushort)model, Variant = (byte)(model >> 16), Stain = Dye(data[3]) };
            if (i < common.ModelStain2Ids.Length) common.ModelStain2Ids[i] = Dye(data[4]);
        }
    }
}
