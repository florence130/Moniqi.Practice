using System;
using AnoMech.Core.Native.Interfaces;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Bar = FFXIVClientStructs.FFXIV.Client.UI.Misc.RaptureHotbarModule;
using Cell = FFXIVClientStructs.FFXIV.Client.UI.Misc.RaptureHotbarModule.HotbarSlot;
using Display = FFXIVClientStructs.FFXIV.Client.UI.Misc.RaptureHotbarModule.HotbarUIIntermediate;
using SlotType = FFXIVClientStructs.FFXIV.Client.UI.Misc.RaptureHotbarModule.HotbarSlotType;

namespace AnoMech.Core.Native.Implementations;

// Project into the game's display cache and per-frame UI data. Never swap
// commands, copy a native Utf8String, write SavedHotbars or change job flags.
internal sealed unsafe class PracticeActionHotbar : IDisposable
{
    private readonly Hook<Bar.Delegates.PrepareSlotForRender>? render;
    private readonly Hook<Bar.Delegates.PopulateIntermediateFromSlot>? populate;
    private readonly Hook<Bar.Delegates.GetSlotAppearance>? appearance;
    private readonly Presentation?[] originals = new Presentation?[18 * 16];
    private ILocalActionSet? owner;
    private Bar* module;
    private bool disposed;
    internal bool Available => !disposed && (render != null || populate != null);

    internal PracticeActionHotbar(IGameInteropProvider provider)
    {
        Install(provider, ref render, Bar.Addresses.PrepareSlotForRender.Value, Render);
        if (render == null) Install(provider, ref populate, Bar.Addresses.PopulateIntermediateFromSlot.Value, Populate);
        if (Available) Install(provider, ref appearance, Bar.Addresses.GetSlotAppearance.Value, Appearance);
        DiagnosticLog.Info($"[PracticeHotbar] render={render != null} populate={populate != null} appearance={appearance != null}.");
    }

    private static void Install<T>(IGameInteropProvider provider, ref Hook<T>? hook, nint address, T callback) where T : Delegate
    {
        if (address == 0) return;
        try { hook = provider.HookFromAddress(address, callback); hook.Enable(); }
        catch (Exception error)
        {
            hook?.Dispose();
            hook = null;
            DiagnosticLog.Warn($"[PracticeHotbar] {typeof(T).Name} unavailable: {error.Message}");
        }
    }

    public void Dispose()
    {
        if (owner != null) Release(owner);
        disposed = true;
        appearance?.Dispose();
        render?.Dispose();
        populate?.Dispose();
    }

    private ILocalActionSet? Active => Available && LocalPlayerInputHooks.PracticeActions(ActionType.Action) is { ProjectHotbar: true } run
        ? run : null;

    // Pressed slots can redraw from the original apparent ID before the next
    // intermediate is prepared. Snapshot only the presentation fields, once.
    internal readonly record struct Presentation(SlotType Command, uint Id, SlotType BaseType, uint Base,
        SlotType CurrentType, uint Current, ushort Param, uint Icon)
    {
        internal static Presentation Read(in Cell cell) => new(cell.CommandType, cell.CommandId, cell.OriginalApparentSlotType,
            cell.OriginalApparentActionId, cell.ApparentSlotType, cell.ApparentActionId, cell.ApparentActionModeParam, cell.IconId);

        internal bool Matches(in Cell cell) => Command == cell.CommandType && Id == cell.CommandId;

        internal void Restore(ref Cell cell)
        {
            if (!Matches(cell)) return;
            cell.OriginalApparentSlotType = BaseType;
            cell.OriginalApparentActionId = Base;
            cell.ApparentSlotType = CurrentType;
            cell.ApparentActionId = Current;
            cell.ApparentActionModeParam = Param;
            cell.IconId = Icon;
        }
    }

    internal static void ProjectDisplay(ref Cell cell, LocalActionSlot action)
    {
        cell.OriginalApparentSlotType = cell.ApparentSlotType = action.Action == 0 ? SlotType.Empty : SlotType.Action;
        cell.OriginalApparentActionId = cell.ApparentActionId = action.Action;
        cell.ApparentActionModeParam = 0;
        cell.IconId = action.Icon;
    }

    internal void CheckOwner()
    {
        if (owner != null && !ReferenceEquals(owner, Active)) Release(owner);
    }

    internal void Release(ILocalActionSet run)
    {
        if (!ReferenceEquals(run, owner)) return;
        if (module != null && Bar.Instance() == module)
            for (var i = 0; i < originals.Length; ++i)
                if (originals[i] is { } saved) saved.Restore(ref module->Hotbars[i / 16].Slots[i % 16]);
        Array.Clear(originals);
        module = null;
        owner = null;
    }

    // Standard rows have twelve usable slots even though the backing store has sixteen.
    internal static int Index(uint bar, uint slot) => bar switch
    {
        < 2 when slot < 12 => (int)(bar * 12 + slot),
        10 or 11 when slot < 16 => (int)((bar - 10) * 16 + slot),
        _ => -1
    };

    internal static bool Resolve(ILocalActionSet run, uint bar, uint slot, SlotType original, out LocalActionSlot action)
    {
        if (!run.ProjectHotbar) { action = default; return false; }
        int index = Index(bar, slot);
        action = index >= 0 ? run.Slot(index) : default;
        // Keep utility, menu, item and macro slots outside the temporary kit intact.
        return action.Action != 0 || (bar < 18 && slot < (bar < 10 ? 12 : 16) && original is SlotType.Action or SlotType.PvPCombo);
    }

    internal static bool Locate(Bar* self, Cell* cell, out uint bar, out uint slot)
    {
        bar = slot = 0;
        if (self == null || cell == null) return false;
        fixed (Cell* first = self->Hotbars[0].Slots)
        {
            long offset = (byte*)cell - (byte*)first;
            if (offset < 0 || offset >= self->Hotbars.Length * sizeof(Bar.Hotbar)) return false;
            bar = (uint)(offset / sizeof(Bar.Hotbar));
            long within = offset % sizeof(Bar.Hotbar);
            slot = (uint)(within / sizeof(Cell));
            return within % sizeof(Cell) == 0 && slot < self->Hotbars[(int)bar].Slots.Length;
        }
    }

    private bool Project(Bar* self, Cell* cell, out LocalActionSlot action)
    {
        action = default;
        if (Active is not { } run || !Locate(self, cell, out var bar, out var slot) || bar >= 18) return false;
        if (owner != null && (module != self || !ReferenceEquals(owner, run))) Release(owner);
        ref var original = ref originals[bar * 16 + slot];
        if (!Resolve(run, bar, slot, cell->CommandType, out action))
        {
            if (original is { } saved) { saved.Restore(ref *cell); original = null; }
            return false;
        }
        owner = run;
        module = self;
        if (original is not { } previous || !previous.Matches(in *cell)) original = Presentation.Read(in *cell);
        ProjectDisplay(ref *cell, action);
        return true;
    }

    // ExecuteSlotById is shared with marker handling. Soil can resolve the pointer
    // overload to that same address, so there is deliberately only one input hook.
    internal byte? Execute(Bar* self, uint bar, uint slot)
    {
        if (Active is not { } run || self == null || bar >= self->Hotbars.Length || slot >= self->Hotbars[(int)bar].Slots.Length ||
            !Resolve(run, bar, slot, self->Hotbars[(int)bar].Slots[(int)slot].CommandType, out var action)) return null;
        if (Plugin.Framework.IsInFrameworkUpdateThread)
        {
            // A key-down can precede PrepareSlotForRender after a replacement.
            // Keep the pressed appearance on the exact action we admitted.
            fixed (Cell* cell = &self->Hotbars[(int)bar].Slots[(int)slot])
                if (Project(self, cell, out action) && action.Action != 0) run.OfferAction(action.Action);
        }
        // An occupied key stays consumed during travel, cooldown and input
        // buffering. Failure to start a second skill must not retry the PvE key.
        return 1;
    }

    // A mouse click can bypass indexed execution, particularly for an empty
    // backing cell. Use the clicked component, never a guess based on icon ID.
    internal bool Click(string name, nint address, AtkComponentDragDrop* component)
    {
        if (address == 0 || component == null || Active == null || !IsActionBar(name)) return false;
        var addon = (AddonActionBarBase*)address;
        if (addon->DisplayPetBar || addon->DragDropInProgress || addon->SlotCount is 0 or > 16 ||
            addon->ActionBarSlotVector.Count != addon->SlotCount) return false;
        for (int i = 0; i < addon->SlotCount; ++i)
            if (addon->ActionBarSlotVector[i].ComponentDragDrop == component)
                return Execute(Bar.Instance(), addon->RaptureHotbarId, (uint)i).HasValue;
        return false;
    }

    internal static bool IsActionBar(string name) => name is "_ActionBar" or "_ActionCross" ||
        name is { Length: 12 } && name.StartsWith("_ActionBar0", StringComparison.Ordinal) && name[^1] is >= '1' and <= '9';

    private uint Appearance(SlotType* type, uint* id, ushort* param, Bar* self, Cell* cell)
    {
        if (type == null || id == null || !Project(self, cell, out var action))
            return appearance!.Original(type, id, param, self, cell);
        *type = action.Action == 0 ? SlotType.Empty : SlotType.Action;
        if (param != null) *param = 0;
        return *id = action.Action;
    }

    private void Render(Bar* self, Cell* cell, Display* view)
    {
        var projected = Project(self, cell, out var action);
        render!.Original(self, cell, view);
        if (!projected) { HighlightGeneration(cell, view); return; }
        ProjectDisplay(ref *cell, action);
        if (view != null) Paint(ref *view, action);
    }

    private bool Populate(Bar* self, Cell* cell, Display* view)
    {
        var projected = Project(self, cell, out var action);
        var result = populate!.Original(self, cell, view);
        if (!projected) { if (result) HighlightGeneration(cell, view); return result; }
        ProjectDisplay(ref *cell, action);
        if (view != null) Paint(ref *view, action);
        return action.Action != 0;
    }

    private static void HighlightGeneration(Cell* cell, Display* view)
    {
        if (cell == null || cell->CommandType != SlotType.Action || view == null ||
            view->Type != Display.SlotType.Action || !Plugin.Framework.IsInFrameworkUpdateThread ||
            Plugin.Game?.Player is not { Dead: false } player) return;
        var star = cell->CommandId is 7439 or 8324 && player.Proxy?.ClassJob == 33;
        if (!star && (view->ActionId is < 34627 or > 34630 || player.Proxy?.ClassJob != 41)) return;
        var runtime = (Natives.UserActions as UserActions.UserActions)?.DirectResponseResolver as AnoMech.Control.ClientCombatRuntime
            ?? Plugin.Multiplayer?.PeerCombatRuntime;
        if (star)
        {
            if (runtime?.CurrentPlayerModel is { JobKey: "AST", SharedLocalInput: true, CanDetonateStar: true } modelAst &&
                Natives.Data.Action(8324) is { Icon: > 0 } row)
                PaintStellar(ref *view, modelAst.Snapshot, row.Icon);
            return;
        }
        if (runtime?.CurrentPlayerModel is not { Faulted: false, AwaitingInputResponse: false, JobKey: "VPR", Level: >= 90 } model) return;
        // The source's four highlightIf predicates read REAWAKEN_COMBO.
        // Keep the native combo, input, icon and cooldown untouched.
        view->DrawAnts = model.Resource("REAWAKEN_COMBO") == view->ActionId - 34626;
    }

    internal static void PaintStellar(ref Display view, System.Text.Json.JsonElement snapshot, uint icon)
    {
        // Only the rendered replacement changes. The placement group keeps its own 60s timer.
        foreach (var cd in snapshot.GetProperty("cooldowns").EnumerateArray())
        {
            if (!cd.GetProperty("key").ValueEquals("cd_STELLAR_DETONATION")) continue;
            var ready = cd.GetProperty("stacks").GetDouble() > 0;
            Paint(ref view, new(8324, icon, ready, ready ? 0 : cd.GetProperty("nextStack").GetSingle(),
                cd.GetProperty("currentStackCd").GetSingle()));
            return;
        }
    }

    internal static void Paint(ref Display view, LocalActionSlot action)
    {
        if (action.Action == 0) { view = default; return; }
        if (view.Type != Display.SlotType.Action || view.ActionId != action.Action)
            view.PopUpHelpText = default;
        view.Type = Display.SlotType.Action;
        view.ActionId = action.Action;
        view.IconId = action.Icon;
        view.CostType = view.CostDisplayMode = 0;
        view.CostValue = 0;
        view.CostText = default;
        view.ActionAvailable1 = view.ActionAvailable2 = view.IsTransformationActionUsable = action.Enabled;
        view.ActionTargetSatisfied = true;
        view.DrawAnts = action.Highlight;
        var recharging = action.Remaining > 0 && action.Total > 0;
        uint progress = recharging ? (uint)Math.Clamp(100 - 100 * action.Remaining / action.Total, 1, 99) : 0;
        view.CooldownMode = recharging ? 1u : 0u;
        view.CooldownSeconds = recharging ? (uint)MathF.Ceiling(action.Remaining) : 0;
        view.CooldownPercent = view.LastCooldownPercent = action.Charges > 0 ? 0 : progress;
        view.ChargePercent = view.LastChargePercent = action.Capacity > 1 ? progress : 0;
        view.CurrentChargeCount = action.Capacity > 1 ? action.Charges : -1;
    }
}
