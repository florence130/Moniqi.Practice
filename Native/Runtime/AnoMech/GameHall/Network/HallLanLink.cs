using System.Net;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using AnoMech.Multiplayer;
using AnoMech.Network;
using Moniqi.Control.Protocol;
using Starlit.Hall;

namespace Starlit.Online;

// One private channel per seat. A reconnect retains the same seat credential and
// application sequence, but receives a freshly projected board, never a second deal.
internal sealed class HallLanLink : IDisposable
{
    internal sealed record Message(Guid Peer, byte[] Body);
    private readonly Channel<Message> inbox = Channel.CreateBounded<Message>(128);
    private readonly CancellationTokenSource stop = new();
    private readonly string secret = RelayWire.NewSecret();
    private readonly LanInvite? invite;
    private readonly IPEndPoint endpoint;
    private volatile LanRoomConnection? connection;
    private volatile string error = "";
    private volatile int generation;
    private int closing;
    private readonly System.Collections.Generic.List<Task> closingFrames = [];
    internal string Error => error;
    internal string Diagnostic { get; private set; } = "";
    internal LanInvite? HostedInvite => IsHost && Up ? connection?.Invite : null;
    internal string Code => HostedInvite?.Encode(HallProtocol.InvitePrefix) ?? "";
    internal string? NetworkHint => IsHost ? connection?.NetworkHint : null;
    internal bool IsHost => invite == null;
    internal Guid Id { get; }
    internal bool Up => generation > 0 && connection?.IsConnected == true && error.Length == 0 && closing == 0;
    internal int Generation => generation;
    internal Task Ended { get; }
    internal static bool ValidCode(string value) => LanInvite.TryParse(value, out _, HallProtocol.InvitePrefix);
    internal static HallLanLink Create(string address, string code)
    {
        if (code.Length == 0)
        {
            if (!RoomLan.TryHost(address, out var host)) throw new ArgumentException(RoomGuide.InvalidAddress);
            return new(new IPEndPoint(host, 0));
        }
        if (!LanInvite.TryParse(code, out var room, HallProtocol.InvitePrefix)) throw new ArgumentException("请检查牌桌密钥。");
        return new(room!.Endpoint, room);
    }

    internal HallLanLink(IPEndPoint endpoint, LanInvite? invite = null)
    {
        this.endpoint = endpoint;
        this.invite = invite;
        Id = RelayWire.PeerId(secret);
        Ended = Task.Run(Run);
    }

    private async Task Run()
    {
        long retryUntil = 0;
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var failed = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
                using var link = new LanRoomConnection(endpoint, secret, invite, application: new(Wire.Protocol, 2, 16384,
                    (peer, data) =>
                    {
                        if (!inbox.Writer.TryWrite(new(peer, data))) throw new InvalidDataException("Hall inbox full.");
                    }));
                link.Disconnected += reason => failed.TrySetResult(reason);
                using var registration = stop.Token.Register(link.Dispose);
                if (IsHost) await link.ConnectAndHostAsync("").ConfigureAwait(false);
                else await link.ConnectAsync("", invite!.Id).ConfigureAwait(false);
                stop.Token.ThrowIfCancellationRequested();
                if (link.IsConnected)
                {
                    retryUntil = 0;
                    generation++;
                    connection = link;
                }
                var reason = await failed.Task.WaitAsync(stop.Token).ConfigureAwait(false);
                connection = null;
                if (reason != null) Diagnostic = reason.GetType().Name;
                if (reason is RelaySessionRejectedException refused)
                {
                    error = refused.Message == "session full" ? "牌桌已满。" : "房间已关闭或密钥已失效，请重新复制牌桌密钥。";
                    return;
                }
                if (IsHost || generation == 0 || reason is InvalidDataException)
                {
                    error = !IsHost ? "无法连接牌桌，请确认已接入同一网络，再向房主索取最新牌桌密钥。" :
                        reason is System.Net.Sockets.SocketException { SocketErrorCode: System.Net.Sockets.SocketError.AddressNotAvailable }
                            ? RoomGuide.Unavailable : "创建牌桌失败，请确认游戏可以联网后重试。";
                    return;
                }
                var now = Environment.TickCount64;
                if (retryUntil == 0) retryUntil = now + 12000;
                if (now >= retryUntil) { error = "与房主的连接已超时。"; return; }
                await Task.Delay(350, stop.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception e) { Diagnostic = e.GetType().Name; error = "牌桌连接中断，请检查局域网后重试。"; }
        finally { connection = null; inbox.Writer.TryComplete(); }
    }

    internal bool TryRead(out Message packet) => inbox.Reader.TryRead(out packet!);
    internal void Send(byte[] bytes, Guid? recipient = null, bool flush = false)
    {
        if (connection is not { IsConnected: true } link || closing != 0) return;
        var sent = link.SendPayloadAsync(bytes, recipient, flush);
        if (flush) closingFrames.Add(sent);
    }
    internal void Disconnect(Guid peer) => _ = connection?.ModerateAsync("kick", peer);
    public void Dispose()
    {
        if (Interlocked.Exchange(ref closing, 1) != 0) return;
        if (closingFrames.Count == 0) stop.Cancel();
        else _ = Task.WhenAll(closingFrames).ContinueWith(_ => stop.Cancel(), TaskScheduler.Default);
    }
}
