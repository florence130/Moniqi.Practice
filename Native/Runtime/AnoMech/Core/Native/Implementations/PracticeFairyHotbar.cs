using FFXIVClientStructs.FFXIV.Client.UI.Arrays;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Bar = FFXIVClientStructs.FFXIV.Client.UI.Misc.RaptureHotbarModule;
using SlotType = FFXIVClientStructs.FFXIV.Client.UI.Misc.RaptureHotbarModule.HotbarSlotType;

namespace AnoMech.Core.Native.Implementations;

// Only the transient keyboard pet bar belongs to this projection. Never load,
// save or remap a numbered hotbar, and never copy native string ownership.
internal static unsafe class PracticeFairyHotbar
{
    internal static ReadOnlySpan<uint> Orders => [1, 2, 3, 4, 5, 6];
    private static Bar* owner;
    private static int* display;
    private static uint mode;
    private static int written;
    private static bool revealed;

    internal static bool Vacant(ref Bar.Hotbar bar)
    {
        foreach (ref var slot in bar.Slots)
            if (slot.CommandType != SlotType.Empty || slot.CommandId != 0) return false;
        return true;
    }

    internal static bool Ours(int mask, int index, in Bar.HotbarSlot slot) =>
        (uint)index < Orders.Length && (mask & (1 << index)) != 0 &&
        slot.CommandType == SlotType.PetAction && slot.CommandId == Orders[index];

    private static NumberArrayData* Array(out int index)
    {
        index = -1;
        var stage = AtkStage.Instance();
        if (stage == null || NumberArrayData.Addresses.SetValueIfDifferent.Value == 0) return null;
        var array = stage->GetNumberArrayData(NumberArrayType.ActionBar);
        if (array == null || array->IntArray == null || array->Size < sizeof(ActionBarNumberArray) / sizeof(int)) return null;
        var data = (ActionBarNumberArray*)array->IntArray;
        index = (int)((int*)&data->DisplayPetBar - array->IntArray);
        return (uint)index < array->Size && array->IntArray[index] is 0 or 1 ? array : null;
    }

    internal static void Sync()
    {
        var bar = Bar.Instance();
        var array = Array(out var index);
        if (bar == null || !bar->ModuleReady || bar->PvPHotbarsActive || bar->UIModule == null || array == null)
        {
            Release();
            return;
        }
        if (owner != bar || display != array->IntArray || mode != bar->PetHotbarMode)
        {
            Release();
            owner = bar;
            display = array->IntArray;
            mode = bar->PetHotbarMode;
            DiagnosticLog.Info($"[ScholarCommand] native pet bar mode={mode} visible={display[index]} vacant={Vacant(ref bar->PetHotbar)}");
        }
        if (Vacant(ref bar->PetHotbar) && Bar.HotbarSlot.Addresses.Set.Value != 0 &&
            Bar.HotbarSlot.Addresses.Clear.Value != 0)
        {
            for (int i = 0; i < Orders.Length; i++)
            {
                bar->PetHotbar.Slots[i].Set(bar->UIModule, SlotType.PetAction, Orders[i]);
                written |= 1 << i;
            }
        }
        if (display[index] == 0 && !Vacant(ref bar->PetHotbar))
        {
            revealed = true;
            array->SetValueIfDifferent(index, 1);
        }
    }

    internal static void Release()
    {
        if (owner == null) return;
        var bar = owner;
        owner = null;
        var mask = written;
        written = 0;
        var hide = revealed;
        revealed = false;
        if (!Plugin.Framework.IsInFrameworkUpdateThread || Bar.Instance() != bar ||
            !bar->ModuleReady || bar->PetHotbarMode != mode) return;
        for (int i = 0; i < Orders.Length; i++)
            if (Ours(mask, i, in bar->PetHotbar.Slots[i])) bar->PetHotbar.Slots[i].Clear();
        var array = Array(out var index);
        if (hide && array != null && display == array->IntArray && display[index] == 1)
            array->SetValueIfDifferent(index, 0);
    }
}
