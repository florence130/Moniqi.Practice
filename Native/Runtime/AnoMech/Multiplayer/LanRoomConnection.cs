using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using AnoMech.Network;
using Moniqi.Control.Protocol;

namespace AnoMech.Multiplayer;

// The host is an endpoint, never a client of its own listener. Each guest has one
// ordered, encrypted link to it. No guest-to-guest routing or server discovery.
internal sealed class LanRoomConnection(IPEndPoint endpoint, string credential, LanInvite? ticket = null, long streamEpoch = 0,
    LanApplication? application = null) : IRelayConnection
{
    private readonly SslApplicationProtocol protocol = new(application?.Protocol ?? "moniqi-practice/1");
    private readonly object gate = new();
    private readonly CancellationTokenSource lifetime = new();
    private readonly SemaphoreSlim handshakes = new(12);
    private readonly Dictionary<Guid, Link> links = [];
    private readonly HashSet<Guid> banned = [];
    private Dictionary<Guid, long>? activeStreams;
    private readonly Guid self = RelayWire.PeerId(credential);
    private TcpListener? listener;
    private X509Certificate2? certificate;
    private uint nextLink;
    private int closed;
    private volatile bool connected;
    internal LanInvite? Invite { get; private set; }
    internal string? NetworkHint => endpoint.Address.Equals(IPAddress.Loopback) ? "此房间仅限同一台电脑上的客户端加入。" : null;
    internal event Action<Exception>? HandshakeFailed;
    public bool IsConnected => connected;
    public bool IsEncrypted => connected;
    public bool FellBackToUnencrypted => false;
    public bool SupportsCompression => false;
    public bool SupportsSenderIdentity => true;
    public event Action<MpMessage, bool, uint, Guid>? MessageReceived;
    public event Action<Exception?>? Disconnected;
    public event Action<IReadOnlyList<Guid>>? PeersRemoved { add { } remove { } }

    // A new process has no combat model or event cursor for the running pull.
    // Check the stream before replacing a live socket, including when all seven seats are taken.
    internal void LimitToPull(IEnumerable<StreamCursor>? cursors)
    {
        lock (gate)
        {
            activeStreams = cursors?.ToDictionary(c => c.PeerId, c => c.Epoch);
            if (activeStreams == null) return;
            foreach (var link in links.Values.ToArray())
                if (!CanResume(link.Id, link.Epoch))
                {
                    links.Remove(link.Id);
                    link.Dispose();
                }
        }
    }

    private bool CanResume(Guid id, long epoch) => activeStreams == null ||
        activeStreams.TryGetValue(id, out var previous) && previous == epoch;

    internal bool HasLink(Guid peer)
    {
        lock (gate) return links.ContainsKey(peer);
    }

    public Task<string?> ConnectAndHostAsync(string relayUrl, string? accessToken = null) => Task.Run<string?>(() =>
    {
        try
        {
            if (!RoomLan.Usable(endpoint.Address)) throw new ArgumentException("Invalid LAN host.");
            using var key = RSA.Create(2048);
            var request = new CertificateRequest("CN=moniqi.local", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            var now = DateTimeOffset.UtcNow;
            using var issued = request.CreateSelfSigned(now.AddMinutes(-5), now.AddDays(1));
            lock (gate)
            {
                lifetime.Token.ThrowIfCancellationRequested();
                // Schannel needs a named key on Windows. The temporary key belongs
                // to the certificate handle and is removed on disposal.
                var pfx = issued.Export(X509ContentType.Pkcs12);
                try { certificate = X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.UserKeySet); }
                finally { CryptographicOperations.ZeroMemory(pfx); }
                listener = new TcpListener(endpoint) { ExclusiveAddressUse = true };
                listener.Start(16);
                Invite = new((IPEndPoint)listener.LocalEndpoint, RandomNumberGenerator.GetBytes(16),
                    certificate.GetCertHash(HashAlgorithmName.SHA256), compact: endpoint.Port == 0);
                connected = true;
                _ = AcceptAsync(listener);
                return Invite.Id;
            }
        }
        catch (Exception error) { Fail(error); return null; }
    });

    private async Task AcceptAsync(TcpListener server)
    {
        try
        {
            while (connected)
            {
                var client = await server.AcceptTcpClientAsync(lifetime.Token).ConfigureAwait(false);
                if (!handshakes.Wait(0)) { client.Dispose(); continue; }
                _ = AdmitAsync(client);
            }
        }
        catch (Exception error) { Fail(error); }
    }

    private async Task AdmitAsync(TcpClient client)
    {
        Link? link = null;
        SslStream? tls = null;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(6));
            client.NoDelay = true;
            tls = new SslStream(client.GetStream(), false);
            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = certificate, AllowRenegotiation = false, ApplicationProtocols = [protocol]
            }, timeout.Token).ConfigureAwait(false);
            if (tls.NegotiatedApplicationProtocol != protocol) return;
            var hello = new byte[56];
            await tls.ReadExactlyAsync(hello, timeout.Token).ConfigureAwait(false);
            var admitted = CryptographicOperations.FixedTimeEquals(hello.AsSpan(0, 16), Invite!.Token);
            var id = RelayWire.PeerId(Convert.ToHexString(hello.AsSpan(16, 32)));
            var epoch = BinaryPrimitives.ReadInt64BigEndian(hello.AsSpan(48));
            CryptographicOperations.ZeroMemory(hello);
            byte refusal;
            lock (gate)
            {
                if (!connected || id == self || id == Guid.Empty) return;
                refusal = !admitted ? (byte)3 : banned.Contains(id) ? (byte)1 : !CanResume(id, epoch) ? (byte)4 :
                    links.Count >= (application?.MaxGuests ?? 7) && !links.ContainsKey(id) ? (byte)2 : (byte)0;
                if (refusal == 0)
                {
                    link = new(client, tls, id, ++nextLink, epoch);
                    if (links.Remove(id, out var previous)) previous.Dispose();
                    links[id] = link;
                }
            }
            var welcome = new byte[17];
            welcome[0] = refusal;
            self.TryWriteBytes(welcome.AsSpan(1));
            await tls.WriteAsync(welcome, timeout.Token).ConfigureAwait(false);
            if (link == null) return;
            _ = PumpAsync(link, fromHost: false);
        }
        catch (Exception error)
        {
            // A cancelled or incomplete handshake affects this socket alone.
            if (connected) HandshakeFailed?.Invoke(error);
            if (link != null) Remove(link);
        }
        finally
        {
            if (link == null)
            {
                client.Dispose();
                tls?.Dispose();
            }
            handshakes.Release();
        }
    }

    public async Task ConnectAsync(string relayUrl, string sessionCode, string? accessToken = null)
    {
        var client = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
        SslStream? tls = null;
        try
        {
            if (ticket == null || ticket.Id != sessionCode) throw new RelaySessionRejectedException("session not found");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(4));
            // The guest connects only to the advertised host. Let the OS route
            // it, even when the two virtual IPs have different subnet prefixes.
            await client.ConnectAsync(ticket.Endpoint, timeout.Token).ConfigureAwait(false);
            tls = new SslStream(client.GetStream(), false, (_, cert, _, _) => cert != null &&
                CryptographicOperations.FixedTimeEquals(cert.GetCertHash(HashAlgorithmName.SHA256), ticket.Fingerprint));
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = "moniqi.local", AllowRenegotiation = false, ApplicationProtocols = [protocol]
            }, timeout.Token).ConfigureAwait(false);
            if (tls.NegotiatedApplicationProtocol != protocol) throw new InvalidDataException("Wrong room type.");
            var hello = new byte[56];
            ticket.Token.CopyTo(hello, 0);
            Convert.FromHexString(credential).CopyTo(hello, 16);
            BinaryPrimitives.WriteInt64BigEndian(hello.AsSpan(48), streamEpoch);
            try { await tls.WriteAsync(hello, timeout.Token).ConfigureAwait(false); }
            finally { CryptographicOperations.ZeroMemory(hello); }
            var welcome = new byte[17];
            await tls.ReadExactlyAsync(welcome, timeout.Token).ConfigureAwait(false);
            if (welcome[0] != 0) throw new RelaySessionRejectedException(welcome[0] switch
                { 1 => "banned from room", 2 => "session full", 4 => "pull in progress", _ => "session not found" });
            var host = new Guid(welcome.AsSpan(1));
            if (host == Guid.Empty || host == self) throw new InvalidDataException("Invalid LAN host.");
            var link = new Link(client, tls, host, 1, streamEpoch);
            lock (gate)
            {
                lifetime.Token.ThrowIfCancellationRequested();
                links.Add(host, link);
                connected = true;
            }
            _ = PumpAsync(link, fromHost: true);
        }
        catch (Exception error)
        {
            client.Dispose();
            tls?.Dispose();
            Fail(error is AuthenticationException ? new RelaySessionRejectedException("session not found") : error);
        }
    }

    private async Task PumpAsync(Link link, bool fromHost)
    {
        Exception? failure = null;
        try
        {
            _ = link.WriteAsync();
            var header = new byte[4];
            var max = application?.MaxFrameBytes ?? (fromHost ? RelayWire.MaxMessageBytes : RelayWire.MaxPeerMessageBytes);
            var budget = fromHost ? null : new TrafficBudget(RelayWire.PeerMessagesPerSecond, RelayWire.PeerBytesPerSecond);
            while (connected)
            {
                await link.Stream.ReadExactlyAsync(header, lifetime.Token).ConfigureAwait(false);
                var size = BinaryPrimitives.ReadInt32BigEndian(header);
                if (size <= 0 || size > max) throw new InvalidDataException("Invalid LAN frame size.");
                budget?.Message();
                budget?.Bytes(size);
                var bytes = new byte[size];
                await link.Stream.ReadExactlyAsync(bytes, lifetime.Token).ConfigureAwait(false);
                if (application != null)
                {
                    lock (gate)
                    {
                        if (links.GetValueOrDefault(link.Id) != link) return;
                        application.Receive(link.Id, bytes);
                    }
                    continue;
                }
                var message = JsonSerializer.Deserialize<MpMessage>(bytes);
                if (message == null || !fromHost && (message is not IPeerMessage peer || peer.PeerId != link.Id ||
                    message is IHostOnlyMessage || message is HelloMessage hello && hello.StreamEpoch != link.Epoch))
                    throw new InvalidDataException("Invalid LAN sender.");
                lock (gate)
                {
                    if (links.GetValueOrDefault(link.Id) != link) return;
                    MessageReceived?.Invoke(message, fromHost, link.Number, link.Id);
                }
            }
        }
        catch (Exception error) { failure = error; }
        finally
        {
            Remove(link);
            if (fromHost) Fail(failure);
        }
    }

    private void Remove(Link link)
    {
        lock (gate)
            if (links.GetValueOrDefault(link.Id) == link) links.Remove(link.Id);
        link.Dispose();
    }

    public Task SendAsync(MpMessage message) => SendFrameAsync(new(message));

    public Task SendFrameAsync(OutboundMessage frame) => SendFrameAsync(frame, null);

    // Repair only the affected stream. Healthy peers never queue another player's backlog.
    internal Task SendFrameAsync(OutboundMessage frame, Guid? recipient) =>
        SendBytes(frame.Json ?? JsonSerializer.SerializeToUtf8Bytes(frame.Message), recipient,
            frame.Message is SessionEndedMessage, LanMotion.Of(frame.Message));

    internal Task SendPayloadAsync(byte[] bytes, Guid? recipient, bool flush = false)
    {
        if (application == null || bytes.Length == 0 || bytes.Length > application.MaxFrameBytes ||
            (ticket == null) != recipient.HasValue)
            throw new InvalidDataException("Invalid direct payload or recipient.");
        return SendBytes(bytes, recipient, flush);
    }

    private Task SendBytes(byte[] bytes, Guid? recipient, bool final, LanMotion motion = default)
    {
        Link[] targets;
        lock (gate) targets = recipient is { } id ? links.TryGetValue(id, out var link) ? [link] : [] : links.Values.ToArray();
        if (targets.Length == 0) return Task.CompletedTask;
        var packet = new byte[bytes.Length + 4];
        BinaryPrimitives.WriteInt32BigEndian(packet, bytes.Length);
        bytes.CopyTo(packet, 4);
        // Only a final leave needs to wait for the writer before disposing the link.
        if (final) return Task.WhenAny(Task.WhenAll(targets.Select(link => link.Queue(packet, true))), Task.Delay(1000));
        foreach (var link in targets) link.Queue(packet, false, motion);
        return Task.CompletedTask;
    }

    public Task ModerateAsync(string operation, Guid peerId)
    {
        if (ticket != null) return Task.CompletedTask;
        Link? removed = null;
        lock (gate)
        {
            if (operation == "unban") banned.Remove(peerId);
            if (operation == "ban") banned.Add(peerId);
            if (operation is "kick" or "ban") links.Remove(peerId, out removed);
        }
        return removed?.DrainAndCloseAsync() ?? Task.CompletedTask;
    }

    private void Fail(Exception? error)
    {
        if (Close()) Disconnected?.Invoke(error);
    }

    public void Dispose() => Close();

    private bool Close()
    {
        if (Interlocked.Exchange(ref closed, 1) != 0) return false;
        lifetime.Cancel();
        lock (gate)
        {
            connected = false;
            listener?.Stop();
            foreach (var link in links.Values) link.Dispose();
            links.Clear();
            certificate?.Dispose();
        }
        return true;
    }

    internal readonly record struct WriteFrame(byte[] Packet, TaskCompletionSource? Done, LanMotion Motion)
    {
        // The channel has one reader. Peeking preserves the next ordered event,
        // even if a more recent sample is already behind it.
        internal WriteFrame Latest(ChannelReader<WriteFrame> reader, ref int bytes)
        {
            var frame = this;
            while (frame.Motion.Group > 0 && reader.TryPeek(out var next) && frame.Motion.SupersededBy(next.Motion) &&
                reader.TryRead(out var newer))
            {
                Interlocked.Add(ref bytes, -frame.Packet.Length);
                frame = newer;
            }
            return frame;
        }
    }

    // A stalled reader cannot delay another player or block the framework thread.
    // The existing numbered stream fills any gap when this peer reconnects.
    private sealed class Link(TcpClient client, SslStream stream, Guid id, uint number, long epoch) : IDisposable
    {
        private readonly Channel<WriteFrame> queue =
            Channel.CreateBounded<WriteFrame>(new BoundedChannelOptions(1024) { SingleReader = true });
        private int bytes;
        private int disposed;
        private readonly TaskCompletionSource drained = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal SslStream Stream => stream;
        internal Guid Id => id;
        internal uint Number => number;
        internal long Epoch => epoch;

        internal Task Queue(byte[] packet, bool final, LanMotion motion = default)
        {
            var done = final ? new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) : null;
            if (Interlocked.Add(ref bytes, packet.Length) > 16 * 1024 * 1024 || !queue.Writer.TryWrite(new(packet, done, motion)))
            {
                done?.TrySetResult();
                Dispose();
            }
            return done?.Task ?? Task.CompletedTask;
        }

        internal async Task WriteAsync()
        {
            try
            {
                await foreach (var first in queue.Reader.ReadAllAsync().ConfigureAwait(false))
                {
                    var (packet, done, _) = first.Latest(queue.Reader, ref bytes);
                    try
                    {
                        await stream.WriteAsync(packet).ConfigureAwait(false);
                        Interlocked.Add(ref bytes, -packet.Length);
                    }
                    finally { done?.TrySetResult(); }
                }
            }
            catch (Exception) { Dispose(); }
            finally
            {
                while (queue.Reader.TryRead(out var item)) item.Done?.TrySetResult();
                drained.TrySetResult();
            }
        }

        internal async Task DrainAndCloseAsync()
        {
            queue.Writer.TryComplete();
            await Task.WhenAny(drained.Task, Task.Delay(1000)).ConfigureAwait(false);
            Dispose();
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) return;
            queue.Writer.TryComplete();
            client.Dispose();
            stream.Dispose();
        }
    }
}

internal sealed record LanApplication(string Protocol, int MaxGuests, int MaxFrameBytes, Action<Guid, byte[]> Receive);
