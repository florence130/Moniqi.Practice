#nullable enable
using System;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace Moniqi.Control.Protocol
{
    public static class RoomGuide
    {
        public const string Local = "同机双开时，房主填 127.0.0.1。同一路由器下，房主填自己的局域网 IPv4。异地联机时，全队任选下面一种方式。";
        public const string UuHost = "房主打开网易 UU 加速器，在「云联机」点「立即创建」，选择「通用联机房」。复制右上角的房间 ID 发给队员。";
        public const string UuGuest = "队员在 UU 的「加入房间」里输入房间 ID，点「立即加入」。确认全队在同一房间，联机期间保持 UU 和云联机窗口运行。";
        public const string UuAddress = "房主在右侧成员列表点自己的头像，选「复制 IP 地址」。";
        public const string Radmin = "全队安装并打开 Radmin，点电源按钮切换到在线。房主在「网络」中创建网络，私发网络名称和密码。队员在「加入网络」中填写。房主使用主窗口中自己电脑名下方的 IP。";
        public const string Practice = "全队进入旅馆。房主把自己的 IP 粘贴到「房主虚拟 IP」，点「创建房间」并私发小队密钥。队员只粘贴密钥，点「加入房间」。选好职业和站位后，房主点「全队入场」。";
        public const string Table = "全队进入旅馆。房主把自己的 IP 粘贴到「房主虚拟 IP」，点「创建牌桌」并私发牌桌密钥。牌友只粘贴密钥，点「加入牌桌」。入座后由房主发牌。";
        public const string DifferentIp = "每台电脑的虚拟 IP 通常不同。只有房主填自己的 IP，队员无需填写。";
        internal const string KeyHint = "请粘贴房主在模拟器里复制的小队密钥。UU 房间 ID 只在 UU 里使用。";
        internal const string InvalidAddress = "请填写房主自己的虚拟 IP 或局域网 IPv4。同机双开请填 127.0.0.1。";
        internal const string Unavailable = "此 IP 在房主电脑上不可用。请确认已加入网络，再复制房主自己的 IP。";
    }

    internal static class RoomLan
    {
        // A literal host address only. Reject shortened, octal, IPv6 and wildcard forms.
        internal static bool TryHost(string? text, out IPAddress ip)
        {
            var value = text?.Trim();
            ip = IPAddress.None;
            if (value == null || value.Length < 7 || value.Length > 15 || !IPAddress.TryParse(value, out var parsed) ||
                parsed.ToString() != value || !Usable(parsed)) return false;
            ip = parsed;
            return true;
        }

        internal static bool Usable(IPAddress ip)
        {
            if (ip.AddressFamily != AddressFamily.InterNetwork) return false;
            var b = ip.GetAddressBytes();
            return ip.Equals(IPAddress.Loopback) || b[0] == 10 || b[0] == 26 || b[0] == 172 && b[1] >= 16 && b[1] <= 31 ||
                b[0] == 192 && b[1] == 168 || b[0] == 100 && b[1] >= 64 && b[1] <= 127 ||
                b[0] == 198 && (b[1] == 18 || b[1] == 19);
        }
    }

    // One endpoint, a random join token and the pinned certificate. The checksum
    // detects pasting errors. Authentication is performed by the TLS transport.
    internal static class RoomLanKey
    {
        private const int PayloadLength = 55, CheckLength = 4;
        private static string Pack(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        internal static string Encode(string prefix, IPEndPoint host, byte[] token, byte[] fingerprint)
        {
            if (!RoomLan.Usable(host.Address) || host.Port == 0 || token.Length != 16 || fingerprint.Length != 32)
                throw new ArgumentException("Invalid LAN room.");
            var bytes = new byte[PayloadLength + CheckLength];
            bytes[0] = (byte)prefix[2];
            host.Address.GetAddressBytes().CopyTo(bytes, 1);
            bytes[5] = (byte)(host.Port >> 8);
            bytes[6] = (byte)host.Port;
            token.CopyTo(bytes, 7);
            fingerprint.CopyTo(bytes, 23);
            using (var sha = SHA256.Create())
                Array.Copy(sha.ComputeHash(bytes, 0, PayloadLength), 0, bytes, PayloadLength, CheckLength);
            return prefix + Pack(bytes);
        }

        internal static bool TryDecode(string? text, string prefix, out IPEndPoint endpoint, out byte[] token, out byte[] fingerprint)
        {
            endpoint = null!;
            token = fingerprint = Array.Empty<byte>();
            if (text == null || text.Length != prefix.Length + 79 || !text.StartsWith(prefix, StringComparison.Ordinal)) return false;
            var body = text.Substring(prefix.Length);
            byte[] bytes;
            try { bytes = Convert.FromBase64String(body.Replace('-', '+').Replace('_', '/') + "="); }
            catch (FormatException) { return false; }
            if (bytes.Length != PayloadLength + CheckLength || bytes[0] != prefix[2] || Pack(bytes) != body) return false;
            using (var sha = SHA256.Create())
            {
                var digest = sha.ComputeHash(bytes, 0, PayloadLength);
                for (var i = 0; i < CheckLength; ++i) if (digest[i] != bytes[PayloadLength + i]) return false;
            }
            var ip = new IPAddress(new[] { bytes[1], bytes[2], bytes[3], bytes[4] });
            var port = bytes[5] * 256 + bytes[6];
            if (!RoomLan.Usable(ip) || port == 0) return false;
            endpoint = new IPEndPoint(ip, port);
            token = new byte[16];
            fingerprint = new byte[32];
            Array.Copy(bytes, 7, token, 0, token.Length);
            Array.Copy(bytes, 23, fingerprint, 0, fingerprint.Length);
            return true;
        }
    }
}
