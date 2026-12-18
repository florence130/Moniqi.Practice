using System;
using System.Linq;
using System.Text.Json;
using AnoMech.Core.Game.Party;
using AnoMech.Multiplayer;
using AnoMech.Network;

namespace AnoMech.Tests;

public class LobbyPrivacyAndReadiness45Tests
{
    private const string GameName = "Original Name";
    private const PartyRole GuestSeat = PartyRole.ShieldHealer;

    // A scripted guest uses the normal wire and stream so it can also act like an older client
    // or delay a reply across two checks. Only the host runs a game frame.
    private sealed class Room : IDisposable
    {
        private readonly TestRelay relay = new(45, _ => TestRelay.Perfect);
        private readonly string secret = RelayWire.NewSecret();
        private readonly SessionStream stream;
        private IRelayConnection peer;
        public readonly TestClient Host;
        public MultiplayerManager Manager => Host.Multiplayer;
        public Guid Guest => RelayWire.PeerId(secret);
        public HelloMessage Hello => new(Guest, "队员乙", PluginBuildInfo.Version, PluginBuildInfo.Checksum, 28, StreamEpoch: 7);
        public LobbyStateMessage Latest => Host.StreamSent.Select(s => s.Message).OfType<LobbyStateMessage>().Last();

        public Room()
        {
            Host = new TestClient("房主甲", PartyRole.MeleeDpsA, 45, relay, true, 0, (0, 0));
            Host.Do(() =>
            {
                Manager.HostSession(TestRelay.Address);
                Manager.ClaimRole(Host.Seat);
            });
            stream = new SessionStream(Guest, false, 7, () => (long)(relay.Now * 1000));
            peer = Connect();
        }

        private IRelayConnection Connect()
        {
            var connection = relay.Connect(secret);
            connection.ConnectAsync(TestRelay.Address, Manager.SessionCode!).GetAwaiter().GetResult();
            return connection;
        }

        public void Reconnect(HelloMessage hello)
        {
            peer.Dispose();
            peer = Connect();
            Deliver(hello);
        }

        public void Deliver(params MpMessage[] messages)
        {
            foreach (var message in messages) _ = peer.SendAsync(stream.Number(message));
            relay.AdvanceTo(relay.Now + .1);
            Host.Frame(.1f);
            Assert.That(relay.Rejected, Is.Empty);
        }

        public void SeatGuest()
        {
            Deliver(Hello, new ClaimRoleMessage(Guest, GuestSeat));
            Assert.That(Manager.Session.RoleOf(Guest), Is.EqualTo(GuestSeat));
        }

        public Guid Begin()
        {
            var duty = ProjectRoomDuty.All.Single(d => d.Id == "dragonsong.full");
            Host.Do(() => Manager.StartScenario(new ScenarioSelection(Manager.RoomChoice(duty), 0, 0, 45, null)));
            Assert.That(Manager.IsStartCheckPending, Is.True, Manager.StartCheckFailureReason);
            Assert.That(Latest.Checking, Is.True);
            var check = Host.StreamSent.Select(s => s.Message).OfType<StartCheckMessage>().Last();
            Assert.That(check.CheckId, Is.Not.EqualTo(Guid.Empty));
            return check.CheckId;
        }

        public void AssertCancelled()
        {
            Assert.That(Manager.LobbyLocked, Is.False);
            Assert.That(Manager.StartCheckFailureReason, Is.Not.Empty);
            Assert.That(Latest.Checking, Is.False);
            Assert.That(Latest.Started, Is.False);
            Assert.That(Host.StreamSent.Any(s => s.Message is StartMessage or EnterMessage), Is.False);
        }

        public void Dispose()
        {
            peer.Dispose();
            Host.Do(() => Manager.Dispose());
        }
    }

    [TestCase("version")]
    [TestCase("checksum")]
    [TestCase("unknown")]
    [TestCase("missing")]
    [TestCase("control")]
    public void UnverifiedHelloNeverPublishesTheGameName(string variant)
    {
        using var room = new Room();
        var hello = room.Hello with { DisplayName = GameName };
        var legacy = variant switch
        {
            "version" => hello with { Version = "0.0.0.1" },
            "checksum" => hello with { Checksum = "FFFFFFFFFFFFFFFF" },
            "unknown" => hello with { Checksum = "unknown" },
            "missing" => hello with { Version = null!, Checksum = null! },
            _ => hello with { Version = hello.Version + "\n" }
        };
        var mp = room.Manager;
        var id = room.Guest;
        var exposed = false;
        mp.LobbyChanged += () => exposed |= mp.Session.Names.Values.Contains(GameName);
        room.Deliver(legacy, new ClaimRoleMessage(id, GuestSeat));
        Assert.That(mp.Session.NameOf(id), Is.EqualTo("冒险者"));
        Assert.That(room.Latest.Names[id], Is.EqualTo("冒险者"));
        Assert.That(mp.Session.RoleOf(id), Is.Null);
        room.SeatGuest();
        var renamed = room.Hello with { DisplayName = "新昵称", DebugBot = true };
        room.Deliver(renamed);
        room.Reconnect(renamed);
        Assert.That(room.Latest.Names[id], Is.EqualTo("新昵称"));
        Assert.That(room.Latest.ClaimedBy[GuestSeat], Is.EqualTo(id));
        Assert.That(mp.Session.DebugBots, Does.Contain(id));
        room.Begin();
        room.Deliver(legacy);
        room.AssertCancelled();
        Assert.That(mp.Session.NameOf(id), Is.EqualTo("冒险者"));
        Assert.That(mp.Session.RoleOf(id), Is.Null);
        Assert.That(mp.Session.DebugBots.Contains(id), Is.False);
        Assert.That(exposed, Is.False);
        Assert.That(room.Host.Log.Lines.Any(line => line.Contains(GameName)), Is.False);
        Assert.That(room.Host.StreamSent.Any(s => s.Json.Contains(GameName)), Is.False);
    }

    [Test]
    public void BothRosterDirectionsCheckBuildsAndAnOldHostCannotVouchForNames()
    {
        var host = Guid.NewGuid();
        var guest = Guid.NewGuid();
        var current = new PeerBuildInfo(PluginBuildInfo.Version, PluginBuildInfo.Checksum);
        var source = new MultiplayerSession { HostId = host };
        source.Names[host] = "房主甲";
        source.Builds[host] = current;
        source.Names[guest] = GameName;
        var snapshot = source.ToMessage();
        Assert.That(snapshot.Names[guest], Is.EqualTo("冒险者"));
        snapshot.Names[guest] = GameName;
        var client = new MultiplayerSession();
        client.ApplyLobbyState(snapshot);
        Assert.That(client.NameOf(host), Is.EqualTo("房主甲"));
        Assert.That(client.NameOf(guest), Is.EqualTo("冒险者"));
        snapshot.Builds[guest] = current;
        snapshot.Builds[host] = current with { Checksum = "unknown" };
        client.ApplyLobbyState(snapshot);
        Assert.That(client.Names.Values, Is.All.EqualTo("冒险者"));
        client.ApplyLobbyState(snapshot with { Builds = null! });
        Assert.That(client.Names.Values, Is.All.EqualTo("冒险者"));
    }

    [Test]
    public void PendingCheckFreezesBothSeatApisAndAcceptsAnUnchangedReconnect()
    {
        using var room = new Room();
        room.SeatGuest();
        var check = room.Begin();
        var mp = room.Manager;
        room.Host.Do(() =>
        {
            mp.ReleaseRole();
            mp.ClaimRole(PartyRole.MainTank);
            mp.UnassignRole(room.Guest);
            mp.AssignRole(room.Guest, PartyRole.MainTank);
            Assert.That(mp.SetDebugBotControlled(true), Is.False);
            Assert.Throws<InvalidOperationException>(() => mp.SetRoomAlias("改名"));
            Assert.Throws<InvalidOperationException>(() => mp.SelectRoomJob(30));
        });
        room.Reconnect(room.Hello);
        room.Deliver(new ReleaseRoleMessage(room.Guest), new ClaimRoleMessage(room.Guest, PartyRole.MainTank));
        Assert.That(mp.MyClaimedRole, Is.EqualTo(room.Host.Seat));
        Assert.That(mp.Session.RoleOf(room.Guest), Is.EqualTo(GuestSeat));
        Assert.That(mp.IsStartCheckPending, Is.True);
        room.Deliver(new StartCheckResponseMessage(room.Guest, false, "declined", check));
        room.AssertCancelled();
    }

    [TestCase("alias")]
    [TestCase("job")]
    [TestCase("bot")]
    public void ChangedHelloCancelsAndOldReplyCannotPassTheRetry(string field)
    {
        using var room = new Room();
        room.SeatGuest();
        var old = room.Begin();
        var changed = field switch
        {
            "alias" => room.Hello with { DisplayName = "新昵称" },
            "job" => room.Hello with { ClassJob = 24 },
            _ => room.Hello with { DebugBot = true }
        };
        room.Deliver(changed);
        room.AssertCancelled();
        Assert.That(room.Latest.Names[room.Guest], Is.EqualTo(changed.DisplayName));
        Assert.That(room.Latest.Jobs[room.Guest], Is.EqualTo(changed.ClassJob));
        Assert.That(room.Manager.Session.DebugBots.Contains(room.Guest), Is.EqualTo(changed.DebugBot));
        var retry = room.Begin();
        Assert.That(retry, Is.Not.EqualTo(old));
        room.Deliver(new StartCheckResponseMessage(room.Guest, true, null, old));
        Assert.That(room.Manager.IsStartCheckPending, Is.True);
        room.Deliver(new StartCheckResponseMessage(room.Guest, false, "declined", retry));
        room.AssertCancelled();
    }

    [Test]
    public void AHostlessWireSnapshotCannotEnableLocalPreview()
    {
        var snapshot = new MultiplayerSession().ToMessage();
        var id = Guid.NewGuid();
        snapshot.Names[id] = GameName;
        var wire = JsonSerializer.Serialize<MpMessage>(snapshot);
        Assert.That(wire, Does.Not.Contain("LocalPreview"));
        var session = new MultiplayerSession();
        session.ApplyLobbyState((LobbyStateMessage)JsonSerializer.Deserialize<MpMessage>(wire)!);
        Assert.That(session.NameOf(id), Is.EqualTo("冒险者"));
    }

    [Test]
    public void AlreadyQueuedJobChangeBeatsTheLastReadyReply()
    {
        using var room = new Room();
        room.SeatGuest();
        var check = room.Begin();
        room.Deliver(new StartCheckResponseMessage(room.Guest, true, null, check), room.Hello with { ClassJob = 24 });
        room.AssertCancelled();
        Assert.That(room.Latest.Jobs[room.Guest], Is.EqualTo(24));
    }

    [TestCase("kick")]
    [TestCase("leave")]
    [TestCase("hostJob")]
    public void LosingTheLastResponderOrChangingHostJobCannotStart(string change)
    {
        using var room = new Room();
        room.SeatGuest();
        room.Begin();
        if (change == "kick") room.Host.Do(() => room.Manager.KickPeer(room.Guest));
        else if (change == "leave") room.Deliver(new SessionEndedMessage(room.Guest));
        else
        {
            room.Host.Fake.BattleCharas.Player.ClassJob = 24;
            room.Deliver();
        }
        room.AssertCancelled();
    }
}
