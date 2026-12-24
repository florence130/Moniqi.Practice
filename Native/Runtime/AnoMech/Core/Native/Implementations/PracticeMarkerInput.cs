using System;
using System.Collections.Generic;
using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Native.Implementations.Pointers;
using AnoMech.Core.Native.Interfaces;
using Dalamud.Game.Addon.Events;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace AnoMech.Core.Native.Implementations;

// The native cursor decides when a position is confirmed. Observe only successful
// requests during an isolated stay. The normal client still owns cancellation,
// territory restrictions, combat locks and the player's saved preset list.
internal sealed unsafe class PracticeMarkerInput : IDisposable
{
    private readonly Hook<MarkingController.Delegates.PlaceFieldMarker>? place;
    private readonly Hook<MarkingController.Delegates.ClearFieldMarker>? clear;
    private readonly Hook<MarkingController.Delegates.ClearFieldMarkers>? clearAll;
    private readonly Hook<MarkingController.Delegates.PlacePreset>? preset;
    private readonly Hook<RaptureHotbarModule.Delegates.ExecuteSlotById>? hotbar;
    private readonly PracticeActionHotbar? actionHotbar;
    internal bool HasHotbar => hotbar != null;
    private bool listening, disposed, executingSign;
    private int fieldDepth;

    internal PracticeMarkerInput(IGameInteropProvider provider, PracticeActionHotbar? actionHotbar = null)
    {
        this.actionHotbar = actionHotbar;
        Install(provider, ref place, MarkingController.Addresses.PlaceFieldMarker.Value, Place);
        Install(provider, ref clear, MarkingController.Addresses.ClearFieldMarker.Value, Clear);
        Install(provider, ref clearAll, MarkingController.Addresses.ClearFieldMarkers.Value, ClearAll);
        Install(provider, ref preset, MarkingController.Addresses.PlacePreset.Value, Preset);
        // Soil 26-12-18-02 resolves ExecuteSlot to the indexed entry too. Its
        // second argument is a bar ID, so the pointer delegate is unsafe here.
        Install(provider, ref hotbar, RaptureHotbarModule.Addresses.ExecuteSlotById.Value, ExecuteSlotById);
        try
        {
            Plugin.AddonLifecycle.RegisterListener(AddonEvent.PreReceiveEvent, OnMarkerClick);
            listening = true;
        }
        catch (Exception error) { DiagnosticLog.Warn($"[PracticeMarkers] Window unavailable: {error.Message}"); }
        DiagnosticLog.Info($"[PracticeMarkers] Ready window={listening} hotbar={hotbar != null} place={place != null} " +
            $"clear={clear != null} clearAll={clearAll != null} preset={preset != null}.");
    }

    // A missing optional input must leave every other marker entry available.
    private static void Install<T>(IGameInteropProvider provider, ref Hook<T>? hook, nint address, T input) where T : Delegate
    {
        try
        {
            if (address == 0) throw new InvalidOperationException("Unavailable in the loaded client SDK.");
            hook = provider.HookFromAddress(address, input);
            hook.Enable();
        }
        catch (Exception error)
        {
            hook?.Dispose();
            hook = null;
            DiagnosticLog.Warn($"[PracticeMarkers] {typeof(T).Name} unavailable: {error.Message}");
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (listening) Plugin.AddonLifecycle.UnregisterListener(AddonEvent.PreReceiveEvent, OnMarkerClick);
        listening = false;
        hotbar?.Dispose();
        preset?.Dispose();
        clearAll?.Dispose();
        clear?.Dispose();
        place?.Dispose();
    }

    private static Game.Game? Practice => ZoneControl.Current?.IsContained == true &&
        Plugin.Game is { MarkersReady: true } game ? game : null;

    private byte Place(MarkingController* self, uint index, Vector3* position)
    {
        if (fieldDepth != 0 || index >= FieldMarkerPresetPacket.Capacity || position == null || Practice is not { } game)
            return place!.Original(self, index, position);
        var point = new Waymark((WaymarkSlot)index, game.World.Coordinates.ToLocal(*position));
        byte result;
        ++fieldDepth;
        try { result = place!.Original(self, index, position); }
        finally { --fieldDepth; }
        return Confirm(game, result, point.Slot, [point]);
    }

    private byte Clear(MarkingController* self, uint index)
    {
        if (fieldDepth != 0 || index >= FieldMarkerPresetPacket.Capacity || Practice is not { } game)
            return clear!.Original(self, index);
        byte result;
        ++fieldDepth;
        try { result = clear!.Original(self, index); }
        finally { --fieldDepth; }
        return Confirm(game, result, (WaymarkSlot)index, []);
    }

    private byte ClearAll(MarkingController* self)
    {
        if (fieldDepth != 0 || Practice is not { } game) return clearAll!.Original(self);
        byte result;
        ++fieldDepth;
        try { result = clearAll!.Original(self); }
        finally { --fieldDepth; }
        return Confirm(game, result, null, []);
    }

    private byte Preset(MarkingController* self, MarkerPresetPlacement* placement)
    {
        if (fieldDepth != 0 || placement == null || Practice is not { } game) return preset!.Original(self, placement);
        var points = ReadPreset(game.World.Coordinates, placement);
        byte result;
        ++fieldDepth;
        try { result = preset!.Original(self, placement); }
        finally { --fieldDepth; }
        return Confirm(game, result, null, points);
    }

    internal static Waymark[] ReadPreset(Coordinates coordinates, MarkerPresetPlacement* placement)
    {
        var points = new List<Waymark>(FieldMarkerPresetPacket.Capacity);
        for (var i = 0; i < FieldMarkerPresetPacket.Capacity; ++i)
        {
            if (!placement->Active[i]) continue;
            var position = new Vector3(placement->X[i], placement->Y[i], placement->Z[i]) / FieldMarkerPresetPacket.PositionScale;
            points.Add(new((WaymarkSlot)i, coordinates.ToLocal(position)));
        }
        return points.ToArray();
    }

    internal static byte Confirm(Game.Game game, byte result, WaymarkSlot? only, Waymark[] points)
    {
        if (result != 0)
        {
            DiagnosticLog.Info($"[PracticeMarkers] Field slot={only?.ToString() ?? "all"} native refusal={result}.");
            return result;
        }
        try
        {
            var accepted = game.TryEditWaymarks(only, points);
            DiagnosticLog.Info($"[PracticeMarkers] Field slot={only?.ToString() ?? "all"} points={points.Length} accepted={accepted}.");
        }
        catch (Exception error) { DiagnosticLog.Warn($"[PracticeMarkers] Field: {error.Message}"); }
        return result;
    }

    // CN Marker rows are one-based. SortOrder differs for Attack6–8.
    internal static Sign? SignFor(uint row, uint icon) => icon switch
    {
        >= 61201 and <= 61205 => (Sign)(icon - 61201),
        >= 61206 and <= 61208 => Sign.Attack6 + (int)(icon - 61206),
        >= 61211 and <= 61213 => Sign.Bind1 + (int)(icon - 61211),
        >= 61221 and <= 61222 => Sign.Ignore1 + (int)(icon - 61221),
        >= 61231 and <= 61234 => Sign.Square + (int)(icon - 61231),
        0 when row is >= 1 and <= 17 => (Sign)(row - 1),
        _ => null
    };

    private static bool Toggle(Game.Game game, Sign sign, string source)
    {
        try
        {
            var target = Plugin.TargetManager.SoftTarget ?? Plugin.TargetManager.Target;
            var accepted = target != null && game.TryToggleSign(sign, target.GameObjectId);
            DiagnosticLog.Info($"[PracticeMarkers] {source} sign={sign} accepted={accepted}.");
            return accepted;
        }
        catch (Exception error)
        {
            DiagnosticLog.Warn($"[PracticeMarkers] Sign: {error.Message}");
            return false;
        }
    }

    internal static Sign? HotbarSign(RaptureHotbarModule* self, uint hotbarId, uint slotId)
    {
        if (self == null || hotbarId >= self->Hotbars.Length) return null;
        var slots = self->Hotbars[(int)hotbarId].Slots;
        if (slotId >= slots.Length) return null;
        ref readonly var slot = ref slots[(int)slotId];
        return slot.CommandType == RaptureHotbarModule.HotbarSlotType.Marker
            ? SignFor(slot.CommandId, slot.IconId) : null;
    }

    private byte ExecuteSlotById(RaptureHotbarModule* self, uint hotbarId, uint slotId)
    {
        if (!disposed && actionHotbar?.Execute(self, hotbarId, slotId) is { } result) return result;
        return ForwardSlot(self, hotbarId, slotId, disposed ? null : Practice, ref executingSign, hotbar!.Original);
    }

    internal static byte ForwardSlot(RaptureHotbarModule* self, uint hotbarId, uint slotId, Game.Game? game,
        ref bool executingSign, RaptureHotbarModule.Delegates.ExecuteSlotById original)
    {
        if (game == null || executingSign || HotbarSign(self, hotbarId, slotId) is not { } sign)
            return original(self, hotbarId, slotId);
        // Capture the soft target before the native hotbar consumes it. Keep
        // native input feedback and its return value, including on rejection.
        executingSign = true;
        try
        {
            Toggle(game, sign, "Hotbar");
            return original(self, hotbarId, slotId);
        }
        finally { executingSign = false; }
    }

    private void OnMarkerClick(AddonEvent type, AddonArgs args)
    {
        if (executingSign || disposed ||
            args is not AddonReceiveEventArgs { AtkEventType: AddonEventType.DragDropClick, PreventOriginalRequested: false } click ||
            click.AtkEventData == 0) return;
        var data = ((AtkEventData*)click.AtkEventData)->DragDropData;
        if (data.MouseButtonId != 0) return;
        if (actionHotbar != null && PracticeActionHotbar.IsActionBar(args.AddonName))
        {
            var source = (AtkResNode*)data.ComponentNode;
            if (source == null && data.DragDropInterface != null) source = (AtkResNode*)data.DragDropInterface->ComponentNode;
            if (source == null && click.AtkEvent != 0) source = ((AtkEvent*)click.AtkEvent)->Node;
            if (source != null && actionHotbar.Click(args.AddonName, args.Addon.Address, source->GetAsAtkComponentDragDrop()))
            {
                args.PreventOriginal();
                return;
            }
        }
        if (Practice is not { } game) return;
        if (data.DragDropInterface == null || data.DragDropInterface->DragDropType != DragDropType.Marker)
        {
            var agents = AgentModule.Instance();
            var agent = agents == null ? null : agents->GetAgentByInternalId(AgentId.Marker);
            var addon = (AtkUnitBase*)args.Addon.Address;
            if (agent == null || addon == null || addon->Id == 0 || agent->GetAddonId() != addon->Id) return;
        }
        var node = (AtkResNode*)data.ComponentNode;
        if (node == null && data.DragDropInterface != null) node = (AtkResNode*)data.DragDropInterface->ComponentNode;
        if (node == null && click.AtkEvent != 0) node = ((AtkEvent*)click.AtkEvent)->Node;
        var component = node == null ? null : node->GetAsAtkComponentDragDrop();
        var icon = component == null || component->AtkComponentIcon == null ? 0u : (uint)component->GetIconId();
        if (SignFor(0, icon) is not { } sign)
        {
            DiagnosticLog.Info($"[PracticeMarkers] Window unrecognized marker icon={icon}.");
            return;
        }
        if (Toggle(game, sign, "Window")) args.PreventOriginal();
    }
}
