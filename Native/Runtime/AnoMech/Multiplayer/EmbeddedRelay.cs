using System;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using AnoMech.Core;
using AnoMech.Relay;
using Moniqi.Control.Protocol;

namespace AnoMech.Multiplayer;

public sealed class EmbeddedRelay : IDisposable
{
    private RelayServer? server;
    private readonly IRelayLog log;
    public EmbeddedRelay() : this(new RoomLog()) { }
    internal EmbeddedRelay(IRelayLog log) => this.log = log;
    public bool IsRunning => server?.IsRunning == true;
    public int Port => server?.LocalEndPoint?.Port ?? 0;
    public string LocalUrl => server?.LocalEndPoint?.AddressFamily == AddressFamily.InterNetworkV6
        ? $"ws://[::1]:{Port}" : $"ws://127.0.0.1:{Port}";

    public string? Start(int port) => Start(port, null);

    internal string? Start(int port, IPAddress? roomIPv6)
    {
        if (IsRunning) return null;
        if (port is < 1 or > 65535) return "端口范围为 1 至 65535。";
        if (roomIPv6 != null && !Socket.OSSupportsIPv6) return PracticeFault.Address6.WithDetail("此电脑没有启用 IPv6，请启用后重试或改用 IPv4。");
        var next = new RelayServer(new RelayOptions { BindAddress = roomIPv6 == null ? IPAddress.Any : IPAddress.IPv6Any,
            RoomIPv6Address = roomIPv6, Port = port,
            MaxTotalSessions = 1, LocalHostOnly = true }, log);
        try
        {
            // The asynchronous accept and maintenance loops must not capture the game thread.
            Task.Run(next.Start).GetAwaiter().GetResult();
            server = next;
            return null;
        }
        catch (SocketException e)
        {
            _ = next.DisposeAsync();
            return PracticeFault.Listen.WithDetail($"无法在端口 {port} 创建房间（{e.SocketErrorCode}）。可更换端口后重试。");
        }
    }

    public void Stop()
    {
        var stopping = server;
        server = null;
        // DisposeAsync closes the listener before awaiting existing connections.
        if (stopping != null) _ = stopping.DisposeAsync();
    }

    public void Dispose() => Stop();

    private sealed class RoomLog : IRelayLog
    {
        public void Info(string message) => DiagnosticLog.Info(message);
        public void Warn(string message) => DiagnosticLog.Warn(message);
        public void Detail(string message) { }
    }
}
