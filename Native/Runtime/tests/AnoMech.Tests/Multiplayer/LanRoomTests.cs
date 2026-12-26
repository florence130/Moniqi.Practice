using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;
using AnoMech.Core.Game.Party;
using AnoMech.Multiplayer;
using AnoMech.Network;

namespace AnoMech.Tests;

public sealed class LanRoomTests
{
    [Test]
    public void LatePongCannotTrimTheNewConnectionLog()
    {
        var host = new SessionStream(Guid.NewGuid(), true, 41, () => 0);
        var peer = Guid.NewGuid();
        host.Hello(peer, 43, -1);
        host.Number(new GamePacketsMessage([]));
        host.Pong(peer, 42, 0, 1);
        host.Pong(peer, 43, 0, 10);
        Assert.That(host.Logged, Is.EqualTo(1));
        host.Pong(peer, 43, 0, 1);
        Assert.That(host.Logged, Is.Zero);
    }

    [Test]
    public void ChangingAdaptersSuspendsInvitesWithoutMovingTheRoom()
    {
        using var scope = new TestClient.RoomScope();
        var time = new TestRelay(20, _ => TestRelay.Perfect);
        var client = new TestClient("Host", PartyRole.MainTank, 20, time, true, 0, (0, 0), true, true);
        var address = "26.10.0.8";
        var manager = new MultiplayerManager
        {
            Time = time.Time,
            LanAddressPresent = ip => ip.ToString() == address
        };
        void Await(Func<bool> condition)
        {
            for (var i = 0; i < 1500 && !condition(); i++)
            {
                client.Do(() => { client.Fake.Framework.RunPending(); manager.Tick(.01f); });
                Thread.Sleep(2);
            }
            Assert.That(condition(), Is.True);
        }
        try
        {
            client.Do(() => manager.HostLan(new(IPAddress.Loopback, 0)));
            Await(() => manager.FullInvite != null);
            var old = manager.FullInvite;
            time.AdvanceTo(31);
            Await(() => manager.FullInvite == null);
            Assert.That(manager.IsConnected, Is.True);
            Assert.That(manager.RoomMappingDetail, Does.Contain("暂停分享"));
            address = IPAddress.Loopback.ToString();
            time.AdvanceTo(62);
            Await(() => manager.FullInvite != null);
            Assert.That(manager.FullInvite, Is.EqualTo(old));
        }
        finally { client.Do(manager.Dispose); }
    }

    [TestCase("26.14.9.28")]
    [TestCase("192.168.8.5")]
    [TestCase("198.18.0.7")]
    public void TicketsPreserveVirtualAddressesAndRejectOtherRoomFormats(string address)
    {
        var host = new LanInvite(new(IPAddress.Parse(address), 7890), new byte[16], new byte[32]);
        var text = host.Encode();
        Assert.That(LanInvite.TryParse(" " + text.ToLowerInvariant() + " ", out var parsed), Is.True);
        Assert.That(parsed!.Encode(), Is.EqualTo(text));
        foreach (var invalid in new[] { "ABC234", text[..^1], text + "0", text.Replace("1ED2", "0000"),
            text.Replace(text.Substring(5, 8), "7F000001"), text.Replace("MQL1", "MQ1"), text[..^1] + "Q" })
            Assert.That(LanInvite.TryParse(invalid, out _), Is.False);
    }

    [Test]
    public async Task SevenDirectGuestsPreserveOrderAndReconnectWithoutASecondSeat()
    {
        var hostKey = RelayWire.NewSecret();
        using var host = new LanRoomConnection(new(IPAddress.Loopback, 0), hostKey);
        var failures = new ConcurrentQueue<Exception>();
        host.HandshakeFailed += failures.Enqueue;
        var received = Channel.CreateUnbounded<(Guid Peer, uint Link, MpMessage Message)>();
        host.MessageReceived += (message, _, number, peer) => received.Writer.TryWrite((peer, number, message));
        var code = await host.ConnectAndHostAsync("");
        Assert.That(code, Is.Not.Null);
        var ticket = host.Invite!;
        var keys = Enumerable.Range(0, 7).Select(_ => RelayWire.NewSecret()).ToArray();
        var guests = keys.Select(key => new LanRoomConnection(ticket.Endpoint, key, ticket)).ToArray();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            var queues = guests.Select(_ => Channel.CreateUnbounded<long>()).ToArray();
            for (var i = 0; i < guests.Length; i++)
            {
                var queue = queues[i];
                guests[i].Disconnected += error => { if (error != null) failures.Enqueue(error); };
                guests[i].MessageReceived += (message, source, _, id) =>
                {
                    if (source && id == RelayWire.PeerId(hostKey)) queue.Writer.TryWrite(message.Seq);
                };
            }
            await Task.WhenAll(guests.Select(guest => guest.ConnectAsync("", code!)));
            Assert.That(guests.All(guest => guest.IsConnected && guest.IsEncrypted), Is.True, failures.FirstOrDefault()?.ToString());
            for (var i = 0; i < guests.Length; i++)
                await guests[i].SendAsync(new HelloMessage(RelayWire.PeerId(keys[i]), "guest", "1", "check"));
            var senders = new Dictionary<Guid, uint>();
            for (var i = 0; i < guests.Length; i++)
            {
                var row = await received.Reader.ReadAsync(deadline.Token);
                Assert.That(((HelloMessage)row.Message).PeerId, Is.EqualTo(row.Peer));
                senders.Add(row.Peer, row.Link);
            }
            for (var i = 1; i <= 120; i++) await host.SendAsync(new GamePacketsMessage([]) { Seq = i });
            foreach (var queue in queues)
                for (var i = 1; i <= 120; i++) Assert.That(await queue.Reader.ReadAsync(deadline.Token), Is.EqualTo(i));
            using var extra = new LanRoomConnection(ticket.Endpoint, RelayWire.NewSecret(), ticket);
            await extra.ConnectAsync("", code!);
            Assert.That(extra.IsConnected, Is.False);
            var first = RelayWire.PeerId(keys[0]);
            using var resumed = new LanRoomConnection(ticket.Endpoint, keys[0], ticket);
            await resumed.ConnectAsync("", code!);
            await resumed.SendAsync(new HelloMessage(first, "guest", "1", "check"));
            var again = await received.Reader.ReadAsync(deadline.Token);
            Assert.That(again.Peer, Is.EqualTo(first));
            Assert.That(again.Link, Is.GreaterThan(senders[first]));
            Assert.That(host.IsConnected, Is.True);
            var replacements = keys.Skip(1).Take(3).Select(key => new LanRoomConnection(ticket.Endpoint, key, ticket)).ToArray();
            try
            {
                await Task.WhenAll(replacements.Select(guest => guest.ConnectAsync("", code!)));
                for (var i = 0; i < replacements.Length; i++)
                    await replacements[i].SendAsync(new HelloMessage(RelayWire.PeerId(keys[i + 1]), "guest", "1", "check"));
                var restored = new HashSet<Guid>();
                foreach (var _ in replacements)
                {
                    var resumedPeer = await received.Reader.ReadAsync(deadline.Token);
                    Assert.That(resumedPeer.Link, Is.GreaterThan(senders[resumedPeer.Peer]));
                    restored.Add(resumedPeer.Peer);
                }
                Assert.That(restored.Count, Is.EqualTo(3));
                await host.SendFrameAsync(new(new GamePacketsMessage([]) { Seq = 121 }), RelayWire.PeerId(keys[4]));
                await host.SendAsync(new GamePacketsMessage([]) { Seq = 122 });
                Assert.That(await queues[4].Reader.ReadAsync(deadline.Token), Is.EqualTo(121));
                Assert.That(await queues[4].Reader.ReadAsync(deadline.Token), Is.EqualTo(122));
                Assert.That(await queues[5].Reader.ReadAsync(deadline.Token), Is.EqualTo(122));
            }
            finally { foreach (var replacement in replacements) replacement.Dispose(); }
        }
        finally { foreach (var guest in guests) guest.Dispose(); }
    }

    [Test]
    public async Task RunningRoomReservesEachOriginalStreamBeforeReplacingASocket()
    {
        using var host = new LanRoomConnection(new(IPAddress.Loopback, 0), RelayWire.NewSecret());
        var code = await host.ConnectAndHostAsync("");
        var invite = host.Invite!;
        var credential = invite.GuestCredential(RelayWire.NewSecret());
        var id = RelayWire.PeerId(credential);
        using var original = new LanRoomConnection(invite.Endpoint, credential, invite, 42);
        await original.ConnectAsync("", code!);
        Assert.That(original.IsConnected, Is.True);
        host.LimitToPull([new(id, 42, 0)]);
        using var restarted = new LanRoomConnection(invite.Endpoint, credential, invite, 77);
        Exception? refusal = null;
        restarted.Disconnected += error => refusal = error;
        await restarted.ConnectAsync("", code!);
        Assert.That(refusal, Is.TypeOf<RelaySessionRejectedException>());
        Assert.That(refusal!.Message, Is.EqualTo("pull in progress"));
        var delivered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.MessageReceived += (_, _, _, _) => delivered.TrySetResult();
        await original.SendAsync(new HelloMessage(id, "guest", "1", "check", StreamEpoch: 42));
        await delivered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        using var recovered = new LanRoomConnection(invite.Endpoint, credential, invite, 42);
        await recovered.ConnectAsync("", code!);
        Assert.That(recovered.IsConnected, Is.True);
        host.LimitToPull(null);
        using var next = new LanRoomConnection(invite.Endpoint, credential, invite, 77);
        await next.ConnectAsync("", code!);
        Assert.That(next.IsConnected, Is.True);
    }

    [Test]
    public async Task InvalidTicketOrClaimCannotEnterAndATornDownListenerReleasesItsPort()
    {
        using var host = new LanRoomConnection(new(IPAddress.Loopback, 0), RelayWire.NewSecret());
        var seen = new ConcurrentQueue<MpMessage>();
        host.MessageReceived += (message, _, _, _) => seen.Enqueue(message);
        var code = await host.ConnectAndHostAsync("");
        var ticket = host.Invite!;
        foreach (var bad in new[]{new LanInvite(ticket.Endpoint, new byte[16], ticket.Fingerprint),
            new LanInvite(ticket.Endpoint, ticket.Token, new byte[32])})
        {
            using var rejected = new LanRoomConnection(ticket.Endpoint, RelayWire.NewSecret(), bad);
            await rejected.ConnectAsync("", bad.Id);
            Assert.That(rejected.IsConnected, Is.False);
        }
        using var guest = new LanRoomConnection(ticket.Endpoint, RelayWire.NewSecret(), ticket);
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        guest.Disconnected += _ => closed.TrySetResult();
        await guest.ConnectAsync("", code!);
        Assert.That(guest.IsConnected, Is.True);
        await guest.SendAsync(new HelloMessage(Guid.NewGuid(), "guest", "1", "check"));
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.That(seen, Is.Empty);
        host.Dispose();
        using var next = new TcpListener(ticket.Endpoint);
        next.Start();
    }
}
