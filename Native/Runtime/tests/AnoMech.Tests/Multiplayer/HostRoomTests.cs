using System.Net;
using System.Net.Sockets;
using AnoMech.Multiplayer;
using AnoMech.Network;

namespace AnoMech.Tests;

public sealed class HostRoomTests
{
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
        using var remoteHost = new RelayClient(RelayWire.NewSecret());
        Assert.That(await remoteHost.ConnectAndHostAsync($"ws://{ip}:{port}").WaitAsync(timeout), Is.Null);
        using var host = new RelayClient(RelayWire.NewSecret());
        var code = await host.ConnectAndHostAsync(embedded.LocalUrl).WaitAsync(timeout);
        Assert.That(code, Is.Not.Null);
        Assert.That(RoomInvite.TryParse(new RoomInvite(ip!, (ushort)port, code!).ToString(), out var invite), Is.True);
        var peerSecret = RelayWire.NewSecret();
        using var peer = new RelayClient(peerSecret);
        var heardGuest = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
        var heardHost = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        host.MessageReceived += (m, _, _, sender) => { if (m is HelloMessage) heardGuest.TrySetResult(sender); };
        peer.MessageReceived += (m, fromHost, _, _) => { if (m is PingMessage) heardHost.TrySetResult(fromHost); };
        await peer.ConnectAsync(invite!.RelayUrl, invite.Code).WaitAsync(timeout);
        await peer.SendAsync(new HelloMessage(RelayWire.PeerId(peerSecret), "队友", "1", "test"));
        Assert.That(await heardGuest.Task.WaitAsync(timeout), Is.EqualTo(RelayWire.PeerId(peerSecret)));
        await host.SendAsync(new PingMessage(1));
        Assert.That(await heardHost.Task.WaitAsync(timeout), Is.True);
        embedded.Stop();
        Assert.That(embedded.IsRunning, Is.False);
        Assert.That(embedded.Start(port), Is.Null);
        using var stale = new RelayClient(RelayWire.NewSecret());
        await stale.ConnectAsync(invite.RelayUrl, invite.Code).WaitAsync(timeout);
        Assert.That(stale.IsConnected, Is.False);
    }
}
