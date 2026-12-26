using System.Net;
using System.Net.Sockets;
using System.Reflection;
using AnoMech.Control;
using AnoMech.Core.Game.Party;
using AnoMech.Multiplayer;
using Dalamud.Plugin.Services;
using Moniqi.Control.Protocol;

namespace AnoMech.Tests;

[NonParallelizable]
public sealed class RoomIPv6Tests
{
    [TestCase("2606:4700:4700::1111", false)]
    [TestCase("fd42:1234::ba", true)]
    public void InvitationPreservesTheFullAddressAndBracketsOnlyTheWebSocketHost(string host, bool local)
    {
        var ip = IPAddress.Parse(host);
        Assert.That(RoomIPv6.TryParse($"[{host.ToUpperInvariant()}]", out var parsed), Is.True);
        Assert.That(parsed, Is.EqualTo(ip));
        Assert.That(RoomIPv6.UniqueLocal(ip), Is.EqualTo(local));
        var source = new RoomInvite(ip, 38646, "ABCD23");
        var text = source.ToString();
        Assert.That(text, Does.StartWith("MQ6-").And.Length.EqualTo(48));
        Assert.That(RoomInvite.TryParse($"  {text.ToLowerInvariant()}  ", out var result), Is.True);
        Assert.That(result, Is.EqualTo(source));
        Assert.That(result!.RelayUrl, Is.EqualTo($"ws://[{host}]:38646"));
        Assert.That(RoomInvite.TryParse(text.Replace("MQ6-", "MQ1-"), out _), Is.False);
        Assert.That(RoomInvite.TryParse(text.Replace("-96F6-", "-0000-"), out _), Is.False);
        Assert.That(RoomInvite.TryParse("MQ6-C0A8012A-1ED2-ABCD23", out _), Is.False);
    }

    [TestCase("::")]
    [TestCase("::1")]
    [TestCase("::ffff:192.168.1.10")]
    [TestCase("::ffff:127.0.0.1")]
    [TestCase("fe80::abcd")]
    [TestCase("fec0::123")]
    [TestCase("ff02::1")]
    [TestCase("2001:db8::1")]
    [TestCase("3fff:fff::1")]
    [TestCase("2001:2::8")]
    [TestCase("2001:20::a")]
    public void UnsafeOrReservedAddressCannotBecomeAnIPv6Invitation(string text)
    {
        var ip = IPAddress.Parse(text);
        Assert.That(RoomIPv6.TryParse(text, out _), Is.False);
        Assert.That(RoomInvite.TryParse(new RoomInvite(ip, 38646, "ABCD23").ToString(), out _), Is.False);
    }

    [TestCase("fd42:1234::1%3")]
    [TestCase("[fd42:1234::1]:5000")]
    [TestCase("fd42:1234::1/64")]
    [TestCase("192.168.1.1")]
    public void AddressFieldCannotSmuggleAnotherEndpoint(string text) =>
        Assert.That(RoomIPv6.TryParse(text, out _), Is.False);

    [Test]
    public void HostRejectsUnassignedAddressAndIPv4MappingOptionsBeforeListening()
    {
        var mp = new MultiplayerManager { LocalRoomIPv6Addresses = () => [] };
        Assert.That(mp.CreateRoom("fd42::5", 38646), Does.Contain("未分配"));
        Assert.That(mp.CreateRoom("fe80::a%1", 38646), Does.Contain("链路本地"));
        foreach (var mode in new[] { RoomPortMapping.Upnp, RoomPortMapping.Manual })
            Assert.That(mp.CreateRoom("fd42::5", 38646, new() { mode = mode, publicPort = 1234 }), Does.Contain("无需端口映射"));
        Assert.That(mp.Embedded.IsRunning, Is.False);
    }

    [Test]
    public async Task LosingTheChosenIPv6AddressHidesTheInviteWithoutSwitchingInterfaces()
    {
        if (!Socket.OSSupportsIPv6) Assert.Ignore("Requires IPv6 loopback.");
        using var scope = new TestClient.RoomScope();
        var clock = new TestRelay(1, _ => TestRelay.Perfect);
        var address = IPAddress.Parse("fd42::77");
        var assigned = new[] { address };
        var host = new TestClient("房主", PartyRole.MainTank, 1, clock, true, 0, (0, 0), localRoomIPv6Addresses: () => assigned);
        var mp = host.Multiplayer;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        async Task WaitForInvite(bool expected)
        {
            while ((mp.FullInvite != null) != expected)
            {
                host.Frame(.01f);
                await Task.Delay(5, timeout.Token);
            }
        }
        try
        {
            int port;
            using (var listener = new TcpListener(IPAddress.IPv6Loopback, 0))
            {
                listener.Start();
                port = ((IPEndPoint)listener.LocalEndpoint).Port;
            }
            host.Do(() => Assert.That(mp.CreateRoom(address.ToString(), port), Is.Null));
            var original = mp.FullInvite;
            Assert.That(original, Is.Not.Null);
            assigned = [IPAddress.Parse("fd42::88")];
            clock.AdvanceTo(30.1);
            await WaitForInvite(false);
            Assert.That(mp.RoomMappingDetail, Does.Contain("暂停分享"));
            Assert.That(PracticeFault.Prefix(mp.RoomMappingDetail), Is.SameAs(PracticeFault.Address6));
            Assert.That(mp.Embedded.IsRunning && mp.InSession, Is.True);
            assigned = [address];
            clock.AdvanceTo(60.2);
            await WaitForInvite(true);
            Assert.That(mp.FullInvite, Is.EqualTo(original));
            Assert.That(mp.RoomMappingDetail, Does.Contain("IPv6 直连"));
        }
        finally { host.Do(() => { mp.Dispose(); host.Game.Dispose(); }); }
    }

    [TestCase("2606:4700:4700::1111", "端口入站")]
    [TestCase("fd42:1234::5", "本地 IPv6")]
    public async Task IPv6RoomUsesOnlyIPv6AndCompletesBothLobbyHandshakes(string suggested, string hint)
    {
        if (!Socket.OSSupportsIPv6) Assert.Ignore("Requires IPv6 loopback.");
        using var scope = new TestClient.RoomScope();
        var clock = new TestRelay(20, _ => TestRelay.Perfect);
        var address = IPAddress.Parse(suggested);
        var host = new TestClient("房主", PartyRole.MainTank, 20, clock, true, 0, (0, 0),
            useRoomSockets: true, localRoomIPv6Addresses: () => [address]);
        var guest = new TestClient("队友", PartyRole.OffTank, 20, clock, false, 0, (0, 0), useRoomSockets: true);
        var mp = host.Multiplayer;
        var previous = Plugin.ClientState;
        GameRuntimeControlAdapter control = null!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        async Task Until(Func<bool> ready)
        {
            while (!ready())
            {
                clock.AdvanceTo(clock.Now + .01);
                host.Frame(.01f);
                guest.Frame(.01f);
                await Task.Delay(5, timeout.Token);
            }
        }
        try
        {
            DalamudServices.Install(nameof(Plugin.ClientState), DispatchProxy.Create<IClientState, LiveSeatAiTests.LoggedIn>());
            int port;
            using (var listener = new TcpListener(IPAddress.IPv6Loopback, 0))
            {
                listener.Start();
                port = ((IPEndPoint)listener.LocalEndpoint).Port;
            }
            host.Do(() =>
            {
                control = new GameRuntimeControlAdapter(host.Game, new DutyRegistry(), startRoom: (_, _) => Assert.Fail("Unexpected start"));
                Assert.Throws<InvalidOperationException>(() => control.Begin(new ControlCommand { action = "createRoom", playerAlias = host.Name,
                    roomOptions = new RoomOptions { address = suggested, port = port } },
                    _ => Assert.Fail("The desktop must not open a legacy IPv6 room.")));
                Assert.That(mp.InSession, Is.False);
                // Exercise the retained legacy transport independently of the LAN-only desktop.
                Assert.That(mp.CreateRoom(suggested, port), Is.Null);
            });
            await Until(() => mp.FullInvite != null);
            Assert.That(mp.Embedded.LocalUrl, Is.EqualTo($"ws://[::1]:{port}"));
            Assert.That(mp.RoomMappingDetail, Does.Contain(hint));
            Assert.That(RoomInvite.TryParse(mp.FullInvite!, out var invite), Is.True);
            Assert.That(invite!.Address, Is.EqualTo(address));
            Assert.That(invite.Port, Is.EqualTo(port));
            // Reserving this port independently on IPv4 proves the IPv6 room is not dual stack.
            using var v4 = new TcpListener(IPAddress.Loopback, port);
            v4.Start();
            // Only the advertised address is substituted. No packets leave this computer.
            guest.Do(() => guest.Multiplayer.JoinRoom(invite with { Address = IPAddress.IPv6Loopback }));
            await Until(() => guest.Multiplayer.EverHeardFromHost && guest.Multiplayer.Session.Names.ContainsKey(guest.PeerId));
            Assert.That(mp.Session.NameOf(guest.PeerId), Is.EqualTo(guest.Name));
            Assert.That(guest.Multiplayer.Session.NameOf(host.PeerId), Is.EqualTo(host.Name));
            host.Do(() => control.Begin(new ControlCommand { action = "leaveRoom" },
                result => Assert.That(result.Succeeded, Is.True)));
            Assert.That(mp.FullInvite, Is.Null);
            Assert.That(mp.RoomMappingDetail, Is.Null);
            Assert.That(mp.Embedded.IsRunning, Is.False);
            using var rebound = new TcpListener(IPAddress.IPv6Loopback, port);
            rebound.Start();
        }
        finally
        {
            DalamudServices.Install(nameof(Plugin.ClientState), previous!);
            guest.Do(() => { guest.Multiplayer.Dispose(); guest.Game.Dispose(); });
            host.Do(() => { mp.Dispose(); host.Game.Dispose(); });
        }
    }
}
