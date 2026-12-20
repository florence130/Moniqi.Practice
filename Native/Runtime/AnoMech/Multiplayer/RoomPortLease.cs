using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace AnoMech.Multiplayer;

internal sealed record RoomForward(IPEndPoint Local, string Description, int Seconds, bool Enabled = true);

internal interface IRoomGateway : IDisposable
{
    Task<IPAddress> ExternalAddressAsync(CancellationToken token);
    Task<RoomForward?> ReadAsync(int port, CancellationToken token);
    Task AddAsync(int port, RoomForward rule, CancellationToken token);
    Task DeleteAsync(int port, CancellationToken token);
}

// Only known, local messages are safe to show. A router can put arbitrary text in a SOAP fault.
internal sealed class RoomMappingException(string message) : Exception(message);

// One room owns one finite TCP lease. Tick publishes completed results on the framework
// thread. Its worker and cleanup never capture the manager, plugin or a later session.
internal sealed class RoomPortLease(IPEndPoint local, int port, Func<IPAddress, CancellationToken, Task<IRoomGateway>> discover)
{
    internal const int LeaseSeconds = 600;
    private readonly RoomForward requested = new(local, "Moniqi-" + Guid.NewGuid().ToString("N")[..16], LeaseSeconds);
    private readonly CancellationTokenSource stop = new();
    private IRoomGateway? gateway;
    private bool attemptedAdd;
    private sealed record Result(IPEndPoint? Endpoint, int Seconds, string? Error, bool Transient = false);
    private Task<Result>? work;
    private long startedAt, renewAt, expiresAt;
    private int retries;

    internal IPEndPoint Local => local;
    internal bool Started { get; private set; }
    internal bool EverMapped => LastConfirmed != null;
    private IPEndPoint? LastConfirmed { get; set; }
    internal bool AddressChanged { get; private set; }
    internal IPEndPoint? PublicEndpoint { get; private set; }
    internal string? Error { get; private set; }

    internal bool Tick(long now)
    {
        if (Error != null) return false;
        if (work == null && (!Started || now >= renewAt))
        {
            Started = true;
            startedAt = now;
            work = Task.Run(RefreshAsync);
        }
        if (work is { IsCompleted: true } finished)
        {
            var result = finished.Result;
            work = null;
            // A brief router outage must not immediately delete an established rule.
            // Stop advertising until read-back succeeds, even if the old lease has time left.
            if (result.Transient && EverMapped && retries < 2)
            {
                renewAt = now + (retries++ == 0 ? 5000 : 15000);
                PublicEndpoint = null;
                return true;
            }
            retries = 0;
            Error = result.Error;
            expiresAt = startedAt + result.Seconds * 1000L;
            renewAt = startedAt + result.Seconds * 500L;
            // A machine waking from sleep may have missed the entire grant.
            PublicEndpoint = now < expiresAt ? result.Endpoint : null;
            if (PublicEndpoint != null)
            {
                AddressChanged = LastConfirmed != null && !PublicEndpoint.Equals(LastConfirmed);
                LastConfirmed = PublicEndpoint;
            }
            return true;
        }
        if (PublicEndpoint == null || now < expiresAt) return false;
        PublicEndpoint = null;
        return true;
    }

    private bool Owns(RoomForward entry) => entry.Local.Equals(local) && entry.Description == requested.Description;

    private async Task<Result> RefreshAsync()
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            var token = timeout.Token;
            gateway ??= await discover(local.Address, token);
            var wan = await gateway.ExternalAddressAsync(token);
            if (!RoomInvite.PublicIPv4(wan))
                throw new RoomMappingException("路由器没有可用的公网 IPv4，可能存在多层路由或运营商共享地址（CGNAT）。请检查上级路由、申请公网 IPv4，或改用 IPv6 直连或虚拟局域网。");
            var prior = await gateway.ReadAsync(port, token);
            if (prior != null && (!attemptedAdd || !Owns(prior) || !prior.Enabled))
                throw new RoomMappingException($"公网 TCP 端口 {port} 已有其他规则，请更换公网端口或选择已手动映射。");

            // Once Add has been sent, wait for its bounded result even on Leave. A cancelled
            // HTTP request does not imply that the router cancelled the mutation.
            token.ThrowIfCancellationRequested();
            attemptedAdd = true;
            using var adding = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            await gateway.AddAsync(port, requested, adding.Token);
            var entry = await gateway.ReadAsync(port, token);
            if (entry == null || !Owns(entry) || !entry.Enabled || entry.Seconds is < 30 or > LeaseSeconds)
                throw new RoomMappingException("路由器未确认本房间的临时转发规则，请检查路由器或改用手动映射。");
            return new(new IPEndPoint(wan, port), entry.Seconds, null);
        }
        catch (RoomMappingException error) { return new(null, 0, error.Message); }
        catch (Exception error) when (error is OperationCanceledException or HttpRequestException)
        {
            return new(null, 0, "网关连接中断或响应超时，请检查本机 IPv4 和路由器的 UPnP 设置，或改用手动映射。", Transient: true);
        }
        catch (Exception) { return new(null, 0, "无法读取路由器的 UPnP 服务，请检查本机 IPv4 和 UPnP 设置，或改用手动映射。"); }
    }

    internal void CancelBeforeStart() => stop.Dispose();

    internal Task<bool> StopAsync()
    {
        var cancelled = stop.CancelAsync();
        return Task.Run(async () =>
        {
            try
            {
                await cancelled;
                if (work != null) await work;
                if (gateway == null || !attemptedAdd) return true;
                // Never delete a manual rule, an unidentifiable rule or another host's lease.
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
                var found = await gateway.ReadAsync(port, timeout.Token);
                if (found == null) return true;
                if (!Owns(found)) return !found.Local.Equals(local);
                await gateway.DeleteAsync(port, timeout.Token);
                var remaining = await gateway.ReadAsync(port, timeout.Token);
                return remaining == null || !Owns(remaining);
            }
            catch (Exception) { return false; }
            finally { gateway?.Dispose(); stop.Dispose(); }
        });
    }
}
