using System;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Moniqi.Control.Protocol;

namespace AnoMech.Multiplayer;

public sealed partial class MultiplayerManager
{
    internal Func<IPAddress, CancellationToken, Task<IRoomGateway>> DiscoverRoomGateway { get; init; } = UpnpRoomGateway.DiscoverAsync;
    internal Func<IPAddress[]> LocalRoomIPv6Addresses { get; init; } = RoomIPv6.LocalAddresses;
    // Only verify continued ownership of the host's explicit address. Never
    // substitute another address or look for a provider by its adapter name.
    internal Func<IPAddress, bool> LanAddressPresent { get; init; } = ip =>
        ip.Equals(IPAddress.Loopback) || IPGlobalProperties.GetIPGlobalProperties().GetUnicastAddresses().Any(a => a.Address.Equals(ip));
    private IPEndPoint? advertisedRoom;
    private RoomPortLease? roomLease;
    private Task<bool>? retiringLease;
    private int retiringLocalPort;
    private long checkAddressAt;
    private Task<bool>? checkingAddress;
    private bool missingAddress;
    private string? mappingDetail;
    private string? cleanupWarning;

    internal string? RoomMappingDetail
    {
        get
        {
            var detail = !missingAddress ? (relay as LanRoomConnection)?.NetworkHint ?? mappingDetail : IsLan
                ? "房主填写的 IP 已不可用，已暂停分享密钥。请重新连接原网络，IP 变化后需重新建房。"
                : PracticeFault.Address6.WithDetail("原 IPv6 地址已不可用，已暂停分享邀请码。若地址已变更，请在本轮结束后重新建房。");
            return cleanupWarning == null ? detail : detail == null ? cleanupWarning : cleanupWarning + "\n" + detail;
        }
    }
    internal bool PreparingRoomMapping => roomLease is { EverMapped: false };
    internal string? FullInvite => IsLan ? SessionCode != null && !missingAddress ? HostedLanInvite?.Encode() : null :
        IsHost && projectRelayRoom ? SessionCode :
        IsHost && Embedded.IsRunning && !missingAddress && SessionCode is { } code && advertisedRoom is { } endpoint
        ? new RoomInvite(endpoint.Address, (ushort)endpoint.Port, code).ToString() : null;

    internal string? CreateRoom(string? address, int port, RoomPortMapping? mapping = null)
    {
        if (InSession) return "请先离开当前房间。";
        if (address?.StartsWith(RoomOptions.LanPrefix, StringComparison.Ordinal) == true)
        {
            var selected = address[RoomOptions.LanPrefix.Length..];
            if (mapping != null || port is < 0 or > 65535) return "局域网房间端口无效。";
            if (!RoomLan.TryHost(selected, out var localIp)) return RoomGuide.InvalidAddress;
            if ((port == 0 || port == retiringLocalPort) && retiringLease is { IsCompleted: false }) return "上一个房间正在关闭端口映射，请稍后重试。";
            HostLan(new(localIp, port));
            return null;
        }
        if (address == RoomOptions.BuiltInRelay)
        {
            if (port != 0 || mapping != null) return "普通房间不需要设置端口或映射。";
            LeaveSession();
            HostSessionCore(DefaultRelay.Url, projectRoom: true);
            return null;
        }
        if (address?.Contains(':') == true)
        {
            if (mapping != null) return "IPv6 直连无需端口映射，请选择「IPv6 直连」。";
            if (!RoomIPv6.TryParse(address, out var ipv6))
                return PracticeFault.Address6.WithDetail("请输入本机可用的 IPv6 单播地址。回环、链路本地和带区域编号的地址无法用于邀请。");
            if (!LocalRoomIPv6Addresses().Contains(ipv6))
                return PracticeFault.Address6.WithDetail("此 IPv6 地址当前未分配给本机，请重新检测地址，或改用 IPv4 联机。");
            if (HostEmbeddedSession(port, ipv6) is { } failure) return failure;
            advertisedRoom = new IPEndPoint(ipv6, Embedded.Port);
            checkAddressAt = NowMs + 30000;
            mappingDetail = $"IPv6 直连 · TCP {advertisedRoom}。" + (RoomIPv6.UniqueLocal(ipv6)
                ? "这是本地 IPv6 地址，仅供同一局域网或互通的虚拟网络使用。"
                : "请确认双方网络均支持 IPv6，房主的路由器和电脑允许此端口入站。");
            return null;
        }
        if (!IPAddress.TryParse(address, out var ip) || !RoomInvite.Usable(ip) || ip.ToString() != address)
            return "请输入完整的 IPv4 地址。";
        if (mapping != null && mapping.mode is not (RoomPortMapping.Upnp or RoomPortMapping.Manual))
            return "请选择有效的公网映射方式。";
        if (mapping is { publicPort: < 1 or > 65535 }) return "公网端口范围为 1 至 65535。";
        IPAddress? wan = null;
        if (mapping?.mode == RoomPortMapping.Manual &&
            (!IPAddress.TryParse(mapping.publicAddress, out wan) || wan.ToString() != mapping.publicAddress || !RoomInvite.PublicIPv4(wan)))
            return "请填写路由器的公网 IPv4。若宽带没有公网 IPv4，可改用 IPv6 直连或虚拟局域网。";

        // A late UPnP add could otherwise expose a newly opened LAN listener.
        if (mapping?.mode != RoomPortMapping.Upnp && port == retiringLocalPort && retiringLease is { IsCompleted: false })
            return "正在清理上一个房间的公网映射，请稍后重试或更换本机 TCP 端口。";
        if (HostEmbeddedSession(port) is { } error) return error;
        var local = new IPEndPoint(ip, Embedded.Port);
        if (mapping == null) advertisedRoom = local;
        else if (mapping.mode == RoomPortMapping.Manual)
        {
            advertisedRoom = new IPEndPoint(wan!, mapping.publicPort);
            mappingDetail = $"手动映射 · TCP {advertisedRoom} → {local}。请确认转发和防火墙已配置，解散后请自行关闭规则。";
        }
        else
        {
            roomLease = new RoomPortLease(local, mapping.publicPort, DiscoverRoomGateway);
            mappingDetail = $"正在向本机网关申请 UPnP 映射 · TCP {mapping.publicPort} → {local}…";
        }
        return null;
    }

    internal LanInvite? HostedLanInvite => IsHost && relay is LanRoomConnection { IsConnected: true } lan ? lan.Invite : null;

    internal void HostLan(IPEndPoint local)
    {
        LeaveSession();
        lanEndpoint = local;
        checkAddressAt = NowMs + 30000;
        HostSessionCore($"lan://{local}");
    }

    private void TickRoomMapping()
    {
        if (retiringLease is { IsCompleted: true } closed)
        {
            cleanupWarning = closed.IsCompletedSuccessfully && closed.Result ? null :
                PracticeFault.Cleanup.WithDetail("未能确认上次的 UPnP 规则已移除，请到路由器检查并关闭遗留的 Moniqi 规则。");
            retiringLease = null;
        }
        if (IsHost && lanEndpoint is { } lan)
        {
            TickRoomAddress(lan.Address);
            return;
        }
        if (advertisedRoom?.Address is { AddressFamily: AddressFamily.InterNetworkV6 } ipv6)
        {
            TickRoomAddress(ipv6);
            return;
        }
        // Do not open the gateway before /host succeeds or race an earlier room's deletion.
        if (roomLease is not { } lease || SessionCode == null || retiringLease != null) return;
        if (!lease.Tick(NowMs)) return;
        if (lease.Error is { } error)
        {
            if (!lease.EverMapped)
            {
                LeaveSessionInternal(notifyOthers: false);
                ConnectionError = PracticeFault.Mapping.WithDetail("公网映射失败。" + error);
            }
            else
            {
                // Losing the gateway must not end an ongoing pull or evict connected peers.
                StopRoomMapping();
                mappingDetail = PracticeFault.Renewal.WithDetail("公网映射已中断，旧邀请码可能失效。" + error + " 请在本轮结束后重新建房。");
            }
        }
        else if (lease.PublicEndpoint is { } endpoint)
        {
            if (endpoint.Equals(advertisedRoom)) return;
            mappingDetail = (lease.AddressChanged ? "公网地址已变化，请重新复制邀请码。" : "") +
                $"UPnP 已映射 · TCP {endpoint} → {lease.Local}。请确认防火墙允许入站，外网连通性需由队友验证。";
            advertisedRoom = endpoint;
        }
        else
        {
            advertisedRoom = null;
            mappingDetail = "正在重新确认公网映射，暂停分享邀请码…";
        }
        LobbyChanged?.Invoke();
    }

    // A temporary address can expire while the lobby is open. Never switch to a
    // different interface without the host choosing it, or evict a connected player.
    private void TickRoomAddress(IPAddress address)
    {
        if (checkingAddress == null)
        {
            if (NowMs < checkAddressAt) return;
            var addresses = LocalRoomIPv6Addresses;
            var present = LanAddressPresent;
            checkingAddress = Task.Run(() => address.AddressFamily == AddressFamily.InterNetwork
                ? present(address) : addresses().Contains(address));
            return;
        }
        if (!checkingAddress.IsCompleted) return;
        var missing = !checkingAddress.IsCompletedSuccessfully || !checkingAddress.Result;
        checkingAddress = null;
        checkAddressAt = NowMs + 30000;
        if (missing == missingAddress) return;
        missingAddress = missing;
        LobbyChanged?.Invoke();
    }

    private void StopRoomMapping()
    {
        if (roomLease is { } lease)
        {
            // A cancelled host can be waiting for the previous room's cleanup.
            if (lease.Started)
            {
                retiringLocalPort = lease.Local.Port;
                retiringLease = lease.StopAsync();
            }
            else lease.CancelBeforeStart();
        }
        checkingAddress = null;
        missingAddress = false;
        roomLease = null;
        advertisedRoom = null;
        mappingDetail = null;
    }
}
