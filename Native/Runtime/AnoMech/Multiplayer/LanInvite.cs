using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using Moniqi.Control.Protocol;
using Starlit.Hall;

namespace AnoMech.Multiplayer;

// Only the host chooses an address. Never log an encoded invitation.
internal sealed class LanInvite(IPEndPoint endpoint, byte[] token, byte[] fingerprint, bool compact = false)
{
    internal IPEndPoint Endpoint { get; } = endpoint;
    internal byte[] Token { get; } = token;
    internal byte[] Fingerprint { get; } = fingerprint;
    internal string Id => Convert.ToHexString(Fingerprint.AsSpan(0, 8));
    internal string GuestCredential(string clientSecret) =>
        Convert.ToHexString(HMACSHA256.HashData(Convert.FromHexString(clientSecret), Fingerprint));

    private static string KeyPrefix(string prefix) => prefix == HallProtocol.InvitePrefix ? HallProtocol.KeyPrefix : RoomOptions.LanKeyPrefix;
    private string? encoded;
    internal string Encode(string prefix = RoomOptions.LanInvitePrefix)
    {
        if (!compact)
            return $"{prefix}{Convert.ToHexString(Endpoint.Address.GetAddressBytes())}-{Endpoint.Port:X4}-{Convert.ToHexString(Token)}-{Convert.ToHexString(Fingerprint)}";
        var keyPrefix = KeyPrefix(prefix);
        if (encoded?.StartsWith(keyPrefix, StringComparison.Ordinal) != true)
            encoded = RoomLanKey.Encode(keyPrefix, Endpoint, Token, Fingerprint);
        return encoded;
    }

    internal static bool TryParse(string? value, out LanInvite? invite, string prefix = RoomOptions.LanInvitePrefix)
    {
        invite = null;
        var text = value?.Trim();
        if (RoomLanKey.TryDecode(text, KeyPrefix(prefix), out var host, out var secret, out var pin))
        {
            invite = new(host, secret, pin, compact: true);
            return true;
        }
        // A previously created v1 room still has a single fixed endpoint.
        if (text is not { Length: RoomOptions.LanInviteLength } ||
            !text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
        var parts = text.Split('-');
        if (parts.Length != 5 ||
            parts[1].Length != 8 || parts[2].Length != 4 || parts[3].Length != 32 || parts[4].Length != 64 ||
            !ushort.TryParse(parts[2], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var port) || port == 0)
            return false;
        try
        {
            var ip = new IPAddress(Convert.FromHexString(parts[1]));
            if (!RoomInvite.Usable(ip) || ip.GetAddressBytes() is [169, 254, _, _]) return false;
            invite = new(new(ip, port), Convert.FromHexString(parts[3]), Convert.FromHexString(parts[4]));
            return true;
        }
        catch (FormatException) { return false; }
    }
}
