using System;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using AnoMech.Network;

namespace AnoMech.Multiplayer;

internal sealed record RoomInvite(IPAddress Address, ushort Port, string Code)
{
    internal string RelayUrl => $"ws://{Address}:{Port}";
    public override string ToString() => $"MQ1-{Convert.ToHexString(Address.GetAddressBytes())}-{Port:X4}-{Code}";

    internal static bool TryParse(string value, out RoomInvite? invite)
    {
        invite = null;
        var parts = value.Trim().ToUpperInvariant().Split('-');
        if (parts.Length != 4 || parts[0] != "MQ1" || parts[1].Length != 8 || parts[2].Length != 4 ||
            !parts[1].All(Uri.IsHexDigit) || !ushort.TryParse(parts[2], NumberStyles.AllowHexSpecifier,
                CultureInfo.InvariantCulture, out var port) || port == 0 || !RelayWire.IsValidCode(parts[3])) return false;
        var address = new IPAddress(Convert.FromHexString(parts[1]));
        if (!Usable(address)) return false;
        invite = new(address, port, parts[3]);
        return true;
    }

    internal static bool Usable(IPAddress address) => address.AddressFamily == AddressFamily.InterNetwork
        && address.GetAddressBytes()[0] is > 0 and < 224 && !IPAddress.IsLoopback(address);

    internal static string DefaultAddress()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up)
                .Select(n => n.GetIPProperties()).OrderByDescending(p => p.GatewayAddresses.Count > 0)
                .SelectMany(p => p.UnicastAddresses).Select(u => u.Address).FirstOrDefault(Usable)?.ToString() ?? "";
        }
        catch (NetworkInformationException) { return ""; }
    }
}
