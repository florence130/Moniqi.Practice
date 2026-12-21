using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using AnoMech.Network;
using Moniqi.Control.Protocol;

namespace AnoMech.Multiplayer;

internal sealed record RoomInvite(IPAddress Address, ushort Port, string Code)
{
    internal static bool TryRelayCode(string? value, out string code)
    {
        code = value?.Trim().ToUpperInvariant() ?? "";
        return RelayWire.IsValidCode(code);
    }

    internal string RelayUrl => $"ws://{new IPEndPoint(Address, Port)}";
    public override string ToString() =>
        $"{(Address.AddressFamily == AddressFamily.InterNetworkV6 ? "MQ6" : "MQ1")}-{Convert.ToHexString(Address.GetAddressBytes())}-{Port:X4}-{Code}";

    internal static bool TryParse(string value, out RoomInvite? invite)
    {
        invite = null;
        var parts = value.Trim().ToUpperInvariant().Split('-');
        if (parts.Length != 4 || (parts[0], parts[1].Length) is not (("MQ1", 8) or ("MQ6", 32)) || parts[2].Length != 4 ||
            !parts[1].All(Uri.IsHexDigit) || !ushort.TryParse(parts[2], NumberStyles.AllowHexSpecifier,
                CultureInfo.InvariantCulture, out var port) || port == 0 || !RelayWire.IsValidCode(parts[3])) return false;
        var address = new IPAddress(Convert.FromHexString(parts[1]));
        if (!(parts[0] == "MQ6" ? RoomIPv6.Usable(address) : Usable(address))) return false;
        invite = new(address, port, parts[3]);
        return true;
    }

    internal static bool Usable(IPAddress address) => address.AddressFamily == AddressFamily.InterNetwork
        && address.GetAddressBytes()[0] is > 0 and < 224 && !IPAddress.IsLoopback(address);

    // Keep virtual LANs valid for ordinary invitations. A gateway WAN or a manually
    // advertised public endpoint must also exclude shared, benchmark and example networks.
    internal static bool PublicIPv4(IPAddress address) => Usable(address) && RelayPings.IsPublic(address) &&
        address.GetAddressBytes() is not ([192, 0, 0 or 2, _] or [192, 88, 99, _] or
            [198, 18 or 19, _, _] or [198, 51, 100, _] or [203, 0, 113, _]);

    internal static string DefaultAddress()
    {
        try
        {
            return SuggestAddress(NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up)
                .SelectMany(n =>
                {
                    var properties = n.GetIPProperties();
                    var gateway = properties.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork &&
                        !g.Address.Equals(IPAddress.Any));
                    return properties.UnicastAddresses.Select(u => (u.Address, n.NetworkInterfaceType, gateway));
                }));
        }
        catch (NetworkInformationException) { return ""; }
    }

    // TUN software can publish a default route on a benchmark address. Prefer a LAN
    // adapter with an IPv4 gateway, but leave explicit virtual LAN and mapped addresses editable.
    internal static string SuggestAddress(IEnumerable<(IPAddress Address, NetworkInterfaceType Type, bool Gateway)> candidates) =>
        candidates.Where(c => Usable(c.Address) && c.Address.GetAddressBytes() is not ([169, 254, _, _] or [198, 18 or 19, _, _]))
            .OrderByDescending(c => c.Gateway)
            .ThenByDescending(c => c.Type is NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.Ethernet)
            .Select(c => c.Address.ToString()).FirstOrDefault() ?? "";
}
