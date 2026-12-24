using System;
using System.Collections.Generic;

namespace Moniqi.Desktop
{
    // Only built-in identifiers cross the ACT pipe. Never accept a URL, script or
    // port from another process to open inside ACT's browser.
    internal static class ActSkins
    {
        // OverlayPlugin resources/presets.json (ACTCAFE, 2026-12-13). Keep existing saved keys.
        internal static readonly string[] MeterPresets = {
            "bars", "compact", "kagerou", "faceroll", "horizoverlay", "CMSkin", "MopiMopi2",
            "MopiMopi", "Ikegami", "Ember", "Amethyst", "Skyline", "ZeffUI", LocalMeterFiles.Simple, LocalMeterFiles.Xephero, LocalMeterFiles.Rdmty
        };
        internal static bool Modern(string key) => key == "Ember" || key == "Skyline" || key == "ZeffUI" || LocalMeterFiles.IsLocal(key);
        internal static bool StringIsActive(string key) => key == "MopiMopi2" || key == "MopiMopi" || key == "Amethyst" || key == "kagerou";
        private const string Cafe = "https://overlays.ffcafe.cn/";
        private static readonly Dictionary<string, string> Sites = new Dictionary<string, string>
        {
            ["kagerou"] = "https://hibiyasleep.github.io/kagerou/overlay/",
            ["horizoverlay"] = Cafe + "horizoverlay/", ["CMSkin"] = Cafe + "canisminor/",
            ["MopiMopi2"] = Cafe + "mopimopi2/", ["MopiMopi"] = Cafe + "mopimopi/",
            ["Ikegami"] = Cafe + "ikegami/", ["Ember"] = Cafe + "ember/", ["Amethyst"] = Cafe + "amethyst/",
            ["Skyline"] = Cafe + "skyline/", ["ZeffUI"] = Cafe + "zeffui/",
            [LocalMeterFiles.Simple] = "miniparse.html", ["faceroll"] = "faceroll.html",
            [LocalMeterFiles.Xephero] = "ui/dps/xephero/xephero-cactbot.html",
            [LocalMeterFiles.Rdmty] = "ui/dps/rdmty/dps.html"
        };
        internal static bool CanOpen(string key) => key != null && Sites.ContainsKey(key);
        internal static string Address(string key, int port)
        {
            if (port < 1 || port > 65535 || !CanOpen(key)) return null;
            var ws = "ws://127.0.0.1:" + port;
            var page = Sites[key];
            if (LocalMeterFiles.IsLocal(key)) return "http://127.0.0.1:" + port + "/" + page + "?OVERLAY_WS=" + ws + "/ws";
            if (Modern(key)) return page + "?OVERLAY_WS=" + ws + "/ws" + (key == "Ember" ? "?fake" : "");
            return page + "?HOST_PORT=" + ws + (key is "horizoverlay" or "Amethyst" ? "/" : "");
        }

        // A saved bridge is a specific DPS page. Other bridges may belong to a
        // different preset or a private URL and must keep their own page alive.
        internal static bool MatchesBridge(string url, string style)
        {
            if (!CanOpen(style) || string.IsNullOrEmpty(url)) return false;
            int query = url.IndexOf('?'), fragment = url.IndexOf('#');
            if (query < 0 || fragment >= 0 && fragment < query) return false;
            var args = url.Substring(query + 1, (fragment < 0 ? url.Length : fragment) - query - 1);
            foreach (var pair in args.Split('&'))
            {
                if (!pair.StartsWith("style=", StringComparison.Ordinal)) continue;
                return string.Equals(Uri.UnescapeDataString(pair.Substring(6).Replace('+', ' ')), style, StringComparison.Ordinal);
            }
            return false;
        }

        internal static string Identify(string url)
        {
            // In a legacy .NET Framework host, file URL queries become part of AbsolutePath
            // (ActMeter.html%3Fstyle=...). Classify only the original path, before Uri escaping.
            if (string.IsNullOrWhiteSpace(url)) return null;
            int suffix = url.IndexOfAny(new[] { '?', '#' });
            string address = suffix < 0 ? url : url.Substring(0, suffix);
            if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.UserInfo.Length != 0) return null;
            if (uri.IsFile && !uri.IsUnc)
            {
                if (uri.AbsolutePath.EndsWith("/Overlays/ActMeter.html", StringComparison.OrdinalIgnoreCase)) return "bridge";
                if (uri.AbsolutePath.EndsWith("/resources/miniparse.html", StringComparison.OrdinalIgnoreCase)) return LocalMeterFiles.Simple;
                if (uri.AbsolutePath.EndsWith("/dps/xephero/xephero-cactbot.html", StringComparison.OrdinalIgnoreCase)) return LocalMeterFiles.Xephero;
                if (uri.AbsolutePath.EndsWith("/dps/rdmty/dps.html", StringComparison.OrdinalIgnoreCase)) return LocalMeterFiles.Rdmty;
                return null;
            }
            if (uri.Scheme != "https" || !uri.IsDefaultPort) return null;
            string page = uri.GetLeftPart(UriPartial.Path);
            if (page.EndsWith("/index.html", StringComparison.OrdinalIgnoreCase)) page = page.Substring(0, page.Length - 10);
            page = page.TrimEnd('/') + "/";
            if (page == Cafe + "kagerou/overlay/") return "kagerou";
            if (page == "https://haeruhaeru.github.io/mopimopi/") return "MopiMopi";
            if (page == Cafe + "faceroll/") return "faceroll";
            foreach (var item in Sites) if (string.Equals(item.Value, page, StringComparison.OrdinalIgnoreCase)) return item.Key;
            return null;
        }
    }
}
