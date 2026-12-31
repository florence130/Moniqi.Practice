using System.Numerics;
using System.Reflection;
using AnoMech.Control;
using AnoMech.Core.Game;
using AnoMech.Multiplayer;
using AnoMech.Scenarios.Dragonsong;
using AnoMech.Windows;
using Dalamud.Plugin.Services;
using Moniqi.Control.Protocol;

namespace AnoMech.Tests;

public sealed class ClientBridgeWindowTests
{
    [Test]
    public void EnteringP6OffersThePreviewOnceThenWaitsForTheManualCountdown()
    {
        using var scope = new TestClient.RoomScope();
        var fake = FakeGame.Install();
        using var game = new Game { ManualPulls = true };
        using var room = new MultiplayerManager();
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        DalamudServices.Install(nameof(Plugin.Config), new Configuration { DragonsongRealDamage = true });
        DalamudServices.Install(nameof(Plugin.Game), game);
        DalamudServices.Install(nameof(Plugin.Multiplayer), room);
        DalamudServices.Install(nameof(Plugin.ObjectTable), DispatchProxy.Create<IObjectTable, DalamudServices.NullService>());
        var duty = new DragonsongControlDuty(game, null);
        var registry = new DutyRegistry();
        registry.Register(duty);
        var controls = new GameRuntimeControlAdapter(game, registry);
        void Frames(int count)
        {
            for (var i = 0; i < count; i++) fake.Frame(.05f, delta => { game.Tick(delta); controls.Tick(); });
        }
        var entries = PracticeEntry.Available(duty.Describe());
        var phase = PracticeEntry.ForStage("dragonsong", "P6")!.Id;
        PracticeEntry? Confirm(string id) => ClientBridgeWindow.EntryToConfirm(game, PracticeEntry.Selected(entries, id));
        Assert.That(Confirm(phase), Is.Null);
        fake.Zone.DelayLoad = true;
        controls.Begin(new() { action = "enter", dutyId = "dragonsong", phaseId = phase },
            result => Assert.That(result.Succeeded, Is.True, result.Message));
        Frames(2);
        Assert.That(Confirm(phase), Is.Null);
        fake.Zone.DelayLoad = false;
        Frames(3);
        Assert.That(Confirm(""), Is.Null);
        Assert.That(Confirm("unknown"), Is.Null);
        var preview = Confirm(controls.EntryPreview("dragonsong"));
        Assert.That(preview?.Label, Is.EqualTo("P6 双龙"));
        var panel = new ClientBridgeWindow.PracticePanel(game, room, false, false, null);
        Assert.That(panel.Status(preview), Is.EqualTo("待确认起点"));
        Assert.That((panel with { Busy = true }).Status(preview), Is.EqualTo("处理中"));
        Assert.That(panel.Role, Is.EqualTo("单人"));
        Assert.That(game.CanPull, Is.False);
        // The fake inn has no native gear. Exercise seating and the manual pull through the duty.
        duty.Start(preview!.Id, 2026, result => Assert.That(result.Succeeded, Is.True, result.Message));
        Frames(320);
        Assert.That(Confirm(phase), Is.Null);
        Assert.That(game.CanPull, Is.True);
        Assert.That(panel.Status(null), Is.EqualTo("已就位"));
        Assert.That(game.ActiveScenario, Is.Null);
        Assert.That(game.World.Party.AllMembers().Count(), Is.EqualTo(8));
        Assert.That(game.BeginCountdown(error => Assert.That(error, Is.Null)), Is.True);
        Assert.That(panel.Status(null), Is.EqualTo("开场倒计时"));
        Assert.That(panel.Elapsed, Is.Null);
        Frames(298);
        Assert.That(game.ActiveScenario, Is.Null);
        Frames(5);
        Assert.That(game.ActiveScenario?.Phase, Is.SameAs(DragonsongZone.Dragons));
        Assert.That(panel.Status(null), Is.EqualTo("练习中"));
        Assert.That(panel.Elapsed, Is.EqualTo(game.Events.Elapsed));
        Assert.That(Confirm(phase), Is.Null);
        game.Leave();
        Frames(2);
        Assert.That(controls.EntryPreview("dragonsong"), Is.Empty);
        Assert.That(Confirm(phase), Is.Null);
    }

    [TestCase(270, "4:30"), TestCase(269.9, "4:30"), TestCase(60, "1:00")]
    [TestCase(9.05, "0:10"), TestCase(.01, "0:01"), TestCase(0, ""), TestCase(-1, "")]
    [TestCase(double.PositiveInfinity, ""), TestCase(double.NaN, "")]
    public void MedicineUsesCeilingUntilReady(double remaining, string expected) =>
        Assert.That(ClientBridgeWindow.CooldownLabel(remaining), Is.EqualTo(expected));

    [Test]
    public void ShrinkingTheGameBringsTheEntirePanelBackIntoView()
    {
        var result = ClientBridgeWindow.VisiblePosition(new(1212, 525), new(354, 350), Vector2.Zero, new(1230, 784));
        Assert.That(result, Is.EqualTo(new Vector2(876, 434)));
    }

    [Test]
    public void DetachedPanelKeepsItsMonitorAndUserPosition()
    {
        var position = new Vector2(-1020, 128);
        Assert.That(ClientBridgeWindow.VisiblePosition(position, new(354, 320), new(-1280, 24), new(1280, 696)), Is.EqualTo(position));
    }

    [Test]
    public void MinimizeDoesNotOverwritePlacementAndSmallWindowsKeepTheTitleReachable()
    {
        var position = new Vector2(200, 150);
        var size = new Vector2(354, 420);
        Assert.That(ClientBridgeWindow.VisiblePosition(position, size, Vector2.Zero, Vector2.Zero), Is.EqualTo(position));
        Assert.That(ClientBridgeWindow.VisiblePosition(position, size, new(20, 25), new(320, 350)), Is.EqualTo(new Vector2(20, 25)));
    }
}
