using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using AnoMech.Control;
using AnoMech.Core;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Ai;
using AnoMech.Core.Native.Implementations;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Scenarios.Fru;
using AnoMech.Scenarios.Fru.Encounter;
using AnoMech.Scenarios.Training;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;

namespace AnoMech.Tests;

public sealed class PracticeMarkerTests
{
    private sealed class Practice : IDisposable
    {
        private readonly TestClient.RoomScope scope = new();
        public readonly FakeGame Client = FakeGame.Install();
        public readonly Game Game = new() { ManualPulls = true };

        public Practice()
        {
            DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => Game.Events.Elapsed));
            DalamudServices.Install(nameof(Plugin.Config), new Configuration());
            DalamudServices.Install(nameof(Plugin.Game), Game);
        }

        public void Prepare()
        {
            var duty = new FruControlDuty(Game, developmentEntry: true);
            duty.Enter(r => Assert.That(r.Succeeded, Is.True, r.Message));
            Frames(3);
            duty.Start(nameof(FruEncounterScenario) + ".P4", 912, r => Assert.That(r.Succeeded, Is.True, r.Message));
            Frames(10);
            Assert.That(Game.CanPull, Is.True);
        }

        public IControlDuty EnterDragonsong(string entry)
        {
            Client.BattleCharas.Player.ClassJob = 30;
            Client.BattleCharas.Player.Level = 100;
            DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
            IControlDuty duty = new DragonsongControlDuty(Game, null);
            duty.Enter(entry, r => Assert.That(r.Succeeded, Is.True, r.Message));
            Frames(4);
            Assert.That(Game.ZoneReady, Is.True);
            Assert.That(Game.Opening, Is.Null);
            Assert.That(Game.ActiveScenario, Is.Null);
            return duty;
        }

        public void Frames(int count)
        {
            for (var i = 0; i < count; i++) Client.Frame(.05f, Game.Tick);
        }

        public void Dispose()
        {
            try { Game.Dispose(); }
            finally { scope.Dispose(); }
        }
    }

    [TestCase(nameof(DragonsongRun), true)]
    [TestCase("DragonsongP1PureOfHeartScenario", true)]
    [TestCase(nameof(DragonsongThordanCheckpoint), false)]
    [TestCase("DragonsongP3DiveFromGraceScenario", false)]
    [TestCase("DragonsongP7Scenario", false)]
    public void DragonsongPreviewsTheChosenLayoutBeforeSeatingAndNeverReplacesItOnPull(string entry, bool knights)
    {
        using var p = new Practice();
        var duty = p.EnterDragonsong(entry);
        var field = p.Client.Waymarks;
        var origin = p.Game.World.ScenarioOrigin;
        var visible = field.Visible.ToDictionary();
        Assert.That(visible.Keys, Is.EquivalentTo(Enum.GetValues<WaymarkSlot>()));
        var order = knights
            ? new[] { WaymarkSlot.B, WaymarkSlot.Two, WaymarkSlot.Three, WaymarkSlot.C,
                WaymarkSlot.Four, WaymarkSlot.D, WaymarkSlot.One, WaymarkSlot.A }
            : new[] { WaymarkSlot.A, WaymarkSlot.One, WaymarkSlot.B, WaymarkSlot.Two,
                WaymarkSlot.C, WaymarkSlot.Three, WaymarkSlot.D, WaymarkSlot.Four };
        float[] bearings = knights ? [20, 70, 110, 160, 200, 250, 290, 340] : [0, 45, 90, 135, 180, 225, 270, 315];
        var radius = knights ? 8f : entry == nameof(DragonsongThordanCheckpoint) ? 13.2f : 12f;
        for (var i = 0; i < order.Length; ++i)
            Assert.That(Vector3.Distance(visible[order[i]], origin + DragonsongConstants.Bearing(bearings[i], radius)),
                Is.LessThan(.001f), order[i].ToString());
        Assert.That(field.Placements, Is.EqualTo(1));
        duty.Start(entry, 912, r => Assert.That(r.Succeeded, Is.True, r.Message));
        p.Frames(12);
        Assert.That(p.Game.CanPull, Is.True);
        Assert.That(p.Game.BeginCountdown(error => Assert.That(error, Is.Null)), Is.True);
        p.Frames(1);
        Assert.That(field.Visible, Is.EquivalentTo(visible));
        p.Frames(306);
        Assert.That(p.Game.ActiveScenario, Is.Not.Null);
        Assert.That(field.Visible, Is.EquivalentTo(visible));
        Assert.That(field.Placements, Is.EqualTo(1));
        Assert.That(field.Clears, Is.Zero);
        Assert.That(p.Game.ReturnToLocalOpening(), Is.True);
        p.Frames(2);
        Assert.That(field.Visible, Is.EquivalentTo(visible));
        Assert.That(field.Placements, Is.EqualTo(1));
        Assert.That(p.Game.BeginCountdown(error => Assert.That(error, Is.Null)), Is.True);
        p.Frames(1);
        p.Game.Reset();
        p.Frames(2);
        Assert.That(p.Game.Opening, Is.Null);
        Assert.That(p.Game.ActiveScenario, Is.Null);
        Assert.That(field.Visible, Is.EquivalentTo(visible));
        Assert.That(field.Clears, Is.Zero);
        p.Game.Leave();
        p.Frames(2);
        Assert.That(field.Clears, Is.EqualTo(1));
        Assert.That(field.Visible, Is.Empty);
    }

    [TestCase(nameof(DragonsongRun), true)]
    [TestCase(nameof(DragonsongRun), false)]
    [TestCase("DragonsongP1KnightsScenario", false)]
    public void ThreeNativeEditsSurviveDragonsongSelectionCountdownAndRetry(string entry, bool editBeforeSeating)
    {
        using var p = new Practice();
        var duty = p.EnterDragonsong(entry);
        var game = p.Game;
        var native = p.Client.Waymarks;
        Waymark[] points = [new(WaymarkSlot.A, new(-1, 0, -12)), new(WaymarkSlot.B, new(2, 0, -12)),
            new(WaymarkSlot.C, new(5, 0, -11))];
        var expected = points.ToDictionary(m => m.Slot, m => game.World.ScenarioOrigin + m.Offset);
        void SetThree()
        {
            Assert.That(PracticeMarkerInput.Confirm(game, 0, null, []), Is.Zero);
            foreach (var point in points)
                Assert.That(PracticeMarkerInput.Confirm(game, 0, point.Slot, [point]), Is.Zero);
            Assert.That(native.Visible, Is.EquivalentTo(expected));
        }
        if (editBeforeSeating) SetThree();
        duty.Start(entry, 912, r => Assert.That(r.Succeeded, Is.True, r.Message));
        p.Frames(12);
        if (!editBeforeSeating) SetThree();
        var placements = native.Placements;
        var target = game.World.Party.AllMembers().First(actor => actor != game.Player);
        Assert.That(game.TryToggleSign(Sign.Attack1, target.GameObjectId.Id), Is.True);
        var previousSigns = p.Client.Timeline.Rows.Count(row => row["id"] == "0x1F6");
        Assert.That(game.CanPull, Is.True);
        Assert.That(native.Visible, Is.EquivalentTo(expected));
        Assert.That(game.BeginCountdown(error => Assert.That(error, Is.Null)), Is.True);
        foreach (var frames in new[] { 0, 1, 59, 238, 10 })
        {
            p.Frames(frames);
            Assert.That(native.Visible, Is.EquivalentTo(expected));
            Assert.That(native.Placements, Is.EqualTo(placements));
            Assert.That(native.Clears, Is.Zero);
            Assert.That(p.Client.Timeline.Rows.Count(row => row["id"] == "0x1F6"), Is.EqualTo(previousSigns));
        }
        Assert.That(game.ActiveScenario, Is.Not.Null);
        Assert.That(game.ReturnToLocalOpening(), Is.True);
        Assert.That(native.Visible, Is.EquivalentTo(expected));
        duty.Start(nameof(DragonsongThordanCheckpoint), 912, r => Assert.That(r.Succeeded, Is.True, r.Message));
        p.Frames(4);
        Assert.That(native.Visible, Is.EquivalentTo(expected));
        Assert.That(native.Placements, Is.EqualTo(placements));
        Assert.That(game.TryEditWaymarks(null, []), Is.True);
        Assert.That(game.BeginCountdown(error => Assert.That(error, Is.Null)), Is.True);
        p.Frames(1);
        Assert.That(native.Visible, Is.Empty);
        game.Leave();
        p.Frames(3);
        p.EnterDragonsong(entry);
        Assert.That(native.Visible.Count, Is.EqualTo(8));
        Assert.That(game.World.Waymarks.Edited, Is.False);
    }

    [Test]
    public void UneditedDragonsongLayoutFollowsTheSelectedOpeningAndPeerPhase()
    {
        using var p = new Practice();
        var duty = p.EnterDragonsong(nameof(DragonsongRun));
        var native = p.Client.Waymarks;
        var original = native.Visible.ToDictionary();
        duty.Start(nameof(DragonsongThordanCheckpoint), 912, r => Assert.That(r.Succeeded, Is.True, r.Message));
        p.Frames(4);
        var later = native.Visible.ToDictionary();
        Assert.That(later, Is.Not.EquivalentTo(original));
        duty.Start(nameof(DragonsongRun), 912, r => Assert.That(r.Succeeded, Is.True, r.Message));
        p.Frames(4);
        Assert.That(native.Visible, Is.EquivalentTo(original));
        var run = new DragonsongRun();
        Assert.That(run.FollowPhase("P1.5", p.Game.World), Is.True);
        Assert.That(native.Visible, Is.EquivalentTo(original));
        Assert.That(run.FollowPhase("P2", p.Game.World), Is.True);
        Assert.That(native.Visible, Is.EquivalentTo(later));
        var placements = native.Placements;
        Assert.That(run.FollowPhase("P3", p.Game.World), Is.True);
        var origin = p.Game.World.ScenarioOrigin;
        Assert.That(Vector3.Distance(later[WaymarkSlot.A], origin), Is.EqualTo(13.2f).Within(.001f));
        Assert.That(Vector3.Distance(native.Visible[WaymarkSlot.A], origin), Is.EqualTo(12f).Within(.001f));
        Assert.That(native.Placements, Is.EqualTo(placements + 1));
        Assert.That(run.FollowPhase("P3", p.Game.World), Is.False);
        Assert.That(native.Placements, Is.EqualTo(placements + 1));
        Assert.That(p.Game.TryEditWaymarks(null, []), Is.True);
        Assert.That(new DragonsongRun().FollowPhase("P2", p.Game.World), Is.True);
        Assert.That(native.Visible, Is.Empty);
    }

    [Test]
    public void NativeRowsAndIconsAgreeIncludingLateAttackRows()
    {
        uint[] icons = [61201, 61202, 61203, 61204, 61205, 61211, 61212, 61213, 61221, 61222,
            61231, 61232, 61233, 61234, 61206, 61207, 61208];
        foreach (var sign in Enum.GetValues<Sign>())
        {
            Assert.That(PracticeMarkerInput.SignFor((uint)sign + 1, 0), Is.EqualTo(sign));
            Assert.That(PracticeMarkerInput.SignFor(0, icons[(int)sign]), Is.EqualTo(sign));
        }
        Assert.That(PracticeMarkerInput.SignFor(0, 0), Is.Null);
        Assert.That(PracticeMarkerInput.SignFor(18, 0), Is.Null);
        Assert.That(PracticeMarkerInput.SignFor(1, 61241), Is.Null);
    }

    [Test]
    public unsafe void HotbarOnlyTakesTargetSignsAndLeavesTheFieldCursorAndOrdinaryActionsAlone()
    {
        var module = (RaptureHotbarModule*)NativeMemory.AllocZeroed((nuint)sizeof(RaptureHotbarModule));
        try
        {
            ref var slot = ref module->Hotbars[1].Slots[4];
            slot.CommandId = 15;
            slot.IconId = 61206;
            foreach (var type in new[] { RaptureHotbarModule.HotbarSlotType.Action, RaptureHotbarModule.HotbarSlotType.Macro,
                RaptureHotbarModule.HotbarSlotType.FieldMarker })
            {
                slot.CommandType = type;
                Assert.That(PracticeMarkerInput.HotbarSign(module, 1, 4), Is.Null);
            }
            slot.CommandType = RaptureHotbarModule.HotbarSlotType.Marker;
            Assert.That(PracticeMarkerInput.HotbarSign(module, 1, 4), Is.EqualTo(Sign.Attack6));
            Assert.That(PracticeMarkerInput.HotbarSign(module, 4, 1), Is.Null);
            slot.IconId = 0;
            slot.CommandId = 9;
            module->Hotbars[17].Slots[15] = module->ScratchSlot = slot;
            Assert.That(PracticeMarkerInput.HotbarSign(module, 17, 15), Is.EqualTo(Sign.Ignore1));
            Assert.That(PracticeMarkerInput.HotbarSign(module, 18, 0), Is.Null);
            Assert.That(PracticeMarkerInput.HotbarSign(module, 0, 16), Is.Null);
            Assert.That(PracticeMarkerInput.HotbarSign(module, uint.MaxValue, uint.MaxValue), Is.Null);
            Assert.That(PracticeMarkerInput.HotbarSign(null, 1, 4), Is.Null);
        }
        finally { NativeMemory.Free(module); }
    }

    [Test]
    public unsafe void RepeatedIndexedHotbarInputForwardsBothIdsAndTheNativeResultExactlyOnce()
    {
        using var p = new Practice();
        var module = (RaptureHotbarModule*)NativeMemory.AllocZeroed((nuint)sizeof(RaptureHotbarModule));
        try
        {
            var executingSign = false;
            var calls = new List<(nint Module, uint Bar, uint Slot)>();
            byte Original(RaptureHotbarModule* self, uint bar, uint slot)
            {
                calls.Add(((nint)self, bar, slot));
                return (byte)(calls.Count % 2);
            }

            foreach (var (bar, slot) in new (uint, uint)[] { (0, 0), (1, 4), (9, 11), (17, 15), (18, 0), (0, 16) })
            {
                if (bar < 18 && slot < 16)
                    module->Hotbars[(int)bar].Slots[(int)slot] = new()
                        { CommandType = RaptureHotbarModule.HotbarSlotType.Action, CommandId = 2240 };
                for (var i = 0; i < 32; ++i)
                {
                    var expected = calls.Count + 1;
                    var result = PracticeMarkerInput.ForwardSlot(module, bar, slot, p.Game, ref executingSign, Original);
                    Assert.That(calls, Has.Count.EqualTo(expected));
                    Assert.That(calls[^1], Is.EqualTo(((nint)module, bar, slot)));
                    Assert.That(result, Is.EqualTo(expected % 2));
                    Assert.That(executingSign, Is.False);
                }
            }
        }
        finally { NativeMemory.Free(module); }
    }

    [Test]
    public unsafe void IndexedMarkerIsObservedOnlyInPracticeAndOnlyOnceDuringNestedExecution()
    {
        using var p = new Practice();
        var previous = Plugin.TargetManager;
        var module = (RaptureHotbarModule*)NativeMemory.AllocZeroed((nuint)sizeof(RaptureHotbarModule));
        try
        {
            DalamudServices.Install(nameof(Plugin.TargetManager), DispatchProxy.Create<ITargetManager, DalamudServices.NullService>());
            module->Hotbars[1].Slots[2] = new() { CommandType = RaptureHotbarModule.HotbarSlotType.Marker, CommandId = 1 };
            var executingSign = false;
            var calls = 0;
            byte Original(RaptureHotbarModule* self, uint bar, uint slot)
            {
                ++calls;
                if (calls == 2)
                {
                    Assert.That(executingSign, Is.True);
                    return PracticeMarkerInput.ForwardSlot(self, bar, slot, p.Game, ref executingSign, Original);
                }
                return 0;
            }

            static int Signs() => DiagnosticLog.Snapshot().Count(line => line.Contains("Hotbar sign=Attack1"));
            var before = Signs();
            Assert.That(PracticeMarkerInput.ForwardSlot(module, 1, 2, null, ref executingSign, Original), Is.Zero);
            Assert.That(Signs(), Is.EqualTo(before));
            Assert.That(PracticeMarkerInput.ForwardSlot(module, 1, 2, p.Game, ref executingSign, Original), Is.Zero);
            Assert.That(calls, Is.EqualTo(3));
            Assert.That(executingSign, Is.False);
            Assert.That(Signs(), Is.EqualTo(before + 1));
        }
        finally
        {
            DalamudServices.Install(nameof(Plugin.TargetManager), previous);
            NativeMemory.Free(module);
        }
    }

    [Test]
    public void EntranceAndReselectionRetireSignsEvenWhenNoRunHasStarted()
    {
        using var p = new Practice();
        var game = p.Game;
        var duty = new FruControlDuty(game, developmentEntry: true);
        duty.Enter(r => Assert.That(r.Succeeded, Is.True, r.Message));
        p.Frames(10);
        Assert.That(game.Player, Is.Null);
        var local = p.Client.BattleCharas.Player;
        var boss = game.World.Children.OfType<SimEnemy>().Single(e => e.Targetable);
        var oldId = boss.GameObjectId.Id;
        Assert.That(p.Client.Waymarks.Visible.Count, Is.EqualTo(8));
        Assert.That(game.TryToggleSign(Sign.Ignore2, local.GameObjectId.Id), Is.True);
        Assert.That(game.TryToggleSign(Sign.Square, oldId), Is.True);
        var point = new Waymark(WaymarkSlot.A, new(-3, 0, 4));
        Assert.That(game.TryEditWaymarks(null, [point]), Is.True);
        duty.Start(nameof(FruEncounterScenario) + ".P4", 12, r => Assert.That(r.Succeeded, Is.True, r.Message));
        p.Frames(10);
        var signs = p.Client.Timeline.Rows.Where(r => r["id"] == "0x1F6").ToArray();
        Assert.That(signs.TakeLast(2).All(r => r["target"] == ""), Is.True);
        // P4 now stages its own boss immediately. Packet spawns can reuse the
        // entrance slot. The previous life and its sign must both be gone.
        Assert.That(boss.IsActive, Is.False);
        var replacement = game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.Targetable);
        Assert.That(replacement.BNpcBaseId, Is.Not.EqualTo(boss.BNpcBaseId));
        Assert.That(game.World.Party.HasMark(Sign.Square, replacement), Is.False);
        Assert.That(game.SignTarget(oldId), Is.SameAs(replacement.GameObjectId.Id == oldId ? replacement : null));
        Assert.That(game.TryToggleSign(Sign.Square, replacement.GameObjectId.Id), Is.True);
        Assert.That(game.World.Party.HasMark(Sign.Square, replacement), Is.True);
        Assert.That(p.Client.Waymarks.Visible.Keys, Is.EquivalentTo(new[] { point.Slot }));
        Assert.That(game.TryToggleSign(Sign.Circle, local.GameObjectId.Id), Is.True);
        Assert.That(game.ReturnToLocalOpening(), Is.True);
        Assert.That(p.Client.Timeline.Rows.Last(r => r["id"] == "0x1F6")["target"], Is.Empty);
        Assert.That(game.TryToggleSign(Sign.Circle, local.GameObjectId.Id), Is.True);
        game.Reset();
        p.Frames(2);
        Assert.That(p.Client.Timeline.Rows.Last(r => r["id"] == "0x1F6")["target"], Is.Empty);
        Assert.That(p.Client.Waymarks.Visible.Keys, Is.EquivalentTo(new[] { point.Slot }));
    }

    [Test]
    public void SingleSlotMoveClearAndExplicitEmptyLayoutSurviveLaunchAndRetryOnlyWithinThisStay()
    {
        using var p = new Practice();
        var game = p.Game;
        var native = p.Client.Waymarks;
        var a = new Waymark(WaymarkSlot.A, new(1.5f, .25f, -2));
        Assert.That(game.TryEditWaymarks(a.Slot, [a]), Is.False);
        Assert.That(native.Placements, Is.Zero);
        p.Prepare();
        var original = native.Visible.ToDictionary();
        Assert.That(original.Count, Is.EqualTo(8));
        Assert.That(game.TryEditWaymarks(a.Slot, [a]), Is.True);
        Assert.That(native.Visible[a.Slot], Is.EqualTo(game.World.ScenarioOrigin + a.Offset));
        foreach (var (slot, position) in original.Where(kv => kv.Key != a.Slot))
            Assert.That(native.Visible[slot], Is.EqualTo(position));
        Assert.That(game.TryEditWaymarks(WaymarkSlot.B, []), Is.True);
        Assert.That(native.Visible.Count, Is.EqualTo(7));
        Assert.That(native.Visible.ContainsKey(WaymarkSlot.B), Is.False);
        var placed = native.Placements;
        Assert.That(game.BeginCountdown(reason => Assert.That(reason, Is.Null)), Is.True);
        p.Frames(305);
        Assert.That(game.ActiveScenario, Is.Not.Null);
        Assert.That(native.Placements, Is.EqualTo(placed));
        Assert.That(game.ReturnToLocalOpening(), Is.True);
        Assert.That(native.Visible.Count, Is.EqualTo(7));
        Assert.That(game.TryEditWaymarks(null, []), Is.True);
        Assert.That(game.BeginCountdown(reason => Assert.That(reason, Is.Null)), Is.True);
        p.Frames(305);
        Assert.That(native.Visible, Is.Empty);
        game.Leave();
        p.Frames(2);
        Assert.That(native.Clears, Is.EqualTo(1));
        Assert.That(game.TryEditWaymarks(null, [a]), Is.False);
        p.Prepare();
        Assert.That(native.Visible, Is.EquivalentTo(original));
    }

    [Test]
    public unsafe void PresetUsesActiveSlotsAndWorldMillimetresAndRespectsNativeRefusal()
    {
        using var p = new Practice();
        p.Prepare();
        var game = p.Game;
        var native = p.Client.Waymarks;
        var preset = new MarkerPresetPlacement();
        preset.Active[7] = true;
        preset.X[7] = 91234;
        preset.Y[7] = -1250;
        preset.Z[7] = 102456;
        preset.X[1] = 5000;
        var points = PracticeMarkerInput.ReadPreset(game.World.Coordinates, &preset);
        Assert.That(points, Has.Length.EqualTo(1));
        var before = native.Placements;
        for (byte result = 1; result <= 5; result++)
            Assert.That(PracticeMarkerInput.Confirm(game, result, null, points), Is.EqualTo(result));
        Assert.That(native.Placements, Is.EqualTo(before));
        Assert.That(PracticeMarkerInput.Confirm(game, 0, null, points), Is.Zero);
        Assert.That(native.Visible.Keys, Is.EquivalentTo(new[] { WaymarkSlot.Four }));
        Assert.That(Vector3.Distance(native.Visible[WaymarkSlot.Four], new(91.234f, -1.25f, 102.456f)), Is.LessThan(.0005f));
        game.Leave();
        p.Frames(2);
        Assert.That(native.Clears, Is.EqualTo(1));
        Assert.That(native.Visible, Is.Empty);
    }

    [Test]
    public void ManualRepeatConfirmsTheSameLayoutButCannotClaimAFailedPlacement()
    {
        using var p = new Practice();
        p.Prepare();
        var field = p.Client.Waymarks;
        var marks = p.Game.World.Waymarks;
        var copy = marks.Current.ToArray();
        var count = field.Placements;
        field.Available = false;
        Assert.That(p.Game.TryEditWaymarks(null, copy), Is.False);
        Assert.That(marks.Edited, Is.False);
        field.Available = true;
        Assert.That(p.Game.TryEditWaymarks(null, copy), Is.True);
        Assert.That(field.Placements, Is.EqualTo(count + 1));
        Assert.That(marks.Edited, Is.True);
        Assert.That(p.Game.TryEditWaymarks(null, []), Is.True);
        Assert.That(p.Game.TryEditWaymarks(null, []), Is.True);
        Assert.That(field.Placements, Is.EqualTo(count + 3));
        Assert.That(field.Visible, Is.Empty);
    }

    [Test]
    public void InvalidAndFailedEditsNeverMutateOtherSlotsOrCommitHiddenState()
    {
        using var p = new Practice();
        p.Prepare();
        var game = p.Game;
        var field = p.Client.Waymarks;
        var old = field.Visible.ToDictionary();
        var a = new Waymark(WaymarkSlot.A, new(4, 0, -6));
        Assert.That(game.TryEditWaymarks(WaymarkSlot.B, [a]), Is.False);
        Assert.That(game.TryEditWaymarks((WaymarkSlot)8, []), Is.False);
        Assert.That(game.TryEditWaymarks(null, [a, a]), Is.False);
        Assert.That(game.TryEditWaymarks(null, [null!]), Is.False);
        Assert.That(game.TryEditWaymarks(a.Slot, [null!]), Is.False);
        Assert.That(game.TryEditWaymarks(null, [new((WaymarkSlot)(-1), default)]), Is.False);
        foreach (var invalid in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, float.MaxValue })
            Assert.That(game.TryEditWaymarks(null, [new(a.Slot, new(1, invalid, 3))]), Is.False);
        p.Client.Zone.DelayLoad = true;
        Assert.That(game.TryEditWaymarks(null, []), Is.False);
        p.Client.Zone.DelayLoad = false;
        field.Available = false;
        Assert.That(game.TryEditWaymarks(null, [a]), Is.False);
        Assert.That(game.World.Waymarks.Edited, Is.False);
        Assert.That(field.Visible, Is.EquivalentTo(old));
        field.Available = true;
        Assert.That(game.TryEditWaymarks(WaymarkSlot.B, []), Is.True);
        Assert.That(field.Visible[a.Slot], Is.EqualTo(old[a.Slot]));
    }

    [Test]
    public void ManualAndAutomaticSignsShareOneOwnerWithoutChangingMechanicLockons()
    {
        using var p = new Practice();
        var game = p.Game;
        Assert.That(game.TryToggleSign(Sign.Attack1, 1), Is.False);
        p.Prepare();
        var player = game.Player!;
        var other = game.World.Party.AllMembers().First(m => m != player);
        var actor = player.GameObjectId.Id;
        var ally = other.GameObjectId.Id;
        Assert.That(game.TryToggleSign((Sign)17, ally), Is.False);
        Assert.That(game.TryToggleSign(Sign.Square, 0xE0000000), Is.False);
        Assert.That(game.TryToggleSign(Sign.Square, ulong.MaxValue), Is.False);
        var before = p.Client.Timeline.Rows.Count;
        Assert.That(game.TryToggleSign(Sign.Attack8, actor), Is.True);
        Assert.That(game.TryToggleSign(Sign.Attack8, actor), Is.True);
        Assert.That(game.TryToggleSign(Sign.Ignore1, ally), Is.True);
        Assert.That(game.TryToggleSign(Sign.Bind2, ally), Is.True);
        Assert.That(game.TryToggleSign(Sign.Bind2, actor), Is.True);
        game.World.Party.Mark(Sign.Circle, other);
        Assert.That(game.TryToggleSign(Sign.Circle, ally), Is.True);
        var rows = p.Client.Timeline.Rows.Skip(before).ToArray();
        Assert.That(rows.All(row => row["kind"] == "ac_target" && row["id"] == "0x1F6"), Is.True);
        Assert.That(rows.Select(row => row["target"]), Is.EqualTo(new[]
        {
            player.EntityId.ToString("X8"), "", other.EntityId.ToString("X8"), "", other.EntityId.ToString("X8"),
            player.EntityId.ToString("X8"), other.EntityId.ToString("X8"), ""
        }));
        Assert.That(rows.Select(row => row["p"].Split(',')[0]), Is.EqualTo(new[]
            { "0x10", "0x10", "0x8", "0x8", "0x6", "0x6", "0xB", "0xB" }));
        game.Leave();
        p.Frames(2);
        Assert.That(game.TryToggleSign(Sign.Ignore2, actor), Is.False);
    }

    [Test]
    public void DisablingAutomaticMarksClearsOnlyOwnedSignsAndKeepsAssignmentAndWaymarks()
    {
        using var p = new Practice();
        p.Prepare();
        var game = p.Game;
        var party = game.World.Party;
        var bots = party.AllMembers().OfType<SimPartyNpc>().Take(2).ToArray();
        var player = game.Player!;
        var field = p.Client.Waymarks.Visible.ToDictionary();
        var adapter = new GameRuntimeControlAdapter(game, new DutyRegistry());
        void Set(bool enabled)
        {
            ControlOutcome? result = null;
            adapter.Begin(new() { action = "setAutomaticMarks", enabled = enabled }, value => result = value);
            Assert.That(result?.Succeeded, Is.True, result?.Message);
            Assert.That(Plugin.Config.AutomaticMarks, Is.EqualTo(enabled));
        }

        Assert.That(Plugin.Config.AutomaticMarks, Is.True);
        Assert.That(game.TryToggleSign(Sign.Square, player.GameObjectId.Id), Is.True);
        party.Mark(Sign.Attack1, bots[0]);
        Assert.That(party.TryMarkUnassigned(Sign.Attack2, bots[1], new object()), Is.True);
        Assert.That(party.HasMark(Sign.Attack1, bots[0]), Is.True);
        int assignments = 0;
        new AiManager(game.World).Automarker(.1f, () =>
        {
            ++assignments;
            return new() { [player.Role] = Sign.Attack7 };
        });
        Set(false);
        Assert.That(party.HasMark(Sign.Attack1, bots[0]), Is.False);
        Assert.That(party.HasMark(Sign.Attack2, bots[1]), Is.False);
        var count = p.Client.Timeline.Rows.Count;
        game.Events.Tick(.2f);
        party.Mark(Sign.Circle, player);
        Assert.That(party.TryMarkUnassigned(Sign.Attack2, bots[1], new object()), Is.False);
        Assert.That(assignments, Is.EqualTo(1));
        Assert.That(p.Client.Timeline.Rows.Skip(count).Any(r => r["id"] == "0x1F6"), Is.False);
        Assert.That(party.HasMark(Sign.Square, player), Is.True);
        Assert.That(game.TryToggleSign(Sign.Triangle, bots[0].GameObjectId.Id), Is.True);
        Set(true);
        Assert.That(party.TryMarkUnassigned(Sign.Attack2, bots[1], new object()), Is.True);
        Assert.That(party.HasMark(Sign.Triangle, bots[0]), Is.True);
        Assert.That(p.Client.Waymarks.Visible, Is.EquivalentTo(field));
    }

    [Test]
    public void ScheduledAutomaticAssignmentReplacesManualSignsAndUsesTheSameToggleState()
    {
        using var p = new Practice();
        p.Prepare();
        var game = p.Game;
        var player = game.Player!;
        Assert.That(game.TryToggleSign(Sign.Ignore1, player.GameObjectId.Id), Is.True);
        var before = p.Client.Timeline.Rows.Count;
        new AiManager(game.World).Automarker(.1f, () => new() { [player.Role] = Sign.Attack7 });
        game.Events.Tick(.2f);
        var changes = p.Client.Timeline.Rows.Skip(before).Where(r => r["id"] == "0x1F6").ToArray();
        Assert.That(changes.Count(r => r["target"] != ""), Is.EqualTo(1));
        Assert.That(changes.Last()["p"], Is.EqualTo(SimTimeline.Params((uint)Sign.Attack7, player.EntityId)));
        Assert.That(game.TryToggleSign(Sign.Attack7, player.GameObjectId.Id), Is.True);
        Assert.That(p.Client.Timeline.Rows.Last(r => r["id"] == "0x1F6")["target"], Is.Empty);
    }

    [Test]
    public void TargetableTrainingDummyIsSignableButAnOldTargetCannotBeReused()
    {
        using var p = new Practice();
        var game = p.Game;
        var duty = new TrainingControlDuty(game);
        duty.Enter(r => Assert.That(r.Succeeded, Is.True, r.Message));
        p.Frames(3);
        duty.Start("dummies1", 7, r => Assert.That(r.Succeeded, Is.True, r.Message));
        p.Frames(60);
        var enemy = game.World.Children.OfType<SimEnemy>().Single(e => e.Targetable);
        var target = enemy.GameObjectId.Id;
        Assert.That(game.TryToggleSign(Sign.Triangle, target), Is.True);
        enemy.SetTargetable(false);
        Assert.That(game.TryToggleSign(Sign.Square, target), Is.False);
        enemy.Despawn();
        p.Frames(2);
        Assert.That(game.TryToggleSign(Sign.Triangle, target), Is.False);
        var signs = p.Client.Timeline.Rows.Where(row => row["id"] == "0x1F6").ToArray();
        Assert.That(signs.Last()["target"], Is.Empty);
    }
}
