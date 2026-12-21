using System.Net.Http;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Numerics;
using AnoMech.Control;
using AnoMech.Core.Game.Party;
using AnoMech.Multiplayer;
using Moniqi.Control.Protocol;

namespace AnoMech.Tests;

public sealed class DesktopRoomTests
{
    private static WebSocketException SecureFailure(Exception? cause) => new("connect",
        new HttpRequestException(HttpRequestError.SecureConnectionError, "handshake", cause));

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void JoiningRecoversFromAnInterruptedHandshakeAndKeepsTheRoster(bool interruptRetry, bool duringTls)
    {
        using var scope = new TestClient.RoomScope();
        var room = new MultiplayerRun(308, new(PartyRole.MainTank), [new(PartyRole.OffTank)], TestRelay.Perfect, TestRelay.Perfect);
        var host = room.Host;
        var guest = room.Peers.Single();
        var mp = guest.Multiplayer;
        host.Do(() => Assert.That(host.Multiplayer.CreateRoom(RoomOptions.BuiltInRelay, 0), Is.Null));
        room.Relay.JoinFailures.Enqueue(duringTls
            ? SecureFailure(new IOException("read", new SocketException((int)SocketError.ConnectionReset)))
            : new IOException());
        if (interruptRetry) room.Relay.JoinFailures.Enqueue(new TimeoutException());
        guest.Do(() => mp.JoinRelayRoom(host.Multiplayer.FullInvite!));
        var lobby = mp.Session;
        room.RunUntil(() => mp.Session.Names.ContainsKey(guest.PeerId), 12, "confirmed guest registration");
        Assert.That(mp.Session, Is.SameAs(lobby));
        Assert.That(mp.EverHeardFromHost && mp.IsConnected && !mp.IsReconnecting, Is.True);
        Assert.That(room.Relay.JoinAttempts, Is.EqualTo(interruptRetry ? 3 : 2));
        Assert.That(mp.ConnectionError, Is.Null);
        guest.Do(mp.LeaveSession);
        host.Do(host.Multiplayer.LeaveSession);
    }

    [TestCase(false, "tls")]
    [TestCase(false, "protocol")]
    [TestCase(false, "refused")]
    [TestCase(true, "tls")]
    [TestCase(true, "protocol")]
    [TestCase(true, "refused")]
    public void JoiningStopsOnTerminalFailureEvenDuringARetry(bool retry, string kind)
    {
        using var scope = new TestClient.RoomScope();
        var link = new TestRelay(382, _ => TestRelay.Perfect);
        var guest = new TestClient("Guest", PartyRole.OffTank, 382, link, false, 37, (0, 0));
        if (retry) link.JoinFailures.Enqueue(new TimeoutException());
        link.JoinFailures.Enqueue(kind switch
        {
            "tls" => new System.Net.WebSockets.WebSocketException("connect",
                new System.Net.Http.HttpRequestException("tls", new System.Security.Authentication.AuthenticationException())),
            "protocol" => new System.Net.WebSockets.WebSocketException(System.Net.WebSockets.WebSocketError.NotAWebSocket),
            _ => new RelaySessionRejectedException("session full")
        });
        var mp = guest.Multiplayer;
        guest.Do(() => mp.JoinRelayRoom("TESTRM"));
        guest.Frame(.01f);
        link.AdvanceTo(2.1);
        guest.Frame(.01f);
        guest.Frame(.01f);
        Assert.That(mp.InSession || mp.IsConnected || mp.IsReconnecting, Is.False);
        Assert.That(link.JoinAttempts, Is.EqualTo(retry ? 2 : 1));
        Assert.That(mp.SessionEndReason, Does.Contain(kind == "refused" ? "房间已满" : "R114"));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void HeartbeatsAndAnExpiredLobbyCannotCompleteAnUnconfirmedJoin(bool queueAtDeadline)
    {
        using var scope = new TestClient.RoomScope();
        var room = new MultiplayerRun(318, new(PartyRole.MainTank), [new(PartyRole.OffTank)], TestRelay.Perfect, TestRelay.Perfect);
        var host = room.Host;
        var guest = room.Peers.Single();
        host.Do(() => Assert.That(host.Multiplayer.CreateRoom(RoomOptions.BuiltInRelay, 0), Is.Null));
        guest.Do(() => guest.Multiplayer.JoinRelayRoom(host.Multiplayer.FullInvite!));
        if (queueAtDeadline)
        {
            room.Relay.AdvanceTo(.1);
            host.Frame(.1f);
            room.Relay.AdvanceTo(15);
            Assert.That(room.Relay.Delivered.Any(d => d.To == 1 && d.Carried.Message is LobbyStateMessage), Is.True);
            guest.Frame(.01f);
        }
        else
        {
            room.Relay.Schedule(1, 0, new UploadsDie(20, 0));
            room.RunUntil(() => room.Relay.Now > 8, 10, "heartbeats without the guest's Hello");
            Assert.That(room.Relay.Delivered.Any(d => d.To == 1 && d.Carried.Message is PingMessage), Is.True);
            Assert.That(guest.Multiplayer.InSession, Is.True);
            Assert.That(guest.Multiplayer.EverHeardFromHost, Is.False);
            room.RunUntil(() => room.Relay.Now > 15.1, 8, "original join deadline");
        }
        Assert.That(guest.Multiplayer.InSession, Is.False);
        Assert.That(guest.Multiplayer.Session.Names, Is.Empty);
        Assert.That(guest.Multiplayer.SessionEndReason, Is.Not.Empty);
        host.Do(host.Multiplayer.LeaveSession);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ExpiryOrReplacementRetiresThePendingDialBeforeItCanAffectAnotherJoin(bool replace)
    {
        using var scope = new TestClient.RoomScope();
        var link = new TestRelay(381, _ => TestRelay.Perfect);
        var guest = new TestClient("Guest", PartyRole.OffTank, 381, link, false, 37, (0, 0));
        var mp = guest.Multiplayer;
        void StartRetry()
        {
            link.JoinFailures.Enqueue(new IOException());
            guest.Do(() => mp.JoinRelayRoom("TESTRM"));
            guest.Frame(.01f);
            link.AdvanceTo(link.Now + 2.1);
            guest.Frame(.01f);
            Assert.That(mp.IsReconnecting, Is.True);
        }
        var late = link.PendingJoin = new();
        StartRetry();
        if (replace)
        {
            link.PendingJoin = new();
            StartRetry();
        }
        else
        {
            link.AdvanceTo(15);
            guest.Frame(.01f);
            Assert.That(mp.InSession, Is.False);
        }
        Assert.That(link.CancelledJoins, Is.EqualTo(1));
        guest.Do(() => late.SetResult());
        guest.Frame(.01f);
        guest.Frame(.01f);
        Assert.That(link.JoinAttempts, Is.EqualTo(replace ? 4 : 2));
        Assert.That(mp.IsReconnecting, Is.EqualTo(replace));
        guest.Do(mp.LeaveSession);
        Assert.That(link.CancelledJoins, Is.EqualTo(replace ? 2 : 1));
    }

    [TestCase(1, false)]
    [TestCase(2, false)]
    [TestCase(1, true)]
    public void RoomCreationRecoversBeforeReceivingACodeWithoutReplacingTheLobby(int failures, bool duringTls)
    {
        using var scope = new TestClient.RoomScope();
        var link = new TestRelay(283, _ => TestRelay.Perfect);
        var host = new TestClient("Host", PartyRole.MainTank, 283, link, true, 0, (0, 0));
        var mp = host.Multiplayer;
        link.HostFailures.Enqueue(duringTls ? SecureFailure(new IOException("EOF"))
            : new WebSocketException(WebSocketError.ConnectionClosedPrematurely));
        if (failures == 2) link.HostFailures.Enqueue(new TimeoutException());
        host.Do(() => Assert.That(mp.CreateRoom(RoomOptions.BuiltInRelay, 0), Is.Null));
        var lobby = mp.Session;
        var peer = mp.MyPeerId;
        host.Frame(.01f);
        host.Do(() =>
        {
            Assert.That(mp.IsHostConnecting && mp.InSession && !mp.IsConnected, Is.True);
            Assert.That(mp.FullInvite, Is.Null);
            Assert.That(mp.CreateRoom(RoomOptions.BuiltInRelay, 0), Is.Not.Null);
            mp.SetRoomAlias("等待中");
        });
        link.AdvanceTo(.7);
        host.Frame(.01f);
        Assert.That(link.HostAttempts, Is.EqualTo(1));
        link.AdvanceTo(.8);
        host.Frame(.01f);
        host.Frame(.01f);
        Assert.That(link.HostAttempts, Is.EqualTo(2));
        if (failures == 2)
        {
            Assert.That(mp.IsHostConnecting, Is.True);
            link.AdvanceTo(2.4);
            host.Frame(.01f);
        }
        Assert.That(link.HostAttempts, Is.EqualTo(1 + failures));
        Assert.That(mp.Session, Is.SameAs(lobby));
        Assert.That(mp.Session.Names[peer], Is.EqualTo(mp.DisplayName));
        Assert.That(mp.MyPeerId, Is.EqualTo(peer));
        Assert.That(mp.IsConnected && !mp.IsHostConnecting && !mp.IsReconnecting, Is.True);
        Assert.That(mp.FullInvite, Has.Length.EqualTo(6));
        Assert.That(mp.RelayUrl, Is.EqualTo(DefaultRelay.Url));
        Assert.That(mp.ConnectionError, Is.Null);
        host.Do(mp.LeaveSession);
    }

    [TestCase("leave", 1)]
    [TestCase("expired", 1)]
    [TestCase("exhausted", 3)]
    [TestCase("refused", 1)]
    [TestCase("tls", 1)]
    [TestCase("unknownTls", 1)]
    [TestCase("authentication", 1)]
    [TestCase("forbidden", 1)]
    [TestCase("protocol", 1)]
    public void CreatingARoomStopsOnCancellationDeadlineOrTerminalFailure(string mode, int attempts)
    {
        using var scope = new TestClient.RoomScope();
        var link = new TestRelay(285, _ => TestRelay.Perfect);
        var host = new TestClient("Host", PartyRole.MainTank, 285, link, true, 0, (0, 0));
        var mp = host.Multiplayer;
        link.HostFailures.Enqueue(mode switch
        {
            "refused" => new RelaySessionRejectedException("session full"),
            "unknownTls" => SecureFailure(null),
            "authentication" => SecureFailure(new IOException("read", new System.Security.Authentication.AuthenticationException())),
            "forbidden" => new HttpRequestException(HttpRequestError.SecureConnectionError, "refused", new IOException(),
                System.Net.HttpStatusCode.Forbidden),
            "tls" => new System.Net.WebSockets.WebSocketException("connect",
                new System.Net.Http.HttpRequestException("tls", new System.Security.Authentication.AuthenticationException())),
            "protocol" => new System.Net.WebSockets.WebSocketException(System.Net.WebSockets.WebSocketError.NotAWebSocket),
            _ => new IOException()
        });
        if (mode == "exhausted")
            for (var i = 0; i < 3; ++i) link.HostFailures.Enqueue(new TimeoutException());
        host.Do(() => Assert.That(mp.CreateRoom(RoomOptions.BuiltInRelay, 0), Is.Null));
        host.Frame(.01f);
        if (mode == "leave") host.Do(mp.LeaveSession);
        if (mode != "expired")
            foreach (var at in new[] { 1d, 3d, 6d })
            {
                link.AdvanceTo(at);
                host.Frame(.01f);
                host.Frame(.01f);
            }
        link.AdvanceTo(15);
        host.Frame(.01f);
        Assert.That(link.HostAttempts, Is.EqualTo(attempts));
        Assert.That(mp.InSession || mp.IsReconnecting || mp.IsConnected, Is.False);
        Assert.That(mp.FullInvite, Is.Null);
        if (mode == "leave") Assert.That(mp.ConnectionError, Is.Null);
        else if (mode == "expired") Assert.That(mp.ConnectionError, Does.Contain("超时"));
        else Assert.That(mp.ConnectionError, Is.Not.Empty);
        host.Do(mp.LeaveSession);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void LateCodeCannotReplaceANewRoomOrExtendTheFirstDeadline(bool replace)
    {
        using var scope = new TestClient.RoomScope();
        var link = new TestRelay(286, _ => TestRelay.Perfect);
        var host = new TestClient("Host", PartyRole.MainTank, 286, link, true, 0, (0, 0));
        var mp = host.Multiplayer;
        link.HostFailures.Enqueue(new TimeoutException());
        host.Do(() => Assert.That(mp.CreateRoom(RoomOptions.BuiltInRelay, 0), Is.Null));
        host.Frame(.01f);
        var late = link.PendingHostCode = new();
        link.AdvanceTo(1);
        host.Frame(.01f);
        Assert.That(link.HostAttempts, Is.EqualTo(2));
        Assert.That(mp.IsHostConnecting, Is.True);
        if (replace)
        {
            link.PendingHostCode = null;
            host.Do(() =>
            {
                mp.LeaveSession();
                Assert.That(mp.CreateRoom(RoomOptions.BuiltInRelay, 0), Is.Null);
            });
        }
        link.AdvanceTo(15.1);
        late.SetResult("ABCDEF");
        host.Frame(.01f);
        Assert.That(mp.FullInvite, Is.EqualTo(replace ? "TESTRM" : null));
        if (!replace) Assert.That(mp.ConnectionError, Does.Contain("超时"));
        host.Do(mp.LeaveSession);
    }

    [Test]
    public void LeavingBeforeTheNextFrameRetiresThePreviousRoomsQueuedLobby()
    {
        using var scope = new TestClient.RoomScope();
        var link = new TestRelay(203, _ => TestRelay.Perfect);
        var h = new TestClient("Host", PartyRole.MainTank, 203, link, true, 0, (0, 0));
        var p = new TestClient("Guest", PartyRole.OffTank, 204, link, false, 37, (0, 0));
        h.Do(() => Assert.That(h.Multiplayer.CreateRoom(RoomOptions.BuiltInRelay, 0), Is.Null));
        p.Do(() => p.Multiplayer.JoinRelayRoom(h.Multiplayer.FullInvite!));
        link.AdvanceTo(.2);
        h.Frame(.01f);
        link.AdvanceTo(.4);
        Assert.That(link.Delivered.Any(d => d.To == 1 && d.Carried.Message is LobbyStateMessage), Is.True);
        p.Do(() =>
        {
            p.Multiplayer.LeaveSession();
            p.Multiplayer.JoinRelayRoom(h.Multiplayer.FullInvite!);
        });
        p.Frame(.01f);
        Assert.That(p.Multiplayer.EverHeardFromHost, Is.False);
        Assert.That(p.Multiplayer.Session.Names, Is.Empty);
        p.Do(p.Multiplayer.LeaveSession);
        h.Do(h.Multiplayer.LeaveSession);
    }

    [TestCase(0)]
    [TestCase(NetGuard.MaxPacketsPerMessage)]
    [TestCase(NetGuard.MaxPacketsPerMessage * 2 + 1)]
    public void EffectsSurviveLargeFramesAndPrecedeTheLog(int count)
    {
        var pull = Guid.NewGuid();
        var events = new RoomEvents(pull, 1, ["last"]);
        var packets = Enumerable.Range(1, count).Select(i => (GamePacket)new DespawnPacket((uint)i)).ToList();
        var frames = MultiplayerManager.PacketBatches(packets, events, pull, 8).ToArray();
        Assert.That(frames.SelectMany(f => f.Packets), Is.EqualTo(packets));
        Assert.That(frames.All(f => f.Pull == pull && f.HostTime == 8 && f.Packets.Count <= NetGuard.MaxPacketsPerMessage), Is.True);
        Assert.That(frames.Count(f => f.Events != null), Is.EqualTo(1));
        Assert.That(frames.Last().Events, Is.SameAs(events));
    }

    [TestCase("fru.p2")]
    [TestCase("dragonsong.p2")]
    public void ShortCodeRoomKeepsTheSelectedStageAndBothManualSeatsThroughAPull(string id)
    {
        using var scope = new TestClient.RoomScope();
        var room = new MultiplayerRun(197, new(PartyRole.MainTank, false), [new(PartyRole.MeleeDpsA, false)],
            TestRelay.Perfect, TestRelay.Perfect, manualPulls: true);
        var h = room.Host;
        var p = room.Peers.Single();
        var duty = ProjectRoomDuty.All.Single(d => d.Id == id);
        foreach (var c in new[] { h, p })
        {
            c.Fake.BattleCharas.Player.Level = id == "fru.p2" ? (byte)100 : (byte)90;
            c.Fake.BattleCharas.Player.ClassJob = c.IsHost ? (byte)19 : (byte)22;
            c.Multiplayer.PrepareCombatJob = (job, ready) => { c.Fake.BattleCharas.Player.ClassJob = job; ready(null); };
            c.Do(() => _ = new ClientCombatRuntime(c.Game));
        }
        try
        {
            h.Do(() =>
            {
                Assert.That(h.Multiplayer.CreateRoom(RoomOptions.BuiltInRelay, 1234), Is.Not.Null);
                Assert.That(h.Multiplayer.CreateRoom(RoomOptions.BuiltInRelay, 0), Is.Null);
                Assert.That(h.Multiplayer.Embedded.IsRunning, Is.False);
                Assert.That(h.Multiplayer.FullInvite, Has.Length.EqualTo(6));
                h.Multiplayer.ClaimRole(h.Seat);
            });
            p.Do(() => p.Multiplayer.JoinRelayRoom(" " + h.Multiplayer.FullInvite!.ToLowerInvariant() + " "));
            room.RunUntil(() => p.Multiplayer.Session.Names.ContainsKey(p.PeerId), 5, "relay greeting");
            Assert.That(h.Multiplayer.RelayUrl, Is.EqualTo(DefaultRelay.Url));
            Assert.That(p.Multiplayer.RelayUrl, Is.EqualTo(h.Multiplayer.RelayUrl));
            p.Do(() => p.Multiplayer.ClaimRole(p.Seat));
            room.RunUntil(() => p.Multiplayer.MyClaimedRole == p.Seat, 5, "seat");
            h.Do(() => h.Multiplayer.SelectRoomScenario(id));
            room.RunUntil(() => p.Multiplayer.Session.ScenarioIndex == duty.WireId && p.Multiplayer.OwnAiConfirmed, 5, "stage");
            h.Do(() => h.Multiplayer.StartScenario(new(h.Multiplayer.RoomChoice(duty), 0, 0, 197, null)));
            room.RunUntil(() => h.Game.Opening?.Ready == true && p.Game.Opening != null, 12, "opening");
            var hostAt = new Vector3(2, 0, 5);
            var peerAt = new Vector3(-3, 0, 7);
            h.Do(() => h.Game.Player!.SetPosition(hostAt));
            p.Do(() => p.Game.Player!.SetPosition(peerAt));
            room.RunUntil(() => Vector3.Distance(h.Game.World.Party.Get(p.Seat)!.Position, peerAt) < .1f &&
                Vector3.Distance(p.Game.World.Party.Get(h.Seat)!.Position, hostAt) < .1f, 4, "both seats move before pull");
            var pull = h.Multiplayer.Session.PullId;
            h.Do(() => Assert.That(h.Multiplayer.BeginCountdown(10), Is.True));
            room.RunUntil(() => h.Game.ActiveScenario != null && p.Game.ActiveScenario != null, 15, "start");
            Assert.That(p.Multiplayer.Session.PullId, Is.EqualTo(pull));
            Assert.That(p.Game.ActiveScenario!.Phase, Is.SameAs(duty.Create().Phase));
            h.Do(() => h.Game.World.Party.WipeAllPlayers(1, "wipe"));
            room.RunUntil(() => h.Multiplayer.Session.PullId != pull && h.Game.Opening?.Ready == true &&
                p.Game.Opening != null, 12, "retry");
            Assert.That(p.Multiplayer.Session.PullId, Is.EqualTo(h.Multiplayer.Session.PullId));
            Assert.That(p.Multiplayer.Session.ScenarioIndex, Is.EqualTo(duty.WireId));
            h.Do(() => h.Game.Reset());
            room.RunUntil(() => !p.Multiplayer.IsRunning && !h.Multiplayer.IsRunning, 5, "stop");
        }
        finally
        {
            foreach (var c in new[] { p, h }) c.Do(() =>
            {
                c.Multiplayer.PeerCombatRuntime?.Dispose();
                c.Multiplayer.LeaveSession();
            });
        }
    }
}
