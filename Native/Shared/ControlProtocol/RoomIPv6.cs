using System;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Moniqi.Control.Protocol
{
    // Shared by the local desktop address picker and the embedded host. A zone ID
    // is meaningful only on the sender's machine and cannot travel in an invitation.
    internal static class RoomIPv6
    {
        internal static bool UniqueLocal(IPAddress address) =>
            address.AddressFamily == AddressFamily.InterNetworkV6 && (address.GetAddressBytes()[0] & 0xfe) == 0xfc;

        internal static bool Usable(IPAddress address)
        {
            if (address.AddressFamily != AddressFamily.InterNetworkV6 || address.ScopeId != 0) return false;
            if (UniqueLocal(address)) return true;
            var b = address.GetAddressBytes();
            // Global unicast, excluding documentation, benchmarking and ORCHID prefixes.
            return (b[0] & 0xe0) == 0x20 &&
                !(b[0] == 0x20 && b[1] == 1 && (b[2] == 0x0d && b[3] == 0xb8 ||
                    b[2] == 0 && (b[3] == 2 || (b[3] & 0xf0) is 0x10 or 0x20))) &&
                !(b[0] == 0x3f && b[1] == 0xff && (b[2] & 0xf0) == 0);
        }

        internal static bool TryParse(string text, out IPAddress address)
        {
            address = IPAddress.IPv6None;
            if (string.IsNullOrWhiteSpace(text) || text.IndexOf('%') >= 0) return false;
            if (text[0] == '[' && text[text.Length - 1] == ']') text = text.Substring(1, text.Length - 2);
            if (text.IndexOf('[') >= 0 || text.IndexOf(']') >= 0 ||
                !IPAddress.TryParse(text, out var parsed) || !Usable(parsed)) return false;
            address = parsed;
            return true;
        }

        internal static IPAddress[] LocalAddresses()
        {
            if (!Socket.OSSupportsIPv6) return Array.Empty<IPAddress>();
            try
            {
                return NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                    .SelectMany(n =>
                    {
                        var properties = n.GetIPProperties();
                        var gateway = properties.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetworkV6 &&
                            !g.Address.Equals(IPAddress.IPv6Any));
                        return properties.UnicastAddresses.Where(u => Usable(u.Address) &&
                                u.DuplicateAddressDetectionState == DuplicateAddressDetectionState.Preferred)
                            .Select(u => new { u.Address, gateway, Temporary = u.SuffixOrigin == SuffixOrigin.Random,
                                Physical = n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211 });
                    })
                    .OrderBy(c => UniqueLocal(c.Address)).ThenByDescending(c => c.gateway)
                    .ThenByDescending(c => c.Physical).ThenBy(c => c.Temporary)
                    .Select(c => c.Address).Distinct().ToArray();
            }
            catch (Exception e) when (e is NetworkInformationException or SocketException or NotSupportedException)
            {
                return Array.Empty<IPAddress>();
            }
        }
    }
}
