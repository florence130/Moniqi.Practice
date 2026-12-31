using System.Runtime.InteropServices;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;
using Bar = FFXIVClientStructs.FFXIV.Client.UI.Misc.RaptureHotbarModule;
using SlotType = FFXIVClientStructs.FFXIV.Client.UI.Misc.RaptureHotbarModule.HotbarSlotType;

namespace AnoMech.Tests;

public sealed class PracticeActionHotbarTests
{
    [Test]
    public void StellarReplacementIgnoresThePlacementCooldown()
    {
        using var state = System.Text.Json.JsonDocument.Parse("""
            {"cooldowns":[
                {"key":"cd_EARTHLY_STAR","stacks":0,"nextStack":59,"currentStackCd":60},
                {"key":"cd_STELLAR_DETONATION","stacks":1,"nextStack":0,"currentStackCd":3}
            ]}
            """);
        var view = new Bar.HotbarUIIntermediate { ActionId = 7439, CooldownSeconds = 59, CooldownMode = 1 };
        PracticeActionHotbar.PaintStellar(ref view, state.RootElement, 123);
        Assert.That(view.ActionId, Is.EqualTo(8324));
        Assert.That(view.ActionAvailable1, Is.True);
        Assert.That(view.CooldownSeconds, Is.Zero);
        Assert.That(view.CooldownMode, Is.Zero);
    }

    [Test]
    public unsafe void FairyBarPreservesExistingLayoutsAndReleasesOnlyUnchangedOwnedCommands()
    {
        var module = (Bar*)NativeMemory.AllocZeroed((nuint)sizeof(Bar));
        try
        {
            Assert.That(PracticeFairyHotbar.Vacant(ref module->PetHotbar), Is.True);
            Assert.That(PracticeFairyHotbar.Orders.ToArray(), Is.EqualTo(new uint[] { 1, 2, 3, 4, 5, 6 }));
            ref var cell = ref module->PetHotbar.Slots[2];
            cell.CommandType = SlotType.PetAction;
            cell.CommandId = 3;
            Assert.That(PracticeFairyHotbar.Vacant(ref module->PetHotbar), Is.False);
            Assert.That(PracticeFairyHotbar.Ours(0, 2, in cell), Is.False);
            Assert.That(PracticeFairyHotbar.Ours(4, 2, in cell), Is.True);
            cell.CommandId = 2;
            Assert.That(PracticeFairyHotbar.Ours(4, 2, in cell), Is.False);
            cell.CommandId = 3;
            cell.CommandType = SlotType.Macro;
            Assert.That(PracticeFairyHotbar.Ours(4, 2, in cell), Is.False);
        }
        finally { NativeMemory.Free(module); }
    }

    private sealed class Run : ILocalActionSet
    {
        public bool ProjectHotbar { get; set; } = true;
        public LocalActionSlot Slot(int index) => index is >= 0 and <= 16 ? new((uint)(29486 + index), 123, true) : default;
        public bool OfferAction(uint button) => throw new InvalidOperationException("Rendering must not fire actions.");
    }

    [Test]
    public unsafe void ProjectionLocatesRealCellsAndNeverWritesTheUnderlyingCommand()
    {
        var run = new Run();
        var module = (Bar*)NativeMemory.AllocZeroed((nuint)sizeof(Bar));
        try
        {
            foreach (var (bar, slot, index) in new[] { (0, 0, 0), (0, 11, 11), (1, 0, 12), (10, 15, 15), (11, 0, 16) })
            {
                fixed (Bar.HotbarSlot* cell = &module->Hotbars[bar].Slots[slot])
                {
                    cell->CommandType = SlotType.Macro;
                    cell->CommandId = 76;
                    Assert.That(PracticeActionHotbar.Locate(module, cell, out var b, out var s), Is.True);
                    Assert.That(b, Is.EqualTo(bar));
                    Assert.That(s, Is.EqualTo(slot));
                    Assert.That(PracticeActionHotbar.Resolve(run, b, s, cell->CommandType, out var entry), Is.True);
                    Assert.That(entry.Action, Is.EqualTo(29486 + index));
                    Bar.HotbarUIIntermediate view = default;
                    PracticeActionHotbar.Paint(ref view, entry);
                    Assert.That(view.ActionId, Is.EqualTo(entry.Action));
                    Assert.That(view.IconId, Is.EqualTo(entry.Icon));
                    Assert.That(view.CurrentChargeCount, Is.EqualTo(-1));
                    Assert.That(cell->CommandId, Is.EqualTo(76));
                    Assert.That(cell->CommandType, Is.EqualTo(SlotType.Macro));
                    Assert.That(PracticeActionHotbar.Locate(module, (Bar.HotbarSlot*)((byte*)cell + 1), out _, out _), Is.False);
                }
            }
            Assert.That(PracticeActionHotbar.Locate(module, &module->ScratchSlot, out _, out _), Is.False);
            Assert.That(PracticeActionHotbar.Resolve(run, 0, 1, SlotType.Empty, out _), Is.True);
            Assert.That(PracticeActionHotbar.Resolve(run, 3, 1, SlotType.Macro, out _), Is.False);
            Assert.That(PracticeActionHotbar.Resolve(run, 3, 1, SlotType.Action, out var masked), Is.True);
            Assert.That(masked.Action, Is.Zero);
            Assert.That(PracticeActionHotbar.Resolve(run, 18, 1, SlotType.Action, out _), Is.False);
            run.ProjectHotbar = false;
            Assert.That(PracticeActionHotbar.Resolve(run, 0, 0, SlotType.Action, out _), Is.False);
        }
        finally { NativeMemory.Free(module); }
    }

    [Test]
    public void RepeatedPressUsesThePvpBaseAndCurrentAppearanceUntilRelease()
    {
        Bar.HotbarSlot cell = new()
        {
            CommandType = SlotType.Action, CommandId = 16478, OriginalApparentSlotType = SlotType.Action,
            ApparentSlotType = SlotType.Action, OriginalApparentActionId = 16478, ApparentActionId = 16478, IconId = 77
        };
        var original = PracticeActionHotbar.Presentation.Read(cell);
        foreach (uint id in new uint[] { 29494, 29494, 29495, 29495, 29494 })
        {
            PracticeActionHotbar.ProjectDisplay(ref cell, new(id, 88, false, 1, 20));
            Assert.That(cell.OriginalApparentActionId, Is.EqualTo(id));
            Assert.That(cell.ApparentActionId, Is.EqualTo(id));
            Assert.That(cell.CommandId, Is.EqualTo(16478));
        }
        original.Restore(ref cell);
        Assert.That(PracticeActionHotbar.Presentation.Read(cell), Is.EqualTo(original));
        cell.CommandId = 75;
        cell.ApparentActionId = 75;
        original.Restore(ref cell);
        Assert.That(cell.ApparentActionId, Is.EqualTo(75));
    }

    [Test]
    public void RechargingChargesAndDisabledSlotsDoNotInheritPveDisplayState()
    {
        Bar.HotbarUIIntermediate view = new() { CostValue = 200, ActionId = 75 };
        PracticeActionHotbar.Paint(ref view, new(29491, 300, true, 2.25f, 4.5f, true, 1, 2));
        Assert.That(view.Type, Is.EqualTo(Bar.HotbarUIIntermediate.SlotType.Action));
        Assert.That(view.CostValue, Is.Zero);
        Assert.That(view.ChargePercent, Is.EqualTo(50));
        Assert.That(view.CooldownPercent, Is.Zero);
        Assert.That(view.CurrentChargeCount, Is.EqualTo(1));
        Assert.That(view.DrawAnts && view.ActionAvailable1 && view.ActionAvailable2, Is.True);
        PracticeActionHotbar.Paint(ref view, new(29491, 300, false, 2.25f, 4.5f));
        Assert.That(view.CooldownPercent, Is.EqualTo(50));
        Assert.That(view.CooldownSeconds, Is.EqualTo(3));
        Assert.That(view.DrawAnts || view.ActionAvailable1 || view.ActionAvailable2, Is.False);
        PracticeActionHotbar.Paint(ref view, default);
        Assert.That(view.IconId, Is.Zero);
        Assert.That(view.ActionId, Is.Zero);
        foreach (var name in new[] { "_ActionBar", "_ActionBar01", "_ActionBar09", "_ActionCross" })
            Assert.That(PracticeActionHotbar.IsActionBar(name), Is.True, name);
        foreach (var name in new[] { "_ActionBar00", "_ActionBar10", "_ActionBarEx", "ActionMenu", "_ActionBar01-" })
            Assert.That(PracticeActionHotbar.IsActionBar(name), Is.False, name);
    }
}
