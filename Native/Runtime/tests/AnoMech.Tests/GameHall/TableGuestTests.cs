using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.SimObjects;
using AnoMech.Core.Game.Party;
using Starlit;
using Starlit.Online;
using Starlit.Practice;
using Starlit.Stage;
using Starlit.World;

namespace AnoMech.Tests;

public sealed class TableGuestTests
{
    [Test]
    public void GuestCanReadyWhileTheSeatedHostsChairPoseIsUnavailable()
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Game), game);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        using var visit = new Visit(game);
        var host = Guid.NewGuid();
        var peer = Guid.NewGuid();
        var match = new Match(host, "甲", true, _ => 0);
        Assert.That(match.Join(peer, "乙") && match.Apply(host, new("ready")), Is.True);
        var avatar = new TableAvatar(PartyAppearanceTests.Look(31, 55), true, 0, 0, 0, default, 0);
        Assert.That(match.Apply(host, new("avatar", Avatar: avatar)), Is.True);
        var view = match.View(peer);
        var room = new TableLayout(view).Room;
        visit.SyncGuests(view, () => { });
        visit.Enter(room, 123);
        for (var i = 0; i < 90; i++) { fake.Frame(.02f, game.Tick); visit.Tick(.02f); }
        Assert.That(visit.Phase, Is.EqualTo(VisitPhase.Present), visit.Message);
        Assert.That(visit.Guest(Round.Left), Is.TypeOf<SimNetworkPuppet>());
        var hostActor = new GuestActor();
        hostActor.Bind(visit.Guest(Round.Left), room.Left);
        var original = Plugin.ObjectTable;
        try
        {
            // The packet actor exists but the object table cannot resolve its draw object yet.
            DalamudServices.Install(nameof(Plugin.ObjectTable),
                System.Reflection.DispatchProxy.Create<Dalamud.Plugin.Services.IObjectTable, DalamudServices.NullService>());
            Assert.That(hostActor.Tick(view.Players[Round.Left], 1000), Is.True);
            Assert.That(hostActor.Tick(view.Players[Round.Left], 1016), Is.True);
            Assert.That(match.CanStart, Is.False);
            visit.SeatPlayer();
            Assert.That(match.Apply(peer, new("ready")) && match.CanStart, Is.True);
            Assert.That(match.Apply(host, new("start")), Is.True);
            Assert.That(match.View(peer).Game, Is.Not.Null);
        }
        finally
        {
            hostActor.Release();
            DalamudServices.Install(nameof(Plugin.ObjectTable), original);
        }
    }

    [Test, Category("InstalledClientIntegration")]
    public void InstalledClientProvidesTableEffectsAndAllMusicRows()
    {
        var path = Environment.GetEnvironmentVariable("MONIQI_INSTALLED_CN_SQPACK");
        if (!Directory.Exists(path)) Assert.Ignore("Set MONIQI_INSTALLED_CN_SQPACK to check table sound resources.");
        using var data = new Lumina.GameData(path!, new Lumina.LuminaOptions
        { DefaultExcelLanguage = Lumina.Data.Language.ChineseSimplified });
        Assert.That(data.FileExists("sound/system/se_ui.scd"), Is.True);
        var rows = data.GetExcelSheet<Lumina.Excel.Sheets.BGM>()!;
        foreach (var track in new[] { TableTrack.Match, TableTrack.Win, TableTrack.Loss })
        {
            var file = rows.GetRow((ushort)track).File.ToString();
            Assert.That(file.Length > 0 && data.FileExists(file), Is.True, track.ToString());
        }
    }

    [Test]
    public void TheRoomShowsAMovingGuestAndOneGestureWithoutMovingTheSeatedHost()
    {
        var fake = FakeGame.Install();
        using var game = new Game();
        DalamudServices.Install(nameof(Plugin.Game), game);
        DalamudServices.Install(nameof(Plugin.Config), new Configuration());
        DalamudServices.Install(nameof(Plugin.Log), TraceLog.Create(() => game.Events.Elapsed));
        using var visit = new Visit(game);
        var host = Guid.NewGuid(); var guest = Guid.NewGuid();
        var match = new Match(host, "甲", true);
        var room = new TableLayout(match.View(host)).Room;
        visit.Enter(room, 123);
        void Frames(int count)
        {
            for (int i = 0; i < count; i++) { fake.Frame(.02f, game.Tick); visit.Tick(.02f); }
        }
        Frames(90);
        Assert.That(visit.Phase, Is.EqualTo(VisitPhase.Present), visit.Message);
        Assert.That(visit.Guest(Round.Right), Is.Null);
        visit.SeatPlayer(); Frames(2);
        var me = visit.LocalPlayerPosition;
        int changes = 0;
        void Update() { visit.SyncGuests(match.View(host), () => ++changes); Frames(6); }
        var look = PartyAppearanceTests.Look(31, 55);
        var avatar = new TableAvatar(look, false, 2.1f, 1, .8f, new(0, 0, 69, 5), 1);
        Assert.That(match.Join(guest, "乙") && match.Apply(guest, new("avatar", Avatar: avatar)), Is.True);
        Update();
        var puppet = (SimNetworkPuppet)visit.Guest(Round.Right)!;
        Assert.That(fake.BattleCharas.Outfits[puppet.EntityId].Appearance, Is.EqualTo(look));
        var actor = new GuestActor(); actor.Bind(puppet, room.Right);
        actor.Accept(avatar, 1000);
        var player = match.View(host).Players[Round.Right];
        Assert.That(actor.Tick(player, 1050), Is.True);
        actor.Accept(avatar, 1100); actor.Tick(player, 1110);
        Assert.That(fake.BattleCharas.ShownEmotes.Count(e => e.State.Gesture == 5 && e.Actor == puppet.EntityId), Is.EqualTo(1));
        Assert.That(match.Apply(guest, new("avatar", Avatar: avatar.Held() with { X = 2.6f })), Is.True);
        Update(); actor.Tick(match.View(host).Players[Round.Right], 1150);
        Assert.That(puppet.Position.X, Is.EqualTo(2.6f).Within(.001f));
        Assert.That(visit.Guest(Round.Right), Is.SameAs(puppet));
        Assert.That(changes, Is.EqualTo(1));
        actor.Release(); match.Release(guest); Update();
        Assert.That(visit.Guest(Round.Right), Is.Null);
        Assert.That(changes, Is.EqualTo(2));
        Assert.That(visit.LocalPlayerPosition, Is.EqualTo(me));
        visit.Leave(); Frames(5);
        Assert.That(visit.Owns, Is.False);
    }

    [Test]
    public void EachPhysicalChairIsTheSameFromAllThreePrivateViews()
    {
        Guid[] ids = [Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()];
        var match = new Match(ids[0], "甲", false);
        Assert.That(match.Join(ids[1], "乙") && match.Join(ids[2], "丙"), Is.True);
        var views = ids.Select(match.View).ToArray();
        var layouts = views.Select(view => new TableLayout(view)).ToArray();
        Assert.That(views.Select(v => v.MyChair), Is.EqualTo(new[] { 0, 1, 2 }));
        for (int i = 0; i < 3; ++i)
        {
            var layout = layouts[i];
            var room = layout.Room;
            Assert.That(Vector3.Distance(room.Player.Position, room.Left.Position), Is.GreaterThan(2.5f));
            Assert.That(Vector3.Distance(room.Player.Position, room.Right.Position), Is.GreaterThan(2.5f));
            Assert.That(Vector3.Distance(room.Left.Position, layouts[(i+2)%3].Room.Player.Position), Is.LessThan(.0001f));
            Assert.That(Vector3.Distance(room.Right.Position, layouts[(i+1)%3].Room.Player.Position), Is.LessThan(.0001f));
            var direction = new Vector3(MathF.Sin(room.Player.Yaw), 0, MathF.Cos(room.Player.Yaw));
            Assert.That(Vector3.Dot(direction, room.Player.Position), Is.LessThan(-1.6f));
            Assert.That(Vector3.Dot(layout.Rotate(CardRoomDesign.HandCenter), room.Player.Position), Is.GreaterThan(1.6f));
            var chair = CardRoomDesign.Furnishings.Single(f => f.Key == "chair.right");
            Assert.That(Vector3.Distance(layout.WorldPose(chair.Key, chair.Pose).Position, room.Right.Position), Is.LessThan(.0001f));
            var back = CardRoomDesign.Furnishings.Single(f => f.Key == "backdrop");
            Assert.That(layout.WorldPose(back.Key, back.Pose), Is.EqualTo(back.Pose));
            var face = CardRoomDesign.HandFace(3, 12, true, false);
            var board = face.Board("hand.1", 0);
            var pose = layout.WorldPose(board.Key, board.Pose);
            var center = pose.Position + Vector3.Transform(Vector3.UnitY, pose.Rotation) * (face.Height / 2);
            Assert.That(Vector3.Distance(center, layout.Rotate(face.Center)), Is.LessThan(.0001f));
        }
        Assert.That(new TableLayout(null).Room, Is.EqualTo(CardRoomDesign.Room));
    }

    [Test]
    public void LateArrivalAndBotTakeoverReuseOnlyTheRightLook()
    {
        var host = Guid.NewGuid(); var guest = Guid.NewGuid();
        var match = new Match(host, "甲", true, _ => 0);
        Assert.That(Visit.Slot(null, Round.Right), Is.TypeOf<BotSlot>());
        Assert.That(Visit.Slot(match.View(host), Round.Right), Is.Null);
        Assert.That(match.Join(guest, "乙"), Is.True);
        var look = PartyAppearanceTests.Look(31, 60);
        var avatar = new TableAvatar(look, false, 2, 3, -1, new(0, 0, 5, 8), 1);
        Assert.That(match.Apply(guest, new("avatar", Avatar: avatar)), Is.True);
        var seat = (PuppetSlot)Visit.Slot(match.View(host), Round.Right)!;
        Assert.That(seat.Preset.Appearance, Is.EqualTo(look));
        Assert.That(seat.Preset.ClassJob, Is.EqualTo(31));
        Assert.That(seat.Preset.Name, Is.EqualTo("乙"));
        match.ForgetGestures();
        Assert.That(match.View(host).Players[1].Avatar, Is.EqualTo(avatar.Held()));
        Assert.That(match.Apply(guest, new("avatar", Avatar: avatar)), Is.False);
        Assert.That(match.Apply(guest, new("avatar", Avatar: avatar.Held() with { Sitting = true })), Is.True);
        Assert.That(Visit.Slot(match.View(host), Round.Right), Is.EqualTo(seat));
        Assert.That(match.Apply(guest, new("ready")) && match.Apply(host, new("ready")) && match.Apply(host, new("start")), Is.True);
        var board = match.View(host).Game!;
        Assert.That(Visit.Slot(match.View(host), Round.Left), Is.TypeOf<BotSlot>());
        Assert.That(match.Release(guest), Is.True);
        Assert.That(match.View(host).Players[1].Avatar, Is.Null);
        Assert.That(Visit.Slot(match.View(host), Round.Right), Is.TypeOf<BotSlot>());
        Assert.That(match.View(host).Game!.Hand, Is.EqualTo(board.Hand));
        Assert.That(match.View(host).Game!.Revision, Is.EqualTo(board.Revision));
    }

    [Test]
    public void BadAvatarDoesNotReplaceTheLastAcceptedSeatOrReadyAnyone()
    {
        var host = Guid.NewGuid(); var guest = Guid.NewGuid();
        var match = new Match(host, "甲", true);
        match.Join(guest, "乙");
        var avatar = new TableAvatar(PartyAppearanceTests.Look(25, 60), true, 0, 0, 0);
        Assert.That(match.Apply(guest, new("avatar", Avatar: avatar)), Is.True);
        foreach (var bad in new[] { avatar with { X = float.NaN }, avatar with { Z = 20 }, avatar with { Yaw = float.PositiveInfinity },
                     avatar with { Look = PartyAppearanceTests.Look(25, 101) }, avatar with { Motion = new(4, 0, 0, 0) } })
            Assert.That(match.Apply(guest, new("avatar", Avatar: bad)), Is.False);
        Assert.That(match.View(host).Players[Round.Right].Avatar, Is.EqualTo(avatar));
        Assert.That(match.View(host).Players[Round.Right].Ready, Is.False);
        Assert.That(match.View(host).Players[Round.Left].Avatar, Is.Null);
        Assert.That(match.CanStart, Is.False);
    }

    [Test]
    public void DaylightReleasesOnlyTheOwnedSceneAndMusicCoversEntryAndLobby()
    {
        Assert.That(TableDaylight.CanRestore(10, 10, TableDaylight.Noon), Is.True);
        Assert.That(TableDaylight.CanRestore(10, 11, TableDaylight.Noon), Is.False);
        Assert.That(TableDaylight.CanRestore(10, 10, 13000), Is.False);
        Assert.That(TableDaylight.CanRestore(0, 0, TableDaylight.Noon), Is.False);
        var sound = new TableSoundTiming();
        var table = new TableSession(_ => 0, 0);
        table.Input(new(Op.Enter));
        Assert.That(sound.Advance(table, out _), Is.EqualTo(TableTrack.None));
        table.Arrived(true);
        Assert.That(sound.Advance(table, out _), Is.EqualTo(TableTrack.Match));
        table.TakeNetworkSeat(true);
        Assert.That(sound.Advance(table, out _), Is.EqualTo(TableTrack.Match));
        table.RequestReturn();
        Assert.That(sound.Advance(table, out _), Is.EqualTo(TableTrack.None));
    }
}
