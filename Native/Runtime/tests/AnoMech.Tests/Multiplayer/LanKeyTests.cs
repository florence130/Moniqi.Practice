using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using AnoMech.Control;
using AnoMech.Core.Game.Party;
using AnoMech.Multiplayer;
using AnoMech.Network;
using Dalamud.Plugin.Services;
using Moniqi.Control.Protocol;
using Starlit.Hall;
using Starlit.Online;

namespace AnoMech.Tests;

public sealed class LanKeyTests
{
    [Test, NonParallelizable, Category("InstalledClientIntegration")]
    public void BothConsoleCommandsShareOneHostKeyAndNoGuestAddress()
    {
        using var scope = new TestClient.RoomScope();
        var sheets = new DelegatedManualTests();
        sheets.InstallNativeSheets();
        var previous = Plugin.ClientState;
        var clock = new TestRelay(20, _ => TestRelay.Perfect);
        var host = new TestClient("Host", PartyRole.MainTank, 20, clock, true, 0, (0, 0), useRoomSockets: true);
        var peer = new TestClient("Guest", PartyRole.OffTank, 20, clock, false, 0, (0, 0), useRoomSockets: true);
        GameRuntimeControlAdapter Panel(TestClient client)
        {
            GameRuntimeControlAdapter panel = null!;
            client.Do(() =>
            {
                client.Config.SavedRoomAlias = client.Name;
                panel = new(client.Game, new DutyRegistry(), startRoom: (_, _) => Assert.Fail("Unexpected duty entry"));
                var idle = panel.Capture();
                Assert.That(idle.capabilities, Does.Contain(ControlContract.RoomKeyFeature));
                Assert.That(idle.room.address, Is.Null.Or.Empty);
                Assert.That(idle.room.port, Is.Zero);
                Assert.That(idle.room.invite, Is.Empty);
            });
            return panel;
        }
        void Wait(Func<bool> done)
        {
            for (var i = 0; i < 1500 && !done(); ++i)
            {
                clock.AdvanceTo(clock.Now + .01);
                host.Frame(.01f);
                peer.Frame(.01f);
                Thread.Sleep(3);
            }
            Assert.That(done(), Is.True, $"{host.Multiplayer.ConnectionError} {peer.Multiplayer.ConnectionError}");
        }
        try
        {
            DalamudServices.Install(nameof(Plugin.ClientState), DispatchProxy.Create<IClientState, LiveSeatAiTests.LoggedIn>());
            var owner = Panel(host);
            var guest = Panel(peer);
            host.Do(() => owner.Begin(new() { action = "createRoom", playerAlias = host.Name,
                roomOptions = new() { address = RoomOptions.LanPrefix + "127.0.0.1" } },
                result => Assert.That(result.Succeeded, Is.True)));
            Wait(() => host.Multiplayer.FullInvite != null);
            string key = "";
            host.Do(() => key = owner.Capture().room.invite);
            Assert.That(key, Does.StartWith(RoomOptions.LanKeyPrefix));
            Assert.That(RoomLanKey.TryDecode(key, RoomOptions.LanKeyPrefix, out var endpoint, out _, out _), Is.True);
            Assert.That(endpoint.Address, Is.EqualTo(IPAddress.Loopback));
            Assert.That(endpoint.Port, Is.Positive);
            peer.Do(() =>
            {
                foreach (var bad in new[] { "UU12345", key[..^1], key.Replace(RoomOptions.LanKeyPrefix, HallProtocol.KeyPrefix) })
                    Assert.Throws<InvalidOperationException>(() => guest.Begin(new() { action = "joinRoom",
                        roomOptions = new() { invite = bad } }, _ => Assert.Fail("Invalid key submitted")));
                Assert.That(peer.Multiplayer.InSession, Is.False);
                guest.Begin(new() { action = "joinRoom", playerAlias = peer.Name, roomOptions = new() { invite = key } },
                    result => Assert.That(result.Succeeded, Is.True));
            });
            Wait(() => peer.Multiplayer.EverHeardFromHost && peer.Multiplayer.Session.Names.ContainsKey(peer.PeerId));
            peer.Do(() =>
            {
                var joined = guest.Capture().room;
                Assert.That(joined.state, Is.EqualTo("lobby"));
                Assert.That(joined.invite, Is.Empty);
                Assert.That(joined.address, Is.Null.Or.Empty);
                Assert.That(joined.members, Is.EquivalentTo(new[] { host.Name, peer.Name }));
            });
            host.Do(() => owner.Begin(new() { action = "leaveRoom" }, result => Assert.That(result.Succeeded, Is.True)));
            Wait(() => !peer.Multiplayer.InSession);
            Assert.That(host.Multiplayer.FullInvite, Is.Null);
        }
        finally
        {
            peer.Do(() => { peer.Multiplayer.Dispose(); peer.Game.Dispose(); });
            host.Do(() => { host.Multiplayer.Dispose(); host.Game.Dispose(); });
            DalamudServices.Install(nameof(Plugin.ClientState), previous!);
            sheets.RestoreNativeSheets();
        }
    }

    [TestCase("172.19.9.7")]
    [TestCase("26.88.9.3")]
    [TestCase("192.168.7.23")]
    [TestCase("10.1.3.4")]
    [TestCase("127.0.0.1")]
    public void OnlyTheAddressTypedByTheHostIsShared(string text)
    {
        Assert.That(RoomLan.TryHost($"  {text}\n", out var ip), Is.True);
        var room = new LanInvite(new(ip, 52134), RandomNumberGenerator.GetBytes(16), RandomNumberGenerator.GetBytes(32), compact: true);
        var key = room.Encode();
        var table = room.Encode(HallProtocol.InvitePrefix);
        Assert.That(key.Length, Is.EqualTo(84));
        Assert.That(LanInvite.TryParse($" {key}\n", out var decoded), Is.True);
        Assert.That(decoded!.Endpoint, Is.EqualTo(new IPEndPoint(IPAddress.Parse(text), 52134)));
        Assert.That(decoded.Token, Is.EqualTo(room.Token));
        Assert.That(decoded.Fingerprint, Is.EqualTo(room.Fingerprint));
        Assert.That(decoded.Encode(), Is.EqualTo(key));
        Assert.That(HallLanLink.ValidCode(table), Is.True);
        Assert.That(HallLanLink.ValidCode(key), Is.False);
        Assert.That(HallLanLink.ValidCode(key.Replace(RoomOptions.LanKeyPrefix, HallProtocol.KeyPrefix)), Is.False);
        foreach (var bad in new[] { key[..^1], key[..10] + (key[10] == 'A' ? 'B' : 'A') + key[11..], key + "=",
            key + "0", key.Insert(7, " "), "UU12345", table, key.ToUpperInvariant(), new string('M', 4000) })
            Assert.That(LanInvite.TryParse(bad, out _), Is.False);
    }

    [TestCase("")]
    [TestCase("0.0.0.0")]
    [TestCase("127.1")]
    [TestCase("127.0.0.2")]
    [TestCase("2130706433")]
    [TestCase("255.255.255.255")]
    [TestCase("224.0.0.1")]
    [TestCase("192.168.1.1:2345")]
    [TestCase("172.19.0.300")]
    [TestCase("UU12345")]
    [TestCase("auto")]
    [TestCase("::1")]
    [TestCase("localhost")]
    public void BadHostInputNeverStartsARoomOrTable(string value)
    {
        Assert.That(RoomLan.TryHost(value, out _), Is.False);
        Assert.That(new MultiplayerManager().CreateRoom(RoomOptions.LanPrefix + value, 0), Is.EqualTo(RoomGuide.InvalidAddress));
        Assert.Throws<ArgumentException>(() => HallLanLink.Create(value, ""));
    }

    [Test]
    public async Task TwoIndependentHostsCanShareOneComputerAndOnlyThePinnedRoomAcceptsAGuest()
    {
        using var one = new LanRoomConnection(new(IPAddress.Loopback, 0), RelayWire.NewSecret());
        using var two = new LanRoomConnection(new(IPAddress.Loopback, 0), RelayWire.NewSecret());
        await Task.WhenAll(one.ConnectAndHostAsync(""), two.ConnectAndHostAsync(""));
        Assert.That(one.Invite!.Endpoint.Port, Is.Not.EqualTo(two.Invite!.Endpoint.Port));
        Assert.That(one.NetworkHint, Does.Contain("同一台电脑"));
        var key = one.Invite.Encode();
        Assert.That(LanInvite.TryParse(key, out var parsed), Is.True);
        var secret = RelayWire.NewSecret();
        var peer = RelayWire.PeerId(secret);
        using var guest = new LanRoomConnection(parsed!.Endpoint, secret, parsed);
        await guest.ConnectAsync("", parsed.Id);
        Assert.That(guest.IsEncrypted && one.HasLink(peer), Is.True);
        Assert.That(two.HasLink(peer), Is.False);
        var wrong = new LanInvite(two.Invite.Endpoint, parsed.Token, parsed.Fingerprint, compact: true);
        using var mismatch = new LanRoomConnection(wrong.Endpoint, secret, wrong);
        await mismatch.ConnectAsync("", wrong.Id);
        Assert.That(mismatch.IsConnected || two.HasLink(peer), Is.False);
        Assert.That(one.HasLink(peer), Is.True);
        using var replacement = new LanRoomConnection(parsed.Endpoint, secret, parsed);
        await replacement.ConnectAsync("", parsed.Id);
        Assert.That(replacement.IsConnected && one.HasLink(peer), Is.True);
        one.Dispose();
        using var obsolete = new LanRoomConnection(parsed.Endpoint, secret, parsed);
        await obsolete.ConnectAsync("", parsed.Id);
        Assert.That(obsolete.IsConnected, Is.False);
        Assert.That(two.IsConnected, Is.True);
    }

    [Test]
    public async Task AForeignAddressCannotFallBackToAnotherListener()
    {
        using var host = new LanRoomConnection(new(IPAddress.Parse("192.168.248.237"), 0), RelayWire.NewSecret());
        Exception? failure = null;
        host.Disconnected += error => failure = error;
        Assert.That(await host.ConnectAndHostAsync(""), Is.Null);
        Assert.That(failure, Is.TypeOf<SocketException>());
        Assert.That(((SocketException)failure!).SocketErrorCode, Is.EqualTo(SocketError.AddressNotAvailable));
        Assert.That(host.Invite, Is.Null);
        Assert.That(host.IsConnected, Is.False);
    }
}
