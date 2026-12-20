using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using AnoMech.Core.Game.Party;
using AnoMech.Multiplayer;
using AnoMech.Network;

namespace AnoMech.Tests;

public sealed class HostRoomTests
{
    [Test]
    public void OnlyTheExactBlueAndSoilBinariesInOneReleaseMayShareRooms()
    {
        var blue = new string('A', 64);
        var soil = new string('B', 64);
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, System.Text.Json.JsonSerializer.Serialize(new { roomBuilds = new { version = "1.0.3.0", blue, soil } }));
            var fromBlue = PluginBuildInfo.ReadPair(file, blue, "1.0.3.0");
            var fromSoil = PluginBuildInfo.ReadPair(file, soil, "1.0.3.0");
            var a = new PeerBuildInfo("1.0.3.0", blue[..16]);
            var b = new PeerBuildInfo("1.0.3.0", soil[..16]);
            Assert.That(PluginBuildInfo.Matches(a, b, fromSoil), Is.True);
            Assert.That(PluginBuildInfo.Matches(b, a, fromBlue), Is.True);
            Assert.That(PluginBuildInfo.Matches(b, a, null), Is.False);
            Assert.That(PluginBuildInfo.Matches(b with { Version = "1.0.2.0" }, a, fromBlue), Is.False);
            Assert.That(PluginBuildInfo.Matches(b with { Checksum = "FFFFFFFFFFFFFFFF" }, a, fromBlue), Is.False);
            Assert.That(PluginBuildInfo.ReadPair(file, blue[..63] + 'C', a.Version), Is.Null);
            Assert.That(PluginBuildInfo.ReadPair(file, blue, "1.0.2.0"), Is.Null);
            File.WriteAllText(file, File.ReadAllText(file), new System.Text.UTF8Encoding(true));
            Assert.That(PluginBuildInfo.ReadPair(file, blue, a.Version), Is.EqualTo(soil[..16]));
            File.WriteAllText(file, "{\"roomBuilds\":null}");
            Assert.That(PluginBuildInfo.ReadPair(file, blue, a.Version), Is.Null);
            File.WriteAllText(file, "{");
            Assert.That(PluginBuildInfo.ReadPair(file, soil, b.Version), Is.Null);
        }
        finally { File.Delete(file); }
    }

    [TestCase("MQ1-C0A8012A-1ED2-ABCD23", true)]
    [TestCase("  mq1-c0a8012a-1ed2-abcd23  ", true)]
    [TestCase("ABCD23", false)]
    [TestCase("MQ1-C0A8012A-0000-ABCD23", false)]
    [TestCase("MQ1-7F000001-1ED2-ABCD23", false)]
    [TestCase("MQ1-FFFFFFFF-1ED2-ABCD23", false)]
    [TestCase("MQ1-C0A8012A-1ED2-ABCDI0", false)]
    public void InviteCarriesExactlyOneHostPortAndRoom(string text, bool valid)
    {
        Assert.That(RoomInvite.TryParse(text, out var invite), Is.EqualTo(valid));
        if (valid)
        {
            Assert.That(invite!.RelayUrl, Is.EqualTo("ws://192.168.1.42:7890"));
            Assert.That(invite.ToString(), Is.EqualTo("MQ1-C0A8012A-1ED2-ABCD23"));
        }
    }

    [Test]
    public void SuggestLanOverProxyAndLinkLocalInterfacesWithoutChangingExplicitInvites()
    {
        var tunnel = (IPAddress.Parse("198.18.0.0"), NetworkInterfaceType.Tunnel, true);
        var link = (IPAddress.Parse("169.254.1.2"), NetworkInterfaceType.Ethernet, false);
        var wifi = (IPAddress.Parse("192.168.1.2"), NetworkInterfaceType.Wireless80211, true);
        var vpn = (IPAddress.Parse("10.2.3.4"), NetworkInterfaceType.Tunnel, true);
        Assert.That(RoomInvite.SuggestAddress([tunnel, link, vpn, wifi]), Is.EqualTo("192.168.1.2"));
        Assert.That(RoomInvite.SuggestAddress([tunnel, link, vpn]), Is.EqualTo("10.2.3.4"));
        Assert.That(RoomInvite.SuggestAddress([tunnel, link]), Is.Empty);
        var manual = new RoomInvite(vpn.Item1, 38646, "ABCD23");
        Assert.That(RoomInvite.TryParse(manual.ToString(), out var parsed) && parsed == manual, Is.True);
    }

    [Test]
    public async Task CopiedInviteJoinsTheHostsLobbyThroughBothManagers()
    {
        var address = RoomInvite.DefaultAddress();
        if (address.Length == 0) Assert.Ignore("Requires a local non-loopback IPv4 address.");
        using var scope = new TestClient.RoomScope();
        var clock = new TestRelay(20, _ => TestRelay.Perfect);
        var host = new TestClient("房主", PartyRole.MainTank, 20, clock, true, 0, (0, 0), useRoomSockets: true);
        var guest = new TestClient("队友", PartyRole.OffTank, 20, clock, false, 0, (0, 0), useRoomSockets: true);
        async Task Until(Func<bool> ready)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (!ready())
            {
                await Task.Delay(10, timeout.Token);
                clock.AdvanceTo(clock.Now + .01);
                host.Frame(.01f);
                guest.Frame(.01f);
            }
        }
        try
        {
            int port;
            using (var listener = new TcpListener(IPAddress.Any, 0))
            {
                listener.Start();
                port = ((IPEndPoint)listener.LocalEndpoint).Port;
            }
            host.Do(() => Assert.That(host.Multiplayer.CreateRoom(address, port), Is.Null));
            await Until(() => host.Multiplayer.FullInvite != null);
            Assert.That(RoomInvite.TryParse(host.Multiplayer.FullInvite!, out var invite), Is.True);
            guest.Do(() => guest.Multiplayer.JoinRoom(invite!));
            await Until(() => guest.Multiplayer.EverHeardFromHost &&
                guest.Multiplayer.Session.Names.ContainsKey(guest.PeerId));
            Assert.That(host.Multiplayer.Session.NameOf(guest.PeerId), Is.EqualTo(guest.Name));
            Assert.That(guest.Multiplayer.Session.NameOf(host.PeerId), Is.EqualTo(host.Name));
            Assert.That(guest.Multiplayer.Session.ScenarioIndex, Is.EqualTo(host.Multiplayer.Session.ScenarioIndex));
        }
        finally
        {
            guest.Do(() => { guest.Multiplayer.Dispose(); guest.Game.Dispose(); });
            host.Do(() => { host.Multiplayer.Dispose(); host.Game.Dispose(); });
        }
    }

    [Test]
    public async Task HostAndGuestExchangeMessagesUsingTheCopiedInvite()
    {
        if (!IPAddress.TryParse(RoomInvite.DefaultAddress(), out var ip))
            Assert.Ignore("Requires a local non-loopback IPv4 interface for the advertised endpoint.");
        using var embedded = new EmbeddedRelay(new QuietLog());
        int port;
        using (var occupied = new TcpListener(IPAddress.Any, 0))
        {
            occupied.Start();
            port = ((IPEndPoint)occupied.LocalEndpoint).Port;
            Assert.That(embedded.Start(port), Is.Not.Null);
        }
        Assert.That(embedded.Start(port), Is.Null);
        var timeout = TimeSpan.FromSeconds(10);
        using var remoteHost = RelayClient.ForRoom(RelayWire.NewSecret());
        Assert.That(await remoteHost.ConnectAndHostAsync($"ws://{ip}:{port}").WaitAsync(timeout), Is.Null);
        using var host = RelayClient.ForRoom(RelayWire.NewSecret());
        var code = await host.ConnectAndHostAsync(embedded.LocalUrl).WaitAsync(timeout);
        Assert.That(code, Is.Not.Null);
        Assert.That(RoomInvite.TryParse(new RoomInvite(ip!, (ushort)port, code!).ToString(), out var invite), Is.True);
        var peerSecret = RelayWire.NewSecret();
        using var peer = RelayClient.ForRoom(peerSecret);
        var heardGuest = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
        var heardHost = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        host.MessageReceived += (m, _, _, sender) => { if (m is HelloMessage) heardGuest.TrySetResult(sender); };
        peer.MessageReceived += (m, fromHost, _, _) => { if (m is PingMessage) heardHost.TrySetResult(fromHost); };
        Exception? failure = null;
        peer.Disconnected += error => failure = error;
        await peer.ConnectAsync(invite!.RelayUrl, invite.Code).WaitAsync(timeout);
        Assert.That(peer.IsConnected, Is.True, failure?.Message ?? "Guest did not complete the room greeting.");
        await peer.SendAsync(new HelloMessage(RelayWire.PeerId(peerSecret), "队友", "1", "test"));
        Assert.That(await heardGuest.Task.WaitAsync(timeout), Is.EqualTo(RelayWire.PeerId(peerSecret)));
        await host.SendAsync(new PingMessage(1));
        Assert.That(await heardHost.Task.WaitAsync(timeout), Is.True);
        embedded.Stop();
        Assert.That(embedded.IsRunning, Is.False);
        Assert.That(embedded.Start(port), Is.Null);
        using var stale = RelayClient.ForRoom(RelayWire.NewSecret());
        Exception? rejected = null;
        stale.Disconnected += error => rejected = error;
        await stale.ConnectAsync(invite.RelayUrl, invite.Code).WaitAsync(timeout);
        Assert.That(stale.IsConnected, Is.False);
        Assert.That(rejected, Is.TypeOf<RelaySessionRejectedException>());
    }
}
