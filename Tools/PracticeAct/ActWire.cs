using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Moniqi.Control.Protocol;

namespace Moniqi.PracticeAct
{
    // A local request carries practice rows and timeline cues, or a single plain-text callout.
    // There are no log, script, game command, file or network destinations in the protocol.
    internal static class ActWire
    {
        internal static bool IsPracticeZone(uint zone) => zone is 887 or 968 or 1122 or 1238;

        // Portable ACT installations can run side by side. Do not connect to whichever copy
        // happened to start first, and do not put a private installation path in a pipe name.
        internal static string NameFor(string root)
        {
            string path = Path.GetFullPath(root).TrimEnd('\\').ToUpperInvariant();
            using var process = Process.GetCurrentProcess();
            using var hash = SHA256.Create();
            return "Moniqi.Practice.ACT.v1." + process.SessionId.ToString(CultureInfo.InvariantCulture) + "." +
                BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(path)), 0, 16).Replace("-", "");
        }
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        private const int Limit = 131072;
        private static readonly Regex UnsafeSpeech = new Regex(@"[^\p{L}\p{Nd} ，。！？、：；·（）°％→←↑↓↖↗↘↙.,!?%+\-/]+");
        internal static string CleanSpeech(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return "";
            var value = UnsafeSpeech.Replace(text.Substring(0, Math.Min(256, text.Length)), " ").Trim();
            return value.Substring(0, Math.Min(96, value.Length)).TrimEnd();
        }

        internal sealed class Frame
        {
            public int version { get; set; }
            public string client { get; set; }
            public string speech { get; set; }
            public string speechId { get; set; }
            public PracticeActPage page { get; set; }
            public bool release { get; set; }
            public bool live { get; set; }
            public uint practiceZone { get; set; }
            public SeatTotal[] totals { get; set; }
            public double meterSeconds { get; set; }
            public bool preview { get; set; }
            public bool paused { get; set; }
            public bool meter { get; set; }
            public string style { get; set; }
            public bool timeline { get; set; }
            public double seconds { get; set; }
            public string phase { get; set; }
            public Cue[] cues { get; set; }
        }

        internal sealed class SeatTotal
        {
            public int seat { get; set; }
            public int job { get; set; }
            public bool self { get; set; }
            public long damage { get; set; }
        }

        internal sealed class Cue
        {
            public double from { get; set; }
            public double until { get; set; }
            public string title { get; set; }
        }

        internal sealed class Receipt
        {
            public int version { get; set; } = 1;
            public string client { get; set; }
            public string pull { get; set; }
            public string status { get; set; }
            public bool tts { get; set; }
            public bool partyNoticeSupported { get; set; }
            public bool partyNoticePaused { get; set; }
            public string meterStatus { get; set; }
            public string speechId { get; set; }
            public int next { get; set; }
            public int missing { get; set; }
            public int lost { get; set; }
            public long damage { get; set; }
            public long healed { get; set; }
            public bool meter { get; set; }
            public string style { get; set; }
            public bool timeline { get; set; }
            public bool preview { get; set; }
        }

        private static JavaScriptSerializer Json() => new JavaScriptSerializer { MaxJsonLength = Limit, RecursionLimit = 12 };

        internal static async Task Send(Stream pipe, object value, CancellationToken token)
        {
            var bytes = Utf8.GetBytes(Json().Serialize(value));
            if (bytes.Length > Limit) throw new InvalidDataException();
            await pipe.WriteAsync(BitConverter.GetBytes(bytes.Length), 0, 4, token).ConfigureAwait(false);
            await pipe.WriteAsync(bytes, 0, bytes.Length, token).ConfigureAwait(false);
            await pipe.FlushAsync(token).ConfigureAwait(false);
        }

        internal static async Task<T> Receive<T>(Stream pipe, CancellationToken token) where T : class
        {
            async Task<byte[]> Read(int size)
            {
                if (size <= 0 || size > Limit) throw new InvalidDataException();
                var data = new byte[size];
                for (int offset = 0; offset < size;)
                {
                    int n = await pipe.ReadAsync(data, offset, size - offset, token).ConfigureAwait(false);
                    if (n == 0) throw new EndOfStreamException();
                    offset += n;
                }
                return data;
            }
            var length = BitConverter.ToInt32(await Read(4).ConfigureAwait(false), 0);
            var body = Utf8.GetString(await Read(length).ConfigureAwait(false));
            return Json().Deserialize<T>(body) ?? throw new InvalidDataException();
        }
    }
}
