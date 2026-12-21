using System;
using System.IO;
using System.Collections.Generic;
using System.Text;

namespace Moniqi.Desktop
{
    internal static class PracticeOverlayFiles
    {
        internal static string DirectoryPath => Path.Combine(EnvironmentInstaller.DataPath, "Overlays");
        internal static string MeterUrl => new Uri(Path.Combine(DirectoryPath, "ActMeter.html")).AbsoluteUri;
        // OverlayPlugin resources/presets.json (ACTCAFE, 2026-12-13). Keep existing saved keys.
        internal static readonly string[] MeterPresets = {
            "bars", "compact", "kagerou", "faceroll", "horizoverlay", "CMSkin", "MopiMopi2",
            "MopiMopi", "Ikegami", "Ember", "Amethyst", "Skyline", "ZeffUI", LocalMeterFiles.Simple, LocalMeterFiles.Xephero, LocalMeterFiles.Rdmty
        };
        internal static bool Modern(string key) => key == "Ember" || key == "Skyline" || key == "ZeffUI" || LocalMeterFiles.IsLocal(key);
        internal static bool StringIsActive(string key) => key == "MopiMopi2" || key == "MopiMopi" || key == "Amethyst" || key == "kagerou";
        internal static string BroadcastStyle(string styleUrl)
        {
            switch ((styleUrl ?? "").Trim().ToLowerInvariant())
            {
                case "": case "bars": case "moniqi-bars-v1": return "bars";
                case "compact": case "moniqi-compact-v1": return "compact";
                default: return Array.Find(MeterPresets, key => string.Equals(key, styleUrl.Trim(), StringComparison.OrdinalIgnoreCase));
            }
        }

        internal static string MeterUrlFor(string styleUrl)
        {
            var style = (styleUrl ?? "").Trim();
            var preset = BroadcastStyle(style);
            if (preset == "compact" || preset == "bars") return MeterUrl + "?style=moniqi-" + preset + "-v1";
            if (preset != null) return MeterUrl + "?style=" + Uri.EscapeDataString(preset);
            if (style.Length > 4096 || style.IndexOfAny(new[] { '\\', '\r', '\n', '\t' }) >= 0 ||
                !Uri.TryCreate(style, UriKind.Absolute, out var url) || url.Scheme != "https" || url.UserInfo.Length != 0 ||
                url.IsLoopback || url.HostNameType != UriHostNameType.Dns || !url.Host.Contains(".") || url.Port <= 0 ||
                url.Host.TrimEnd('.').EndsWith(".localhost", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("请填写可信 HTTPS 域名地址，不含账号或密码。");
            return MeterUrl + "?style=" + Uri.EscapeDataString(url.AbsoluteUri);
        }
        internal static void Install()
        {
            Directory.CreateDirectory(DirectoryPath);
            foreach (var name in new[] { "ActMeter.html", "MoniqiTimeline.js" })
            using (var reader = new StreamReader(typeof(PracticeOverlayFiles).Assembly.GetManifestResourceStream(name)))
            {
                var destination = Path.Combine(DirectoryPath, name);
                var text = reader.ReadToEnd();
                WritePage(destination, text);
            }
        }

        internal static string RaidbossDirectory(Dictionary<string, object> response)
        {
            var detail = response.TryGetValue("detail", out var details) && details is Dictionary<string, object> nested
                ? nested : response;
            if (!detail.TryGetValue("userLocation", out var location) || !(location is string path) ||
                !Uri.TryCreate(path, UriKind.Absolute, out var uri) || !uri.IsFile || uri.IsUnc || uri.Host.Length != 0 ||
                uri.Query.Length != 0 || uri.Fragment.Length != 0 || !Directory.Exists(uri.LocalPath))
                throw new IOException("ACT 未返回可用的本机 cactbot 用户目录，请在 ACT 中启用 cactbot 并检查用户目录");
            return Path.Combine(uri.LocalPath, "raidboss");
        }

        internal static bool InstallRaidboss(Dictionary<string, object> response)
        {
            var folder = RaidbossDirectory(response);
            Directory.CreateDirectory(folder);
            return WritePage(Path.Combine(folder, "MoniqiTimeline.js"), File.ReadAllText(Path.Combine(DirectoryPath, "MoniqiTimeline.js")));
        }

        private static bool WritePage(string destination, string text)
        {
            if (File.Exists(destination) && File.ReadAllText(destination) == text) return false;
            var temp = destination + "." + Guid.NewGuid().ToString("N");
            try { File.WriteAllText(temp, text, new UTF8Encoding(false)); if (File.Exists(destination)) File.Replace(temp, destination, null); else File.Move(temp, destination); }
            finally { File.Delete(temp); }
            return true;
        }
    }
}


