using System.Text.Json;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.SimObjects;
using AnoMech.Multiplayer;
using AnoMech.Network;
using static AnoMech.Tests.TestWire;
using static AnoMech.Scenarios.Dragonsong.DragonsongConstants;

namespace AnoMech.Tests;

public sealed class RoomOverlayTests
{
    [Test]
    public void AlertsAndMeterFollowGuestWithoutHostSubscription()
    {
        var duty = ProjectRoomDuty.All.Single(entry => entry.Id == "dragonsong.combat90");
        float? remaining = null;
        string? localId = null;
        string[]? feed = null;
        long? damage = null;
        byte[]? swordOrder = null, axeOrder = null;
        var run = MultiplayerRun.Play(typeof(RoomDragonsongCombatRun), 0, 2026,
            new PlayerSeat(PartyRole.MainTank, false), [new PlayerSeat(PartyRole.MeleeDpsA, false)], roomDuty: duty, immortal: true,
            configure: c => c.Multiplayer.PrepareCombatJob = (selected, ready) => { c.Fake.BattleCharas.Player.ClassJob = selected; ready(null); },
            inLobby: c => c.Multiplayer.SelectRoomJob(c.IsHost ? 19 : 22), inputs: [
                (8, 1, c => remaining = c.Multiplayer.PeerCountdownRemaining()),
                (21, 0, c => {
                    var world = c.Game.World;
                    var target = world.Party.Get(PartyRole.MeleeDpsA)!;
                    world.Raidboss.Marker(target, 0xFFAB);
                    world.Raidboss.Target(world.Children.OfType<SimEnemy>().First(e => e.IsActive && e.Proxy != null), target);
                    world.Raidboss.MapEffect(0x01020004, 0xAF);
                    world.Raidboss.Cast(world.Children.OfType<SimEnemy>().First(e => e.IsActive && e.Proxy != null), 0xABCD, "test", target, null, 3, 0);
                    world.SimEvents.Meter.Add(4, 22, false, false, 111, world.Events.Elapsed);
                    world.SimEvents.Meter.BeginPhase("next");
                    world.SimEvents.Meter.Add(4, 22, false, false, 222, world.Events.Elapsed);
                }),
                (22.5, 1, c => {
                    localId = c.Game.Player!.EntityId.ToString("X8");
                    c.Game.World.Raidboss.Request();
                    feed = c.Game.World.Raidboss.Read("test", 1)?.lines;
                    damage = c.Multiplayer.PeerMeter?.rows.SingleOrDefault(row => row.player)?.damage;
                    SimEnemy Knight(uint id) => c.Game.World.Children.OfType<SimEnemy>().Single(e => e.IsActive && e.BNpcBaseId == id);
                    swordOrder = c.Multiplayer.PeerEnmity(Knight(BNpcBaseId.SerAdelphel));
                    axeOrder = c.Multiplayer.PeerEnmity(Knight(BNpcBaseId.SerGrinnaux));
                }),
                (24, 0, c => c.Game.Reset())]);
        Assert.That(run.Failure, Is.Null);
        Assert.That(remaining, Is.InRange(.01f, 15f));
        Assert.That(damage, Is.GreaterThanOrEqualTo(333));
        Assert.That(swordOrder, Has.Length.EqualTo(8));
        Assert.That(swordOrder![0], Is.EqualTo((byte)PartyRole.OffTank));
        Assert.That(axeOrder![0], Is.EqualTo((byte)PartyRole.MainTank));
        Assert.That(feed, Is.Not.Null);
        Assert.That(feed!.Count(s => s.StartsWith("27|") && s.Contains($"|{localId}||||FFAB|")), Is.EqualTo(1), string.Join("\n",feed!));
        Assert.That(feed!.Any(s => s.StartsWith("20|") && s.Contains($"|ABCD|test|{localId}||")), Is.True);
        Assert.That(feed!.Any(s => s.StartsWith("M4|") && s.EndsWith($"|{localId}|")), Is.True);
        Assert.That(feed!.Count(s => s.StartsWith("M0|") && s.EndsWith("|01020004|AF|")), Is.EqualTo(1));
    }

    [Test]
    public void RoomLogRejectsOtherPullsAndReplaysAndNeverExportsPlayerNames()
    {
        FakeGame.Install();
        using var game = new Game();
        var log = game.World.Raidboss;
        var pull = Guid.NewGuid();
        var id = RelayWire.PeerId(RelayWire.NewSecret());
        log.RoomMode = SessionMode.Host;
        log.Marker(new SimPlayer(game.World.Coordinates, AnoMech.Core.Game.Geometry.ObstacleField.Empty), 0x1234);
        var batch = log.DrainRoom(pull, _ => PacketActor.Seat(PartyRole.MainTank))!;
        Assert.That(batch.Lines.Single(), Is.EqualTo("27||00000001||||1234|0|"));
        Assert.That(log.HasRoomEvents, Is.False);
        var wire = JsonSerializer.SerializeToUtf8Bytes<MpMessage>(new GamePacketsMessage([], batch));
        var received = ((GamePacketsMessage)Receive(wire, true, id)!).Events!;
        log.Clear();
        log.RoomMode = SessionMode.Peer;
        log.Request();
        log.ImportRoom(received, Guid.NewGuid(), _ => 42);
        Assert.That(log.Read("abc", 1), Is.Null);
        log.ImportRoom(received, pull, _ => 42);
        log.ImportRoom(received, pull, _ => 43);
        Assert.That(log.Read("abc", 1)!.lines.Single(), Does.Contain("|0000002A|"));
        log.ImportRoom(new(pull, 2, ["M0||not-a-number|03|"]), pull, _ => 44);
        Assert.That(log.Read("abc", 1)!.lines, Is.Empty);
        log.Clear();
        Assert.That(log.Read("next", 1)!.lines, Is.Empty);
    }

    [Test]
    public void OnlyMyBriefingIsVisibleUntilItExpires()
    {
        var box = new PeerBriefings();
        var id = Guid.NewGuid();
        box.Begin("r", PartyRole.MainTank);
        box.Take(new("r", 1, 8, "marker", [new(id, PartyRole.OffTank, "other"), new(id, PartyRole.MainTank, "mine")]), id, PartyRole.MainTank, 5);
        Assert.That(box.Read(6)!.items.Single().instruction, Is.EqualTo("mine"));
        Assert.That(box.Read(8)!.items, Is.Empty);
        box.Clear();
        Assert.That(box.Read(1), Is.Null);
    }

    [Test]
    public void CountdownTracksDelayedStartSkipsStallsAndSoundsOnce()
    {
        Assert.That(MultiplayerManager.CountdownDeadline(new(6, .02f, "a"), .1f), Is.Null);
        Assert.That(MultiplayerManager.CountdownDeadline(new(7, .02f, "a", 22), .1f), Is.EqualTo(22.1f).Within(.001f));
        Assert.That(MultiplayerManager.CountdownDeadline(new(28, .02f, "a", 22), .1f), Is.Null);
        var cues = new PullCountdown.Cues();
        var key = new object();
        float[] times = [15, 14.8f, 13, 9.4f, 5, 5, 4.7f, 3, 2, .3f, 0, -.5f];
        Assert.That(times.Select(t => cues.Observe(key, t)).Where(v => v >= 0), Is.EqualTo(new[] { 15, 10, 5, 3, 2, 1, 0 }));
        Assert.That(cues.Observe(new object(), -.05f), Is.EqualTo(-1));
        Assert.That(cues.Observe(new object(), 5), Is.EqualTo(5));
        Assert.That(cues.Observe(null, null), Is.EqualTo(-1));
    }
}
