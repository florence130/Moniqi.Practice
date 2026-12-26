using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Game;
using AnoMech.Core.Game.Party;
using AnoMech.Core.Native.Interfaces;
using AnoMech.Core.SimObjects;
using AnoMech.Multiplayer;

namespace AnoMech.Tests;

public sealed class PracticeMarkerRoomTests
{
    [Test, NonParallelizable]
    public void LanNativeSignsRemapSeatsAndBossWithoutEchoingOrTouchingWaymarks()
    {
        using var scope = new TestClient.RoomScope();
        var clock = new TestRelay(633, _ => TestRelay.Perfect);
        var host = new TestClient("Host", PartyRole.MeleeDpsA, 633, clock, true, 0, (0, 0), true, true);
        var guest = new TestClient("Guest", PartyRole.ShieldHealer, 633, clock, false, 19, (2, 5), true, true);
        var h = host.Multiplayer;
        var p = guest.Multiplayer;
        var duty = ProjectRoomDuty.All.Single(d => d.Id == "dragonsong.p2");
        ClientCombatRuntime? runtime = null;
        TestClient[] clients = [host, guest];
        foreach (var client in clients)
        {
            client.Game.GodMode = true;
            var player = client.Fake.BattleCharas.Player;
            player.Level = 90;
            player.ClassJob = client.IsHost ? (byte)30 : (byte)28;
            player.Mana = player.MaxMana = 10000;
            client.Multiplayer.PrepareCombatJob = (job, ready) => { player.ClassJob = job; ready(null); };
            client.Fake.Waymarks.NativeSigns = new ulong[17];
        }
        guest.Do(() => runtime = new ClientCombatRuntime(guest.Game));
        void Frame()
        {
            clock.AdvanceTo(clock.Now + .05);
            foreach (var client in clients)
            {
                client.Frame(.05f);
                foreach (var enemy in client.Game.World.Children.OfType<SimEnemy>())
                    if (enemy.IsActive && !enemy.PacketSpawnPending && client.Fake.BattleCharas.Find(enemy.EntityId) is { } native)
                        native.IsModelReady = true;
            }
            guest.Do(() => runtime!.Tick());
            Thread.Sleep(2);
        }
        void Until(Func<bool> done, string stage)
        {
            for (var i = 0; i < 800 && !done(); ++i) Frame();
            Assert.That(done(), Is.True, $"{stage} {h.StartCheckFailureReason} {p.SessionEndReason}");
        }
        static SimEnemy Boss(TestClient client) => client.Game.World.Children.OfType<SimEnemy>()
            .Single(e => e.IsActive && e.Targetable && e.SpawnConfig.IsHostile);
        static string? LastSign(TestClient c, Sign sign) => c.Fake.Timeline.Rows
            .LastOrDefault(r => r["id"] == "0x1F6" && r["kind"] == "ac_target" &&
                r["p"].StartsWith($"0x{(int)sign:X},"))?["target"];
        SignRequestMessage[] Requests() => guest.StreamSent.Select(row => row.Message).OfType<SignRequestMessage>().ToArray();
        var first = host.Fake.Waymarks.NativeSigns!;
        var second = guest.Fake.Waymarks.NativeSigns!;
        try
        {
            host.Do(() => Assert.That(h.CreateRoom(Moniqi.Control.Protocol.RoomOptions.LanPrefix + "127.0.0.1", 0), Is.Null));
            Until(() => h.FullInvite != null, "listen");
            host.Do(() => h.ClaimRole(host.Seat));
            Assert.That(LanInvite.TryParse(h.FullInvite!, out var invite), Is.True);
            guest.Do(() => p.JoinLan(invite!));
            Until(() => p.EverHeardFromHost, "join");
            guest.Do(() => p.ClaimRole(guest.Seat));
            Until(() => p.MyClaimedRole == guest.Seat, "seat");
            host.Do(() => h.SelectRoomScenario(duty.Id));
            Until(() => p.Session.ScenarioIndex == duty.WireId && p.OwnAiConfirmed, "select");
            host.Do(() => h.SelectRoomJob(30));
            guest.Do(() => p.SelectRoomJob(28));
            Until(() => h.Session.JobOf(guest.PeerId) == 28, "jobs");
            host.Do(() => h.StartScenario(new(h.RoomChoice(duty), 0, 0, 633, null)));
            Until(() => host.Game.Opening?.Ready == true && guest.Game.Opening != null, "stage");
            Frame();
            var layout = host.Fake.Waymarks.Visible.ToDictionary();
            var tank = host.Game.World.Party.Get(PartyRole.MainTank)!;
            var copy = guest.Game.World.Party.Get(PartyRole.MainTank)!;
            Assert.That(tank.EntityId, Is.Not.EqualTo(copy.EntityId));
            first[(int)Sign.Attack1] = tank.GameObjectId.Id;
            Until(() => LastSign(guest, Sign.Attack1) == copy.EntityId.ToString("X8"), "host placed sign");
            // Reflect the native display of the received packet on the following frame.
            second[(int)Sign.Attack1] = copy.GameObjectId.Id;
            Frame();
            Assert.That(Requests(), Is.Empty, "A host assignment cannot echo as guest input.");
            second[(int)Sign.Attack1] = 0;
            Until(() => LastSign(host, Sign.Attack1) == "" && LastSign(guest, Sign.Attack1) == "", "guest cleared sign");
            first[(int)Sign.Attack1] = 0;
            Frame();
            Assert.That(Requests().Single().Assigned, Is.False);
            var guestPlayer = guest.Fake.BattleCharas.LocalPlayer;
            second[(int)Sign.Square] = guestPlayer.GameObjectId.Id;
            Until(() => LastSign(host, Sign.Square) == host.Game.World.Party.Get(guest.Seat)!.EntityId.ToString("X8")
                && LastSign(guest, Sign.Square) == guestPlayer.EntityId.ToString("X8"), "guest marked self");
            first[(int)Sign.Square] = host.Game.World.Party.Get(guest.Seat)!.GameObjectId.Id;
            second[(int)Sign.Ignore1] = 0xDEADBEEF;
            Frame();
            Assert.That(Requests(), Has.Length.EqualTo(2));
            Assert.That(Requests()[1].Target, Is.EqualTo(PacketActor.Seat(guest.Seat)));
            Assert.That(Requests()[1].Assigned, Is.True);
            Assert.That(host.Fake.Waymarks.Visible, Is.EquivalentTo(layout));
            Assert.That(guest.Fake.Waymarks.Visible, Is.EquivalentTo(layout));
            // Do not let the host process the first edit until both are sent.
            second[(int)Sign.Circle] = copy.GameObjectId.Id;
            guest.Frame(.05f);
            Assert.That(p.ObservedSignMask(copy.GameObjectId.Id) & (1 << (int)Sign.Circle), Is.Positive);
            second[(int)Sign.Circle] = 0;
            guest.Frame(.05f);
            Assert.That(p.ObservedSignMask(copy.GameObjectId.Id) & (1 << (int)Sign.Circle), Is.Zero);
            Assert.That(Requests().Where(m => m.Sign == Sign.Circle).Select(m => m.Assigned),
                Is.EqualTo(new[] { true, false }));
            Until(() => LastSign(host, Sign.Circle) == "" && LastSign(guest, Sign.Circle) == "", "quick clear");
            host.Do(() => Assert.That(h.BeginCountdown(5), Is.True));
            Until(() => p.PeerOwnsLocalCombat && host.Game.Events.Elapsed >= 1, "pull");
            second[(int)Sign.Attack8] = Boss(guest).GameObjectId.Id;
            Until(() => LastSign(host, Sign.Attack8) == Boss(host).EntityId.ToString("X8") &&
                LastSign(guest, Sign.Attack8) == Boss(guest).EntityId.ToString("X8"), "guest marked boss");
            Assert.That(Requests().Last().TargetSpawn, Is.Positive);
            Assert.That(p.ObservedSignMask(Boss(guest).GameObjectId.Id), Is.EqualTo(1 << (int)Sign.Attack8));
            var pull = h.Session.PullId;
            host.Do(() => Assert.That(h.ReturnToRoomOpening(), Is.True));
            Until(() => h.Session.PullId != pull && h.Session.PullId == p.Session.PullId &&
                host.Game.Opening?.Ready == true && guest.Game.Opening != null, "retry");
            Frame();
            Assert.That(LastSign(guest, Sign.Attack8), Is.Empty);
            Assert.That(Requests(), Has.Length.EqualTo(5), "Previous native values do not transfer to a new pull.");
        }
        finally
        {
            guest.Do(() => runtime?.Dispose());
            guest.Do(p.LeaveSession);
            host.Do(h.LeaveSession);
        }
    }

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
