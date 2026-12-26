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
public sealed class RoomPortMappingTests
{
    private const string Lan = "192.168.5.70";
    // Only data for the fake gateway and invitation parser. No public address is dialled.
    private const string Wan = "8.8.4.4";
    private const int ExternalPort = 41012;
    private static readonly IPEndPoint Local = new(IPAddress.Parse(Lan), 38646);
    private static RoomPortMapping Automatic(int port = ExternalPort) => new() { mode = RoomPortMapping.Upnp, publicPort = port };
    private static RoomPortMapping Manual(int port = ExternalPort) => new() { mode = RoomPortMapping.Manual, publicPort = port, publicAddress = Wan };

    private sealed class Router : IRoomGateway
    {
        internal IPAddress Address = IPAddress.Parse(Wan);
        internal RoomForward? Rule;
        internal int Adds, Deletes, Searches, LastPort;
        internal readonly List<string> Operations = [];
        internal int? LeaseOverride;
        internal bool LoseAddResponse, FailDeletion, IgnoreDeletion, Offline;
        internal readonly TaskCompletionSource Added = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly TaskCompletionSource Disposed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource? AllowAdd;
        internal Task<IRoomGateway> Discover(IPAddress ip, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Interlocked.Increment(ref Searches);
            return Task.FromResult<IRoomGateway>(this);
        }
        public Task<IPAddress> ExternalAddressAsync(CancellationToken token) =>
            Offline ? throw new HttpRequestException() : Task.FromResult(Address);
        public Task<RoomForward?> ReadAsync(int port, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return Task.FromResult(Rule);
        }
        public async Task AddAsync(int port, RoomForward rule, CancellationToken token)
        {
            LastPort = port;
            Interlocked.Increment(ref Adds);
            Operations.Add("add " + rule.Description);
            Added.TrySetResult();
            if (AllowAdd != null) await AllowAdd.Task.WaitAsync(token);
            Rule = rule with { Seconds = LeaseOverride ?? rule.Seconds };
            if (LoseAddResponse) throw new OperationCanceledException();
        }
        public Task DeleteAsync(int port, CancellationToken token)
        {
            if (FailDeletion) throw new HttpRequestException();
            Operations.Add("delete " + Rule?.Description);
            Interlocked.Increment(ref Deletes);
            LastPort = port;
            if (!IgnoreDeletion) Rule = null;
            return Task.CompletedTask;
        }
        public void Dispose() => Disposed.TrySetResult();
    }

    private static async Task Until(Func<bool> ready, Action tick)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        while (!ready())
        {
            tick();
            await Task.Delay(5, timeout.Token);
        }
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Any, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    [TestCase("10.0.0.2")]
    [TestCase("172.31.7.9")]
    [TestCase("192.168.1.2")]
    [TestCase("100.64.0.1")]
    [TestCase("100.127.255.254")]
    [TestCase("169.254.0.2")]
    [TestCase("127.0.0.1")]
    [TestCase("192.0.2.1")]
    [TestCase("198.18.1.7")]
    [TestCase("203.0.113.1")]
    [TestCase("224.0.0.1")]
    [TestCase("::ffff:8.8.4.4")]
    [TestCase("0.0.0.0")]
    public void NonPublicWanIsRejectedBeforeAnyRuleIsWritten(string address)
    {
        Assert.That(RoomInvite.PublicIPv4(IPAddress.Parse(address)), Is.False);
        var manager = new MultiplayerManager();
        var manual = Manual();
        manual.publicAddress = address;
        Assert.That(manager.CreateRoom(Lan, Local.Port, manual), Does.Contain("公网 IPv4"));
        Assert.That(manager.Embedded.IsRunning, Is.False);
    }

    [Test]
    public void InvalidOptionsNeverOpenAListener()
    {
        var manager = new MultiplayerManager();
        foreach (var options in new[] { Manual(-1), Manual(65536), Automatic(0), new RoomPortMapping { mode = "unknown", publicPort = 45 } })
            Assert.That(manager.CreateRoom(Lan, Local.Port, options), Is.Not.Null);
        Assert.That(manager.CreateRoom("123", Local.Port, Automatic()), Is.Not.Null);
        Assert.That(manager.Embedded.IsRunning, Is.False);
    }

    [Test]
    public async Task RenewsOnlyOurRuleAndPublishesChangedWan()
    {
        var router = new Router { LeaseOverride = 120 };
        var lease = new RoomPortLease(Local, ExternalPort, router.Discover);
        await Until(() => lease.PublicEndpoint != null, () => lease.Tick(0));
        Assert.That(router.Searches, Is.EqualTo(1));
        Assert.That(router.Rule!.Description, Does.StartWith("Moniqi-"));
        Assert.That(router.Rule.Local, Is.EqualTo(Local));
        Assert.That(router.LastPort, Is.EqualTo(ExternalPort));
        var tag = router.Rule.Description;
        Assert.That(lease.Tick(59999), Is.False);
        Assert.That(router.Adds, Is.EqualTo(1));
        router.Address = IPAddress.Parse("9.9.9.9");
        await Until(() => lease.PublicEndpoint?.Address.Equals(router.Address) == true, () => lease.Tick(60000));
        Assert.That(router.Adds, Is.EqualTo(2));
        Assert.That(router.Rule.Description, Is.EqualTo(tag));
        Assert.That(await lease.StopAsync(), Is.True);
        Assert.That(router.Rule, Is.Null);
        Assert.That(router.Deletes, Is.EqualTo(1));
    }

    [Test]
    public async Task ExpiryWhileRenewalIsBlockedSuppressesInvite()
    {
        var router = new Router();
        var lease = new RoomPortLease(Local, ExternalPort, router.Discover);
        await Until(() => lease.EverMapped, () => lease.Tick(0));
        router.AllowAdd = new();
        lease.Tick(600001);
        Assert.That(lease.PublicEndpoint, Is.Null);
        router.AllowAdd.SetResult();
        await Until(() => lease.PublicEndpoint != null, () => lease.Tick(600010));
        Assert.That(await lease.StopAsync(), Is.True);
    }

    [Test]
    public async Task RouterOutagePausesSharingThenRecoversAndDetectsChangedAddress()
    {
        var router = new Router();
        var lease = new RoomPortLease(Local, ExternalPort, router.Discover);
        await Until(() => lease.EverMapped, () => lease.Tick(0));
        router.Offline = true;
        await Until(() => lease.PublicEndpoint == null, () => lease.Tick(300000));
        Assert.That(lease.Error, Is.Null);
        Assert.That(router.Deletes, Is.Zero);
        Assert.That(lease.Tick(304999), Is.False);
        router.Offline = false;
        router.Address = IPAddress.Parse("9.9.9.9");
        await Until(() => lease.PublicEndpoint != null, () => lease.Tick(305000));
        Assert.That(lease.PublicEndpoint!.Address, Is.EqualTo(router.Address));
        Assert.That(lease.AddressChanged, Is.True);
        Assert.That(router.Adds, Is.EqualTo(2));
        Assert.That(await lease.StopAsync(), Is.True);
    }

    [Test]
    public async Task LostRenewalKeepsTheExistingRoomAndRemovesItsInvalidInvitation()
    {
        using var scope = new TestClient.RoomScope();
        var router = new Router { LeaseOverride = 30 };
        var clock = new TestRelay(1, _ => TestRelay.Perfect);
        var host = new TestClient("房主", PartyRole.MainTank, 1, clock, true, 0, (0, 0), discoverRoomGateway: router.Discover);
        var mp = host.Multiplayer;
        try
        {
            host.Do(() => Assert.That(mp.CreateRoom(Lan, FreePort(), Automatic()), Is.Null));
            await Until(() => mp.FullInvite != null, () => host.Frame(.01f));
            var original = mp.SessionCode;
            router.Address = IPAddress.Parse("100.80.0.1");
            clock.AdvanceTo(15.1);
            await Until(() => mp.FullInvite == null, () => host.Frame(.01f));
            Assert.That(mp.RoomMappingDetail, Does.Contain("映射已中断"));
            Assert.That(PracticeFault.Prefix(mp.RoomMappingDetail), Is.SameAs(PracticeFault.Renewal));
            Assert.That(mp.SessionCode, Is.EqualTo(original));
            Assert.That(mp.IsConnected && mp.Embedded.IsRunning, Is.True);
            await router.Disposed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.That(router.Deletes, Is.EqualTo(1));
        }
        finally { host.Do(() => { mp.Dispose(); host.Game.Dispose(); }); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task ExistingOrReplacedRulesAreNeverOverwrittenOrDeleted(bool replace)
    {
        var router = new Router();
        var lease = new RoomPortLease(Local, ExternalPort, router.Discover);
        if (replace) await Until(() => lease.EverMapped, () => lease.Tick(0));
        var existing = router.Rule = new RoomForward(Local, "other app", 0);
        await Until(() => lease.Error != null, () => lease.Tick(300001));
        Assert.That(lease.Error, Does.Contain("已有"));
        Assert.That(lease.PublicEndpoint, Is.Null);
        await lease.StopAsync();
        Assert.That(router.Adds, Is.EqualTo(replace ? 1 : 0));
        Assert.That(router.Deletes, Is.Zero);
        Assert.That(router.Rule, Is.SameAs(existing));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task UnverifiedAddOrPermanentGrantIsRolledBack(bool lostResponse)
    {
        var router = new Router { LoseAddResponse = lostResponse, LeaseOverride = lostResponse ? null : 0 };
        var lease = new RoomPortLease(Local, ExternalPort, router.Discover);
        await Until(() => lease.Error != null, () => lease.Tick(0));
        Assert.That(lease.PublicEndpoint, Is.Null);
        Assert.That(await lease.StopAsync(), Is.True);
        Assert.That(router.Deletes, Is.EqualTo(1));
        Assert.That(router.Rule, Is.Null);
    }

    [Test]
    public async Task LateAddAfterLeaveCannotReplaceNewLanInvite()
    {
        using var scope = new TestClient.RoomScope();
        var router = new Router { AllowAdd = new() };
        var clock = new TestRelay(1, _ => TestRelay.Perfect);
        var host = new TestClient("房主", PartyRole.MainTank, 1, clock, true, 0, (0, 0), discoverRoomGateway: router.Discover);
        var mp = host.Multiplayer;
        try
        {
            var originalPort = FreePort();
            host.Do(() => Assert.That(mp.CreateRoom(Lan, originalPort, Automatic()), Is.Null));
            host.Frame(.01f);
            await router.Added.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.That(mp.PreparingRoomMapping, Is.True);
            Assert.That(mp.FullInvite, Is.Null);
            var lanPort = FreePort();
            host.Do(mp.LeaveSession);
            host.Do(() => Assert.That(mp.CreateRoom(Lan, originalPort), Does.Contain("清理")));
            Assert.That(mp.Embedded.IsRunning, Is.False);
            host.Do(() => Assert.That(mp.CreateRoom(Lan, lanPort), Is.Null));
            router.AllowAdd.SetResult();
            await router.Disposed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            host.Frame(.01f);
            Assert.That(router.Deletes, Is.EqualTo(1));
            Assert.That(mp.RoomMappingDetail, Is.Null);
            Assert.That(RoomInvite.TryParse(mp.FullInvite!, out var invite), Is.True);
            Assert.That(invite!.Address.ToString(), Is.EqualTo(Lan));
            Assert.That(invite.Port, Is.EqualTo(lanPort));
            host.Do(mp.LeaveSession);
            host.Do(() => Assert.That(mp.CreateRoom(Lan, originalPort), Is.Null));
            Assert.That(mp.Embedded.Port, Is.EqualTo(originalPort));
        }
        finally { router.AllowAdd.TrySetResult(); host.Do(() => { mp.Dispose(); host.Game.Dispose(); }); }
    }

    [Test]
    public async Task RecreatingOnTheSamePortsWaitsForLateAddAndOwnershipCheckedCleanup()
    {
        using var scope = new TestClient.RoomScope();
        var router = new Router { AllowAdd = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var host = new TestClient("房主", PartyRole.MainTank, 1, new TestRelay(1, _ => TestRelay.Perfect), true, 0,
            (0, 0), discoverRoomGateway: router.Discover);
        var mp = host.Multiplayer;
        var localPort = FreePort();
        void Create() => host.Do(() => Assert.That(mp.CreateRoom(Lan, localPort, Automatic()), Is.Null));
        try
        {
            Create();
            host.Frame(.01f);
            await router.Added.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var first = router.Operations.Single()["add ".Length..];
            host.Do(mp.LeaveSession);
            // Cancelling a room still queued behind the first one must not lose its cleanup task.
            Create();
            host.Frame(.01f);
            host.Do(mp.LeaveSession);
            Create();
            host.Frame(.01f);
            Assert.That(mp.PreparingRoomMapping, Is.True);
            Assert.That(mp.FullInvite, Is.Null);
            Assert.That(router.Searches, Is.EqualTo(1));
            router.AllowAdd.SetResult();
            await Until(() => mp.FullInvite != null, () => host.Frame(.01f));
            var second = router.Rule!.Description;
            Assert.That(second, Is.Not.EqualTo(first));
            Assert.That(router.Searches, Is.EqualTo(2));
            Assert.That(router.Operations, Is.EqualTo(new[] { "add " + first, "delete " + first, "add " + second }));
            host.Do(mp.LeaveSession);
            await Until(() => router.Rule == null, () => host.Frame(.01f));
            Assert.That(router.Deletes, Is.EqualTo(2));
            Assert.That(router.Operations.Last(), Is.EqualTo("delete " + second));
            Assert.That(mp.FullInvite, Is.Null);
        }
        finally { router.AllowAdd.TrySetResult(); host.Do(() => { mp.Dispose(); host.Game.Dispose(); }); }
    }

    [Test]
    public async Task SharedWanReturnsHostToSetupWithoutPublishingALanInvite()
    {
        using var scope = new TestClient.RoomScope();
        var router = new Router { Address = IPAddress.Parse("100.70.0.8") };
        var host = new TestClient("房主", PartyRole.MainTank, 1, new TestRelay(1, _ => TestRelay.Perfect), true, 0,
            (0, 0), discoverRoomGateway: router.Discover);
        var mp = host.Multiplayer;
        try
        {
            host.Do(() => Assert.That(mp.CreateRoom(Lan, FreePort(), Automatic()), Is.Null));
            await Until(() => !mp.InSession, () => { Assert.That(mp.FullInvite, Is.Null); host.Frame(.01f); });
            Assert.That(mp.ConnectionError, Does.Contain("CGNAT"));
            Assert.That(PracticeFault.Prefix(mp.ConnectionError), Is.SameAs(PracticeFault.Mapping));
            Assert.That(mp.Embedded.IsRunning, Is.False);
            Assert.That(router.Adds, Is.Zero);
            Assert.That(router.Deletes, Is.Zero);
        }
        finally { host.Do(() => { mp.Dispose(); host.Game.Dispose(); }); }
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task FailedDeleteIsReportedWithoutBlockingLeave(bool throws)
    {
        using var scope = new TestClient.RoomScope();
        var router = new Router { FailDeletion = throws, IgnoreDeletion = !throws };
        var host = new TestClient("房主", PartyRole.MainTank, 1, new TestRelay(1, _ => TestRelay.Perfect), true, 0,
            (0, 0), discoverRoomGateway: router.Discover);
        var mp = host.Multiplayer;
        try
        {
            host.Do(() => Assert.That(mp.CreateRoom(Lan, FreePort(), Automatic()), Is.Null));
            await Until(() => mp.FullInvite != null, () => host.Frame(.01f));
            host.Do(mp.LeaveSession);
            Assert.That(mp.FullInvite, Is.Null);
            Assert.That(mp.Embedded.IsRunning, Is.False);
            await Until(() => mp.RoomMappingDetail != null, () => host.Frame(.01f));
            Assert.That(mp.RoomMappingDetail, Does.Contain("未能确认"));
            Assert.That(PracticeFault.Prefix(mp.RoomMappingDetail), Is.SameAs(PracticeFault.Cleanup));
        }
        finally { host.Do(() => { mp.Dispose(); host.Game.Dispose(); }); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task PublicInvitationUsesExternalPortAcrossALocalTcpForwarder(bool automatic)
    {
        using var scope = new TestClient.RoomScope();
        using var outer = new TcpListener(IPAddress.Loopback, 0);
        outer.Start();
        var externalPort = ((IPEndPoint)outer.LocalEndpoint).Port;
        var innerPort = FreePort();
        var clock = new TestRelay(20, _ => TestRelay.Perfect);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var device = automatic ? new UpnpRoomGatewayTests.LoopbackGateway(externalPort) : null;
        var serving = device?.ServeAsync(8, limit.Token) ?? Task.CompletedTask;
        var discoveries = 0;
        Task<IRoomGateway> Discover(IPAddress local, CancellationToken token)
        {
            Interlocked.Increment(ref discoveries);
            Assert.That(local.ToString(), Is.EqualTo(Lan));
            return device!.Discover(local, token);
        }
        var host = new TestClient("房主", PartyRole.MainTank, 20, clock, true, 0, (0, 0), useRoomSockets: true, discoverRoomGateway: Discover);
        var guest = new TestClient("队友", PartyRole.OffTank, 20, clock, false, 0, (0, 0), useRoomSockets: true);
        var mp = host.Multiplayer;
        var previousClientState = Plugin.ClientState;
        GameRuntimeControlAdapter controls = null!;
        void Pump()
        {
            if (serving.IsFaulted) serving.GetAwaiter().GetResult();
            clock.AdvanceTo(clock.Now + .01);
            host.Frame(.01f);
            guest.Frame(.01f);
        }
        try
        {
            DalamudServices.Install(nameof(Plugin.ClientState), DispatchProxy.Create<IClientState, LiveSeatAiTests.LoggedIn>());
            host.Do(() =>
            {
                controls = new GameRuntimeControlAdapter(host.Game, new DutyRegistry(), startRoom: (_, _) => Assert.Fail("Unexpected start"));
                var mapping = automatic ? Automatic(externalPort) : Manual(externalPort);
                Assert.Throws<InvalidOperationException>(() => controls.Begin(new ControlCommand { action = "createRoom", playerAlias = host.Name,
                    roomOptions = new RoomOptions { address = Lan, port = innerPort, portMapping = mapping } },
                    _ => Assert.Fail("The desktop must not open a gateway mapping.")));
                Assert.That(mp.InSession, Is.False);
                Assert.That(discoveries, Is.Zero);
                // Keep the legacy gateway and teardown checks below the LAN-only desktop boundary.
                Assert.That(mp.CreateRoom(Lan, innerPort, mapping), Is.Null);
                if (automatic)
                {
                    Assert.That(mp.FullInvite, Is.Null);
                    Assert.Throws<InvalidOperationException>(() => controls.Begin(new ControlCommand { action = "roomStart" }, _ => { }));
                }
            });
            await Until(() => mp.FullInvite != null, Pump);
            Assert.That(RoomInvite.TryParse(mp.FullInvite!, out var invite), Is.True);
            Assert.That(invite!.Address.ToString(), Is.EqualTo(Wan));
            Assert.That(invite.Port, Is.EqualTo(externalPort).And.Not.EqualTo(innerPort));
            Assert.That(mp.Embedded.Port, Is.EqualTo(innerPort));
            Assert.That(mp.RoomMappingDetail, Does.Contain($"{Wan}:{externalPort}").And.Contain($"{Lan}:{innerPort}"));
            Assert.That(discoveries, Is.EqualTo(automatic ? 1 : 0));
            if (automatic)
            {
                Assert.That(device!.Rule!.Element("NewInternalClient")!.Value, Is.EqualTo(Lan));
                Assert.That((int)device.Rule.Element("NewInternalPort")!, Is.EqualTo(innerPort));
                Assert.That((int)device.Rule.Element("NewLeaseDuration")!, Is.EqualTo(RoomPortLease.LeaseSeconds));
                Assert.That(device.Rule.Element("NewPortMappingDescription")!.Value, Does.StartWith("Moniqi-"));
            }
            // Substitute only the WAN address. The real peer still uses the decoded port,
            // session code, WebSocket upgrade, relay greeting and host lobby messages.
            guest.Do(() => guest.Multiplayer.JoinRoom(invite with { Address = IPAddress.Loopback }));
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var incoming = await outer.AcceptTcpClientAsync(timeout.Token);
            using var inner = new TcpClient();
            await inner.ConnectAsync(IPAddress.Loopback, innerPort, timeout.Token);
            var a = incoming.GetStream();
            var b = inner.GetStream();
            var forward = a.CopyToAsync(b, timeout.Token);
            var backward = b.CopyToAsync(a, timeout.Token);
            await Until(() => guest.Multiplayer.EverHeardFromHost && guest.Multiplayer.Session.Names.ContainsKey(guest.PeerId), Pump);
            Assert.That(mp.Session.NameOf(guest.PeerId), Is.EqualTo(guest.Name));
            Assert.That(guest.Multiplayer.Session.NameOf(host.PeerId), Is.EqualTo(host.Name));
            host.Do(() => controls.Begin(new ControlCommand { action = "leaveRoom" }, result => Assert.That(result.Succeeded, Is.True)));
            await serving;
            if (automatic)
            {
                Assert.That(device!.Rule, Is.Null);
                Assert.That(device.Actions, Is.EqualTo(new[] { "GetExternalIPAddress", "GetSpecificPortMappingEntry",
                    "AddPortMapping", "GetSpecificPortMappingEntry", "GetSpecificPortMappingEntry", "DeletePortMapping",
                    "GetSpecificPortMappingEntry" }));
            }
            Assert.That(discoveries, Is.EqualTo(automatic ? 1 : 0));
            timeout.Cancel();
            try { await Task.WhenAll(forward, backward); }
            catch (Exception e) when (e is OperationCanceledException or IOException) { }
        }
        finally
        {
            limit.Cancel();
            DalamudServices.Install(nameof(Plugin.ClientState), previousClientState!);
            guest.Do(() => { guest.Multiplayer.Dispose(); guest.Game.Dispose(); });
            host.Do(() => { mp.Dispose(); host.Game.Dispose(); });
        }
    }
}
