using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;

namespace AnoMech.Multiplayer;

// Only the selected adapter's IPv4 gateway may advertise or receive IGD requests.
// No public IP lookup, external probe, redirect, DNS lookup or HTTP proxy is involved.
internal sealed class UpnpRoomGateway(HttpClient http, Uri control, string service) : IRoomGateway
{
    private const string Wan = "urn:schemas-upnp-org:service:WAN";
    private const int MaxXmlBytes = 256 * 1024;
    private static readonly XNamespace Soap = "http://schemas.xmlsoap.org/soap/envelope/";

    internal static async Task<IRoomGateway> DiscoverAsync(IPAddress local, CancellationToken token)
    {
        var routers = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .Select(n => n.GetIPProperties()).Where(p => p.UnicastAddresses.Any(u => u.Address.Equals(local)))
            .SelectMany(p => p.GatewayAddresses).Select(g => g.Address)
            .Where(ip => RoomInvite.Usable(ip) && !ip.Equals(local)).ToHashSet();
        if (routers.Count == 0)
            throw new RoomMappingException("请填写连接路由器的本机 IPv4 地址，并确认这块网卡有 IPv4 网关。");
        return await DiscoverOnAdapterAsync(local, routers, new IPEndPoint(IPAddress.Parse("239.255.255.250"), 1900), token);
    }

    internal static async Task<IRoomGateway> DiscoverOnAdapterAsync(IPAddress local, HashSet<IPAddress> routers,
        IPEndPoint destination, CancellationToken token)
    {
        using var udp = new UdpClient(new IPEndPoint(local, 0));
        udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, local.GetAddressBytes());
        udp.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 1);
        using var search = CancellationTokenSource.CreateLinkedTokenSource(token);
        search.CancelAfter(TimeSpan.FromSeconds(4));
        foreach (var target in new[] { "urn:schemas-upnp-org:device:InternetGatewayDevice:1",
                     "urn:schemas-upnp-org:device:InternetGatewayDevice:2", Wan + "IPConnection:1", Wan + "PPPConnection:1" })
        {
            var query = "M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nMAN: \"ssdp:discover\"\r\nMX: 2\r\nST: " + target + "\r\n\r\n";
            await udp.SendAsync(Encoding.ASCII.GetBytes(query), destination, search.Token);
        }
        var seen = new HashSet<Uri>();
        while (!search.IsCancellationRequested && seen.Count < 4)
        {
            UdpReceiveResult packet;
            try { packet = await udp.ReceiveAsync(search.Token); }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { break; }
            var router = packet.RemoteEndPoint.Address;
            if (!routers.Contains(router) || Location(packet.Buffer, router) is not { } location || !seen.Add(location)) continue;
            var client = GatewayHttp(local, router);
            try { return await FromDescriptionAsync(client, router, location, token); }
            catch (Exception error) when (!token.IsCancellationRequested && error is HttpRequestException or XmlException or
                       InvalidDataException or OperationCanceledException or RoomMappingException)
            {
                client.Dispose();
            }
            catch { client.Dispose(); throw; }
        }
        throw new RoomMappingException("未发现可用的 UPnP 网关。请确认所选网卡和路由器的 UPnP 设置，或选择已手动映射。");
    }

    private static HttpClient GatewayHttp(IPAddress local, IPAddress router) => new(new SocketsHttpHandler
    {
        UseProxy = false, AllowAutoRedirect = false, UseCookies = false, MaxResponseHeadersLength = 32,
        ConnectCallback = async (context, token) =>
        {
            var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            try
            {
                socket.Bind(new IPEndPoint(local, 0));
                await socket.ConnectAsync(new IPEndPoint(router, context.DnsEndPoint.Port), token);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch { socket.Dispose(); throw; }
        }
    }) { Timeout = TimeSpan.FromSeconds(3), MaxResponseContentBufferSize = MaxXmlBytes };

    private static bool OnRouter(Uri uri, IPAddress router) => uri.IsAbsoluteUri && uri.Scheme == Uri.UriSchemeHttp &&
        uri.HostNameType == UriHostNameType.IPv4 && uri.Host == router.ToString() && uri.Port > 0 &&
        uri.UserInfo.Length == 0 && uri.Fragment.Length == 0;

    internal static Uri? Location(byte[] response, IPAddress router)
    {
        if (response.Length > 8192) return null;
        var lines = Encoding.ASCII.GetString(response).Split('\n');
        if (!lines[0].StartsWith("HTTP/1.1 200", StringComparison.OrdinalIgnoreCase)) return null;
        foreach (var line in lines)
            if (line.StartsWith("LOCATION:", StringComparison.OrdinalIgnoreCase) &&
                Uri.TryCreate(line[9..].Trim(), UriKind.Absolute, out var uri) && OnRouter(uri, router)) return uri;
        return null;
    }

    private static XElement Parse(byte[] bytes)
    {
        using var input = new MemoryStream(bytes);
        using var reader = XmlReader.Create(input, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxXmlBytes
        });
        return XElement.Load(reader);
    }

    private static string? Field(XElement element, string name) =>
        element.Elements().SingleOrDefault(e => e.Name.LocalName == name)?.Value.Trim();

    internal static async Task<UpnpRoomGateway> FromDescriptionAsync(HttpClient client, IPAddress router, Uri location, CancellationToken token)
    {
        if (!OnRouter(location, router)) throw new InvalidDataException();
        var xml = Parse(await client.GetByteArrayAsync(location, token));
        var baseUri = location;
        if (Field(xml, "URLBase") is { Length: > 0 } value &&
            (!Uri.TryCreate(value, UriKind.Absolute, out baseUri) || !OnRouter(baseUri, router))) throw new InvalidDataException();
        UpnpRoomGateway? fallback = null;
        var services = xml.Descendants().Where(e => e.Name.LocalName == "service")
            .Select(e => (Name: Field(e, "serviceType"), Url: Field(e, "controlURL")))
            .Where(s => s.Name is Wan + "IPConnection:2" or Wan + "IPConnection:1" or Wan + "PPPConnection:1")
            .OrderByDescending(s => s.Name == Wan + "IPConnection:2").Take(4).ToArray();
        foreach (var item in services)
        {
            if (string.IsNullOrEmpty(item.Url) || !Uri.TryCreate(baseUri, item.Url, out var url) || !OnRouter(url, router)) continue;
            var candidate = new UpnpRoomGateway(client, url, item.Name!);
            if (services.Length == 1) return candidate;
            // Some descriptors list both a dormant IP service and an active PPP service.
            try
            {
                if (RoomInvite.PublicIPv4(await candidate.ExternalAddressAsync(token))) return candidate;
                fallback ??= candidate;
            }
            catch (Exception error) when (error is HttpRequestException or RoomMappingException or InvalidDataException or XmlException) { }
        }
        return fallback ?? throw new InvalidDataException();
    }

    private static XElement[] Key(int port) =>
        [new("NewRemoteHost", ""), new("NewExternalPort", port), new("NewProtocol", "TCP")];

    public async Task<IPAddress> ExternalAddressAsync(CancellationToken token)
    {
        var reply = await CallAsync("GetExternalIPAddress", [], token);
        var raw = Field(reply!, "NewExternalIPAddress");
        if (!IPAddress.TryParse(raw, out var ip) || ip.ToString() != raw) throw new InvalidDataException();
        return ip;
    }

    public async Task<RoomForward?> ReadAsync(int port, CancellationToken token)
    {
        var reply = await CallAsync("GetSpecificPortMappingEntry", Key(port), token);
        if (reply == null) return null;
        if (!IPAddress.TryParse(Field(reply, "NewInternalClient"), out var ip) ||
            !ushort.TryParse(Field(reply, "NewInternalPort"), NumberStyles.None, CultureInfo.InvariantCulture, out var inner))
            throw new InvalidDataException();
        // Unknown lease duration cannot be advertised but ownership can still be checked for cleanup.
        int.TryParse(Field(reply, "NewLeaseDuration"), NumberStyles.None, CultureInfo.InvariantCulture, out var seconds);
        return new(new IPEndPoint(ip, inner), Field(reply, "NewPortMappingDescription") ?? "", seconds,
            Field(reply, "NewEnabled") is "1" or "true" or "yes");
    }

    public Task AddAsync(int port, RoomForward rule, CancellationToken token) => CallAsync("AddPortMapping",
        [.. Key(port), new("NewInternalPort", rule.Local.Port), new("NewInternalClient", rule.Local.Address.ToString()),
            new("NewEnabled", 1), new("NewPortMappingDescription", rule.Description), new("NewLeaseDuration", rule.Seconds)], token);

    public Task DeleteAsync(int port, CancellationToken token) => CallAsync("DeletePortMapping", Key(port), token);

    private async Task<XElement?> CallAsync(string action, XElement[] arguments, CancellationToken token)
    {
        var envelope = new XElement(Soap + "Envelope", new XAttribute(XNamespace.Xmlns + "s", Soap.NamespaceName),
            new XAttribute(Soap + "encodingStyle", "http://schemas.xmlsoap.org/soap/encoding/"),
            new XElement(Soap + "Body", new XElement(XName.Get(action, service), new XAttribute(XNamespace.Xmlns + "u", service), arguments)));
        using var request = new HttpRequestMessage(HttpMethod.Post, control)
        {
            Content = new StringContent(envelope.ToString(SaveOptions.DisableFormatting), Encoding.UTF8, "text/xml")
        };
        request.Headers.Add("SOAPAction", $"\"{service}#{action}\"");
        using var response = await http.SendAsync(request, token);
        var body = Parse(await response.Content.ReadAsByteArrayAsync(token)).Element(Soap + "Body") ?? throw new InvalidDataException();
        if (body.Element(Soap + "Fault") is { } fault)
        {
            var code = fault.Descendants().SingleOrDefault(e => e.Name.LocalName == "errorCode")?.Value.Trim();
            if (code == "714" && action is "GetSpecificPortMappingEntry" or "DeletePortMapping") return null;
            throw new RoomMappingException(code switch
            {
                "718" or "729" => "路由器报告公网端口冲突，请更换公网 TCP 端口。",
                "724" => "路由器要求公网端口和本机端口相同，请将公网端口留空后重试。",
                "725" => "路由器只支持永久映射。请自行配置 TCP 转发并选择已手动映射。",
                "726" or "727" => "路由器不支持指定的临时转发方式，请改用手动映射。",
                "728" => "路由器没有可用的映射端口，请检查现有转发规则或使用虚拟局域网。",
                "606" or "401" => "路由器不允许这项 UPnP 操作，请检查权限或改用手动映射。",
                _ => "路由器拒绝了 UPnP 请求，请检查端口及网关设置，或改用手动映射。"
            });
        }
        response.EnsureSuccessStatusCode();
        return body.Element(XName.Get(action + "Response", service)) ?? throw new InvalidDataException();
    }

    public void Dispose() => http.Dispose();
}
