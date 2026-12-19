using System.Numerics;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Multiplayer;

namespace AnoMech.Tests;

public sealed class PracticeMarkerRoomTests
{
    [Test]
    public void OneHostOrdersConcurrentFieldEditsAndRemapsSignsAcrossPullAndReset()
    {
        using var scope = new TestClient.RoomScope();
        var host = new PlayerSeat(PartyRole.MeleeDpsA, false);
        var guest = new PlayerSeat(PartyRole.ShieldHealer, false);
        var room = new MultiplayerRun(633, host, [guest], TestRelay.Perfect, TestRelay.Perfect, manualPulls: true);
        var h = room.Host;
        var p = room.Peers.Single();
        var entry = ProjectRoomDuty.All.Single(e => e.Id == "dragonsong.p3");
        foreach (var c in new[] { h, p })
            c.Multiplayer.PrepareCombatJob = (job, ready) => { c.Fake.BattleCharas.Player.ClassJob = job; ready(null); };
        room.Lobby(host, [guest]);
        h.Do(() => h.Multiplayer.SelectRoomJob(30));
        p.Do(() => p.Multiplayer.SelectRoomJob(28));
        room.RunUntil(() => h.Multiplayer.Session.JobOf(p.PeerId) == 28, 5, "seat job");
        h.Do(() => h.Multiplayer.SelectRoomScenario(entry.Id));
        room.RunUntil(() => p.Multiplayer.Session.ScenarioIndex == entry.WireId && p.Multiplayer.OwnAiConfirmed, 5, "duty");
        h.Do(() => h.Multiplayer.StartScenario(new ScenarioSelection(h.Multiplayer.RoomChoice(entry), 0, 0, 633, null)));
        room.RunUntil(() => h.Game.Opening?.Ready == true && p.Game.Opening != null, 12, "party seated");
        Assert.That(room.Failure, Is.Null);
        var pull = h.Multiplayer.Session.PullId;
        Assert.That(h.Fake.Waymarks.Visible.Count, Is.EqualTo(8));
        Assert.That(p.Fake.Waymarks.Visible, Is.EquivalentTo(h.Fake.Waymarks.Visible));
        h.Do(() => Assert.That(h.Game.TryEditWaymarks(null, []), Is.True));
        room.RunUntil(() => p.Fake.Waymarks.Visible.Count == 0, 3, "clear defaults before placing two slots");
        var a = new Waymark(WaymarkSlot.A, new(5, .25f, -8));
        var b = new Waymark(WaymarkSlot.Four, new(-6, 0, 7));
        p.Do(() => Assert.That(p.Game.TryEditWaymarks(a.Slot, [a]), Is.True));
        Assert.That(p.Fake.Waymarks.Visible, Is.Empty);
        h.Do(() => Assert.That(h.Game.TryEditWaymarks(b.Slot, [b]), Is.True));
        room.RunUntil(() => p.Fake.Waymarks.Visible.Count == 2, 3, "merged field");
        Assert.That(h.Fake.Waymarks.Visible, Is.EquivalentTo(p.Fake.Waymarks.Visible));
        Assert.That(h.Fake.Waymarks.Visible[a.Slot], Is.EqualTo(h.Game.World.ScenarioOrigin + a.Offset));
        Assert.That(p.Fake.Waymarks.Visible[b.Slot], Is.EqualTo(p.Game.World.ScenarioOrigin + b.Offset));

        static string[] Targets(TestClient c, Sign sign) => c.Fake.Timeline.Rows
            .Where(r => r["id"] == "0x1F6" && r["kind"] == "ac_target" && r["p"].StartsWith($"0x{(int)sign:X},"))
            .Select(r => r["target"]).ToArray();
        var local = p.Game.Player!;
        var remote = h.Game.World.Party.Get(guest.Role)!;
        Assert.That(remote.EntityId, Is.Not.EqualTo(local.EntityId));
        p.Do(() => Assert.That(p.Game.TryToggleSign(Sign.Ignore1, local.GameObjectId.Id), Is.True));
        Assert.That(Targets(p, Sign.Ignore1), Is.Empty);
        room.RunUntil(() => Targets(p, Sign.Ignore1).Length > 0, 3, "pre-pull sign");
        Assert.That(Targets(h, Sign.Ignore1), Is.EqualTo(new[] { remote.EntityId.ToString("X8") }));
        Assert.That(Targets(p, Sign.Ignore1), Is.EqualTo(new[] { local.EntityId.ToString("X8") }));
        Assert.That(h.Fake.Timeline.Rows.Last(row => row["id"] == "0x1F6")["p"],
            Is.EqualTo(SimTimeline.Params((uint)Sign.Ignore1, remote.EntityId)));
        Assert.That(p.Fake.Timeline.Rows.Last(row => row["id"] == "0x1F6")["p"],
            Is.EqualTo(SimTimeline.Params((uint)Sign.Ignore1, p.Fake.BattleCharas.Player.EntityId)));
        h.Do(() => Assert.That(h.Game.TryToggleSign(Sign.Ignore1, remote.GameObjectId.Id), Is.True));
        room.RunUntil(() => Targets(p, Sign.Ignore1).Length >= 2, 3, "pre-pull clear");
        Assert.That(Targets(p, Sign.Ignore1).Last(), Is.Empty);

        h.Do(() => Assert.That(h.Multiplayer.BeginCountdown(), Is.True));
        room.RunUntil(() => h.Game.ActiveScenario != null && p.Game.ActiveScenario != null, 20, "pull");
        Assert.That(h.Fake.Waymarks.Visible, Is.EquivalentTo(p.Fake.Waymarks.Visible));
        Assert.That(p.Fake.Waymarks.Visible.Count, Is.EqualTo(2));
        foreach (var c in new[] { h, p })
            c.Do(() => Assert.That(c.Game.TryEditWaymarks(null, []), Is.False));
        p.Do(() => Assert.That(p.Game.TryToggleSign(Sign.Attack6, p.Game.World.Party.Get(host.Role)!.GameObjectId.Id), Is.True));
        room.RunUntil(() => Targets(p, Sign.Attack6).Length > 0, 3, "in-pull sign");
        Assert.That(Targets(p, Sign.Attack6), Is.EqualTo(new[] { p.Game.World.Party.Get(host.Role)!.EntityId.ToString("X8") }));
        Assert.That(Targets(h, Sign.Attack6), Is.EqualTo(new[] { h.Game.Player!.EntityId.ToString("X8") }));
        // Queue a peer command but let the host change pulls before it arrives.
        p.Do(() => Assert.That(p.Game.TryToggleSign(Sign.Triangle, local.GameObjectId.Id), Is.True));
        h.Do(() => Assert.That(h.Multiplayer.ReturnToRoomOpening(), Is.True));
        room.RunUntil(() => h.Game.Opening?.Ready == true && p.Game.Opening != null && p.Multiplayer.Session.PullId != pull, 12, "retry");
        Assert.That(h.Fake.Waymarks.Visible, Is.EquivalentTo(p.Fake.Waymarks.Visible));
        Assert.That(p.Fake.Waymarks.Visible.Count, Is.EqualTo(2));
        Assert.That(Targets(p, Sign.Attack6).Last(), Is.Empty);
        Assert.That(Targets(h, Sign.Triangle).All(string.IsNullOrEmpty), Is.True);
        Assert.That(Targets(p, Sign.Triangle).All(string.IsNullOrEmpty), Is.True);
        p.Do(() => Assert.That(p.Game.TryEditWaymarks(null, []), Is.True));
        room.RunUntil(() => p.Fake.Waymarks.Visible.Count == 0, 3, "clear all");
        Assert.That(h.Fake.Waymarks.Visible, Is.Empty);
        var before = Targets(p, Sign.Square).Length;
        p.Do(() => Assert.That(p.Game.TryToggleSign(Sign.Square, p.Game.Player!.GameObjectId.Id), Is.True));
        room.RunUntil(() => Targets(p, Sign.Square).Length > before, 3, "sign before stop");
        Assert.That(Targets(p, Sign.Square).Last(), Is.Not.Empty);
        h.Do(() => h.Game.Reset());
        room.RunUntil(() => !h.Multiplayer.IsRunning && !p.Multiplayer.IsRunning && p.Game.Opening == null, 5, "stop in preparation");
        Assert.That(Targets(h, Sign.Square).Last(), Is.Empty);
        Assert.That(Targets(p, Sign.Square).Last(), Is.Empty);
        Assert.That(p.Fake.Waymarks.Visible, Is.Empty);
        Assert.That(room.Relay.Rejected, Is.Empty);
        Assert.That(room.Failure, Is.Null);
    }

    [Test]
    public void WireRejectsNonFiniteAndOversizedLayoutsBeforeApplyingAnySlot()
    {
        Assert.That(RoomWaymark.Decode(null), Is.Null);
        Assert.That(RoomWaymark.Decode(new RoomWaymark[9]), Is.Null);
        foreach (var x in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, 4097 })
            Assert.That(RoomWaymark.Decode([new(WaymarkSlot.A, 1, 2, 3), new(WaymarkSlot.C, x, 0, 0)]), Is.Null);
        var layout = WaymarkPresets.Ring(13.63f);
        Assert.That(RoomWaymark.Decode(RoomWaymark.Encode(layout)), Is.EqualTo(layout));
    }
}
