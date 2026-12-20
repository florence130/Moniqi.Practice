using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using AnoMech.Multiplayer;

namespace AnoMech.Tests;

public sealed class UpnpRoomGatewayTests
{
    private static readonly IPAddress Router = IPAddress.Parse("192.168.5.1");
    private static readonly Uri Location = new("http://192.168.5.1:49000/device/igd.xml");
    private static readonly XNamespace Soap = "http://schemas.xmlsoap.org/soap/envelope/";
    private const string Services = "urn:schemas-upnp-org:service:";
    private static string Service(string type, string path = "control") =>
        $"<service><serviceType>{Services}{type}</serviceType><controlURL>{path}</controlURL></service>";
    private static string Description(string services, string urlBase = "") =>
        $"<root xmlns='urn:schemas-upnp-org:device-1-0'>{urlBase}<device><serviceList>{services}</serviceList></device></root>";

    [Test]
    public async Task LoopbackGatewayDiscoversAndServesSoapUsingTheBoundSockets()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var device = new LoopbackGateway(41012);
        var serving = device.ServeAsync(2, limit.Token);
        using var router = await device.Discover(IPAddress.Loopback, limit.Token);
        Assert.That((await router.ExternalAddressAsync(limit.Token)).ToString(), Is.EqualTo("8.8.4.4"));
        await serving;
    }

    // Substitute only the adapter and multicast destination. The production UDP
    // discovery, HTTP transport and SOAP parser all run against loopback sockets.
    internal sealed class LoopbackGateway(int port) : IDisposable
    {
        private readonly UdpClient ssdp = new(new IPEndPoint(IPAddress.Loopback, 0));
        private readonly TcpListener web = new(IPAddress.Loopback, 0);
        private readonly Device device = new(Description(Service("WANIPConnection:1", "/control")), port);
        internal XElement? Rule => device.Rule;
        internal IReadOnlyList<string> Actions => device.Actions;
        internal Task<IRoomGateway> Discover(IPAddress local, CancellationToken token) =>
            UpnpRoomGateway.DiscoverOnAdapterAsync(IPAddress.Loopback, [IPAddress.Loopback],
                (IPEndPoint)ssdp.Client.LocalEndPoint!, token);

        internal async Task ServeAsync(int count, CancellationToken token)
        {
            web.Start();
            var query = await ssdp.ReceiveAsync(token);
            Assert.That(query.RemoteEndPoint.Address, Is.EqualTo(IPAddress.Loopback));
            Assert.That(Encoding.ASCII.GetString(query.Buffer), Does.StartWith("M-SEARCH * HTTP/1.1\r\n").And.Contain("ssdp:discover"));
            var reply = $"HTTP/1.1 200 OK\r\nLOCATION: http://{web.LocalEndpoint}/device.xml\r\n\r\n";
            await ssdp.SendAsync(Encoding.ASCII.GetBytes(reply), query.RemoteEndPoint, token);
            using var http = new HttpMessageInvoker(device, disposeHandler: false);
            for (var i = 0; i < count; i++) await RespondAsync(http, i == 0, token);
        }

        private async Task RespondAsync(HttpMessageInvoker http, bool description, CancellationToken token)
        {
            using var incoming = await web.AcceptTcpClientAsync(token);
            using var stream = incoming.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
            Assert.That(await reader.ReadLineAsync(token), Does.StartWith(description ? "GET /device.xml " : "POST /control "));
            using var request = new HttpRequestMessage(description ? HttpMethod.Get : HttpMethod.Post,
                $"http://{web.LocalEndpoint}/" + (description ? "device.xml" : "control"));
            int size = 0;
            while (await reader.ReadLineAsync(token) is { Length: > 0 } line)
            {
                if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)) size = int.Parse(line[15..].Trim());
                if (line.StartsWith("SOAPAction:", StringComparison.OrdinalIgnoreCase)) request.Headers.Add("SOAPAction", line[11..].Trim());
            }
            if (size > 0)
            {
                var payload = new char[size];
                Assert.That(await reader.ReadBlockAsync(payload.AsMemory(), token), Is.EqualTo(size));
                request.Content = new StringContent(new string(payload), Encoding.UTF8, "text/xml");
            }
            using var response = await http.SendAsync(request, token);
            var body = await response.Content.ReadAsByteArrayAsync(token);
            var headers = $"HTTP/1.1 {(int)response.StatusCode} {response.ReasonPhrase}\r\nConnection: close\r\nContent-Type: text/xml\r\nContent-Length: {body.Length}\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(headers), token);
            await stream.WriteAsync(body, token);
        }

        public void Dispose()
        {
            ssdp.Dispose();
            web.Dispose();
            device.Dispose();
        }
    }

    // Every byte exchanged with the device is local to this handler, including the
    // descriptor and the real serialized SOAP envelopes. Never run multicast discovery.
    private sealed class Device(string descriptor, int port = 41012) : HttpMessageHandler
    {
        internal readonly List<string> Actions = [];
        internal readonly List<Uri> Urls = [];
        internal string? Fault;
        internal bool MismatchedResponse;
        internal XElement? Rule;
        internal static HttpResponseMessage Xml(string xml, HttpStatusCode status = HttpStatusCode.OK) =>
            new(status) { Content = new StringContent(xml, Encoding.UTF8, "text/xml") };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Urls.Add(request.RequestUri!);
            if (request.Method == HttpMethod.Get) return Xml(descriptor);
            Assert.That(request.Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(request.Content!.Headers.ContentType!.MediaType, Is.EqualTo("text/xml"));
            var envelope = XElement.Parse(await request.Content.ReadAsStringAsync(token));
            var payload = envelope.Element(Soap + "Body")!.Elements().Single();
            var action = payload.Name.LocalName;
            var ns = payload.Name.NamespaceName;
            Actions.Add(action);
            Assert.That(request.Headers.GetValues("SOAPAction").Single(), Is.EqualTo($"\"{ns}#{action}\""));
            const string begin = "<s:Envelope xmlns:s='http://schemas.xmlsoap.org/soap/envelope/'><s:Body>";
            const string end = "</s:Body></s:Envelope>";
            if (action != "GetExternalIPAddress")
            {
                Assert.That(payload.Elements().Take(3).Select(x => x.Name.LocalName),
                    Is.EqualTo(new[] { "NewRemoteHost", "NewExternalPort", "NewProtocol" }));
                Assert.That(payload.Element("NewRemoteHost")!.Value, Is.Empty);
                Assert.That((int)payload.Element("NewExternalPort")!, Is.EqualTo(port));
                Assert.That(payload.Element("NewProtocol")!.Value, Is.EqualTo("TCP"));
            }
            var fault = Fault ?? (action == "GetSpecificPortMappingEntry" && Rule == null ? "714" : null);
            if (fault != null)
                return Xml($"{begin}<s:Fault><detail><UPnPError xmlns='urn:schemas-upnp-org:control-1-0'><errorCode>{fault}</errorCode>" +
                    $"<errorDescription>untrusted router string</errorDescription></UPnPError></detail></s:Fault>{end}", HttpStatusCode.InternalServerError);
            var content = "";
            switch (action)
            {
                case "GetExternalIPAddress":
                    var ip = request.RequestUri!.AbsolutePath == "/offline" ? "0.0.0.0" : "8.8.4.4";
                    content = $"<NewExternalIPAddress>{ip}</NewExternalIPAddress>";
                    break;
                case "AddPortMapping":
                    Assert.That(payload.Elements().Skip(3).Select(x => x.Name.LocalName), Is.EqualTo(new[]
                        { "NewInternalPort", "NewInternalClient", "NewEnabled", "NewPortMappingDescription", "NewLeaseDuration" }));
                    Rule = payload;
                    break;
                case "GetSpecificPortMappingEntry": content = string.Concat(Rule!.Elements().Skip(3)); break;
                case "DeletePortMapping": Rule = null; break;
                default: Assert.Fail("Unexpected UPnP action."); break;
            }
            var reply = MismatchedResponse ? "OtherAction" : action;
            return Xml($"{begin}<u:{reply}Response xmlns:u='{ns}'>{content}</u:{reply}Response>{end}");
        }
    }

    [TestCase("http://192.168.5.1:49000/igd.xml", true)]
    [TestCase("http://192.168.5.3:49000/igd.xml", false)]
    [TestCase("http://127.0.0.1/admin", false)]
    [TestCase("http://router.local/igd.xml", false)]
    [TestCase("http://example.net@192.168.5.1/device.xml", false)]
    [TestCase("file:///device.xml", false)]
    [TestCase("http://192.168.5.1:0/invalid", false)]
    public void SsdpDescriptionIsPinnedToTheGateway(string uri, bool accepted)
    {
        var datagram = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nloCAtion: {uri}\r\n\r\n");
        Assert.That(UpnpRoomGateway.Location(datagram, Router) != null, Is.EqualTo(accepted));
        Assert.That(UpnpRoomGateway.Location(new byte[9000], Router), Is.Null);
    }

    [TestCase("WANIPConnection:1")]
    [TestCase("WANIPConnection:2")]
    [TestCase("WANPPPConnection:1")]
    public async Task TcpSoapRoundTripForBothIgdVersionsAndPpp(string service)
    {
        var device = new Device(Description(Service(service), "<URLBase>http://192.168.5.1:5000/upnp/</URLBase>"));
        using var gateway = await UpnpRoomGateway.FromDescriptionAsync(new HttpClient(device), Router, Location, default);
        Assert.That(await gateway.ExternalAddressAsync(default), Is.EqualTo(IPAddress.Parse("8.8.4.4")));
        Assert.That(await gateway.ReadAsync(41012, default), Is.Null);
        var rule = new RoomForward(new IPEndPoint(IPAddress.Parse("192.168.5.70"), 38646), "Moniqi-tag", 600);
        await gateway.AddAsync(41012, rule, default);
        Assert.That(await gateway.ReadAsync(41012, default), Is.EqualTo(rule));
        await gateway.DeleteAsync(41012, default);
        Assert.That(device.Rule, Is.Null);
        Assert.That(device.Urls.Skip(1), Is.All.EqualTo(new Uri("http://192.168.5.1:5000/upnp/control")));
        Assert.That(device.Actions, Is.EqualTo(new[] { "GetExternalIPAddress", "GetSpecificPortMappingEntry",
            "AddPortMapping", "GetSpecificPortMappingEntry", "DeletePortMapping" }));
    }

    [Test]
    public async Task InactiveIpServiceDoesNotHideActivePpp()
    {
        var device = new Device(Description(Service("WANIPConnection:2", "/offline") + Service("WANPPPConnection:1", "/ppp")));
        using var gateway = await UpnpRoomGateway.FromDescriptionAsync(new HttpClient(device), Router, Location, default);
        Assert.That(await gateway.ExternalAddressAsync(default), Is.EqualTo(IPAddress.Parse("8.8.4.4")));
        Assert.That(device.Urls.Last().AbsolutePath, Is.EqualTo("/ppp"));
    }

    [TestCase("//192.168.5.20/data", "")]
    [TestCase("/control", "<URLBase>http://127.0.0.1/</URLBase>")]
    [TestCase("http://example.net/data", "")]
    [TestCase("file:///c:/unrelated", "")]
    public void DescriptionCannotRedirectSoapToAnotherHost(string control, string urlBase)
    {
        var device = new Device(Description(Service("WANIPConnection:1", control), urlBase));
        using var http = new HttpClient(device);
        Assert.ThrowsAsync<InvalidDataException>(() => UpnpRoomGateway.FromDescriptionAsync(http, Router, Location, default));
        Assert.That(device.Urls, Is.EqualTo(new[] { Location }));
    }

    [Test]
    public void ExternalXmlEntitiesAreNeverLoaded()
    {
        var device = new Device("<!DOCTYPE root [<!ENTITY e SYSTEM 'http://example.net/test'>]><root>&e;</root>");
        using var http = new HttpClient(device);
        Assert.ThrowsAsync<XmlException>(() => UpnpRoomGateway.FromDescriptionAsync(http, Router, Location, default));
        Assert.That(device.Urls, Has.Count.EqualTo(1));
    }

    [TestCase("718", "冲突")]
    [TestCase("724", "相同")]
    [TestCase("725", "永久")]
    [TestCase("726", "不支持")]
    [TestCase("727", "不支持")]
    [TestCase("728", "没有可用")]
    [TestCase("729", "冲突")]
    [TestCase("606", "不允许")]
    [TestCase("501", "拒绝")]
    [TestCase("714", "拒绝")]
    public async Task FaultsNeverCauseAPermanentFallbackOrExposeGatewayText(string fault, string expected)
    {
        var device = new Device(Description(Service("WANIPConnection:1"))) { Fault = fault };
        using var gateway = await UpnpRoomGateway.FromDescriptionAsync(new HttpClient(device), Router, Location, default);
        var error = Assert.ThrowsAsync<RoomMappingException>(() => gateway.AddAsync(41012,
            new RoomForward(new IPEndPoint(IPAddress.Parse("192.168.5.70"), 38646), "Moniqi-tag", 600), default));
        Assert.That(error!.Message, Does.Contain(expected).And.Not.Contain("untrusted"));
        Assert.That(device.Actions, Is.EqualTo(new[] { "AddPortMapping" }));
    }

    [Test]
    public async Task WrongSoapActionIsNotTreatedAsSuccess()
    {
        var device = new Device(Description(Service("WANIPConnection:1"))) { MismatchedResponse = true };
        using var gateway = await UpnpRoomGateway.FromDescriptionAsync(new HttpClient(device), Router, Location, default);
        Assert.ThrowsAsync<InvalidDataException>(() => gateway.ExternalAddressAsync(default));
    }
}
