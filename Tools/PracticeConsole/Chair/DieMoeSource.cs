using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Xml;
using SharpCompress.Archives.SevenZip;

namespace Moniqi.Desktop
{
    // This is a reader, not an ACT installer. Never extract an archive path to disk or
    // load assemblies from it. Only the two diagnostics and known-size exports are read.
    internal sealed class DieMoeSource
    {
        private const string Overlay = "RainbowMage.OverlayPlugin.config.json";
        private const string Act = "Advanced Combat Tracker.config.xml";
        private const string Backups = "TriggernometryRepoBackups";
        private const int MaxConfig = 1024 * 1024;
        internal string Endpoint;
        internal bool? WebSocketRunning;
        internal bool HideOverlaysWhenNotActive;
        internal bool FoxTts;
        internal readonly List<byte[]> Exports = new List<byte[]>();

        internal static bool Accepts(string path) =>
            string.Equals(Path.GetExtension(path), ".7z", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(Path.GetFileName(path), Overlay, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(Path.GetFileName(path), Act, StringComparison.OrdinalIgnoreCase);

        internal static DieMoeSource Read(string path)
        {
            var result = new DieMoeSource();
            if (string.Equals(Path.GetExtension(path), ".7z", StringComparison.OrdinalIgnoreCase))
                result.Archive(new FileInfo(path));
            else
            {
                string folder = Path.GetDirectoryName(Path.GetFullPath(path));
                if (string.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase))
                    folder = Path.Combine(folder, "Config");
                result.DirectorySource(folder);
            }
            return result;
        }

        private static bool ExportSize(long bytes) => bytes is 393665 or 427717 or 528197;

        internal static DieMoeSource FromConfig(string config, bool readRules)
        {
            var result = new DieMoeSource();
            result.DirectorySource(config, readRules);
            return result;
        }

        private void DirectorySource(string config, bool readRules = true)
        {
            foreach (string name in readRules ? new[] { Overlay, Act } : new[] { Overlay })
            {
                try
                {
                    var file = new FileInfo(Path.Combine(config, name));
                    if (file.Exists && file.Length is > 0 and <= MaxConfig) Inspect(name, File.ReadAllBytes(file.FullName));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
            if (!readRules) return;
            var folder = new DirectoryInfo(Path.Combine(config, Backups));
            if (!folder.Exists) return;
            foreach (var file in folder.EnumerateFiles("*.xml").Take(1024))
            {
                try
                {
                    if (!ExportSize(file.Length)) continue;
                    if (Exports.Count >= 16) break;
                    Exports.Add(File.ReadAllBytes(file.FullName));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }

        private void Archive(FileInfo file)
        {
            if (file.Length is <= 0 or > 1024L * 1024 * 1024) throw new InvalidDataException();
            using var archive = SevenZipArchive.OpenArchive(file);
            var selected = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            int count = 0;
            long remaining = 2L * 1024 * 1024 * 1024;
            foreach (var entry in archive.Entries)
            {
                if (++count > 25000 || entry.Size < 0 || entry.Size > remaining) throw new InvalidDataException();
                remaining -= entry.Size;
                if (entry.IsDirectory || entry.Size is <= 0 or > MaxConfig) continue;
                string key = "/" + entry.Key.Replace('\\', '/');
                string name = key.Substring(key.LastIndexOf('/') + 1);
                if (key.EndsWith("/Config/" + Overlay, StringComparison.OrdinalIgnoreCase)) selected.Add(entry.Key, Overlay);
                else if (key.EndsWith("/Config/" + Act, StringComparison.OrdinalIgnoreCase)) selected.Add(entry.Key, Act);
                else if (ExportSize(entry.Size) && name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) &&
                    key.EndsWith("/Config/" + Backups + "/" + name, StringComparison.OrdinalIgnoreCase))
                    selected.Add(entry.Key, Backups);
                if (selected.Count > 18) throw new InvalidDataException();
            }
            if (selected.Count == 0) return;
            using var reader = archive.ExtractAllEntries();
            while (reader.MoveToNextEntry())
            {
                if (!selected.TryGetValue(reader.Entry.Key, out var kind)) continue;
                if (reader.Entry.Size is <= 0 or > MaxConfig) throw new InvalidDataException();
                var bytes = new byte[(int)reader.Entry.Size];
                using var output = new MemoryStream(bytes, true);
                reader.WriteEntryTo(output);
                if (output.Position != bytes.Length) throw new InvalidDataException();
                if (kind == Backups) Exports.Add(bytes);
                else Inspect(kind, bytes);
                selected.Remove(reader.Entry.Key);
                if (selected.Count == 0) break;
            }
            if (selected.Count != 0) throw new InvalidDataException();
        }

        private void Inspect(string kind, byte[] bytes)
        {
            // A broken optional ACT preference must not discard an otherwise valid export.
            try
            {
                using var input = new MemoryStream(bytes, false);
                if (kind == Act)
                {
                    using var xml = XmlReader.Create(input, new XmlReaderSettings
                    { XmlResolver = null, DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = MaxConfig });
                    while (xml.Read())
                        if (xml.NodeType == XmlNodeType.Element && xml.Name == "Plugin" &&
                            string.Equals(Path.GetFileName(xml.GetAttribute("Path")), "ACT.FoxTTS.dll", StringComparison.OrdinalIgnoreCase) &&
                            bool.TryParse(xml.GetAttribute("Enabled"), out var enabled) && enabled) { FoxTts = true; return; }
                    return;
                }
                using var text = new StreamReader(input, Encoding.UTF8, true);
                var json = new JavaScriptSerializer { MaxJsonLength = MaxConfig, RecursionLimit = 48 };
                if (json.DeserializeObject(text.ReadToEnd()) is not Dictionary<string, object> data) return;
                if (data.TryGetValue("WSServerRunning", out var running) && running is bool on) WebSocketRunning = on;
                HideOverlaysWhenNotActive = data.TryGetValue("HideOverlaysWhenNotActive", out var hide) && hide is true;
                if (!data.TryGetValue("WSServerPort", out var number) || !int.TryParse(number?.ToString(), out int port) ||
                    port is < 1 or > 65535) return;
                bool tls = data.TryGetValue("WSServerSSL", out var ssl) && ssl is true;
                string host = data.TryGetValue("WSServerIP", out var ip) && Equals(ip, "::1") ? "[::1]" : "127.0.0.1";
                Endpoint = $"{(tls ? "wss" : "ws")}://{host}:{port}/ws";
            }
            catch (Exception ex) when (ex is XmlException or ArgumentException or InvalidOperationException) { }
        }
    }
}
