using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Moniqi.Desktop
{
    // Content-addressed downloads can use any transport. Only reproduce public
    // project paths. A custom feed, query, fragment or port stays on its origin.
    internal static class UpdateRoutes
    {
        internal const string Repository = "florence130/Moniqi.Practice";
        internal const string Feed = "https://raw.githubusercontent.com/" + Repository + "/updates";
        private const string CdnPath = "/gh/" + Repository + "@updates/";
        private const string Mainland = "https://cdn.jsdmirror.com" + CdnPath;
        private const string JsDelivr = "https://cdn.jsdelivr.net" + CdnPath;
        private const string Fastly = "https://fastly.jsdelivr.net" + CdnPath;
        private const string Proxy = "https://gh-proxy.com/";
        private const string Fast = "https://ghfast.top/";
        private const string Official = Feed + "/";
        private static readonly Regex Package = new Regex(@"\Apackages/[0-9a-f]{64}/(?:(?:tataruhelper(?:-soil)?|Moniqi-Practice-Windows)\.zip|Moniqi-Desktop-File\.bin)\z");
        private static readonly Regex Metadata = new Regex(@"\A(?:desktop/[0-9.]+|compatibility/[0-9.]+/(?:blue|soil)/[0-9a-f]{64})\.json\z");

        private static string Relative(Uri url)
        {
            if (!url.AbsoluteUri.StartsWith(Official, StringComparison.Ordinal) || url.Query.Length != 0 ||
                url.Fragment.Length != 0 || !url.IsDefaultPort || url.UserInfo.Length != 0) return null;
            var relative = url.AbsoluteUri.Substring(Official.Length);
            return Regex.IsMatch(relative, @"\A[a-zA-Z0-9._/-]+\z") ? relative : null;
        }

        internal sealed class MetadataMirrors
        {
            internal readonly Uri LocalCdn, GlobalCdn, Relay;
            internal MetadataMirrors(string path)
            {
                LocalCdn = new Uri(Mainland + path);
                GlobalCdn = new Uri(JsDelivr + path);
                Relay = new Uri(Proxy + Official + path);
            }
        }

        internal static MetadataMirrors MetadataFallbacks(Uri origin)
        {
            var path = Relative(origin);
            return path != null && Metadata.IsMatch(path) ? new MetadataMirrors(path) : null;
        }

        internal static bool IsMainlandPackage(Uri address) =>
            address.AbsoluteUri.StartsWith(Mainland, StringComparison.Ordinal) &&
            Package.IsMatch(address.AbsoluteUri.Substring(Mainland.Length));

        internal static IReadOnlyList<string> Downloads(params string[] addresses)
        {
            var main = new List<string>();
            var local = new List<string>();
            var alternatives = new List<string>();
            foreach (var address in addresses ?? Array.Empty<string>())
            {
                if (!Uri.TryCreate(address?.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
                    uri.UserInfo.Length != 0 || uri.Fragment.Length != 0) continue;
                main.Add(uri.AbsoluteUri);
                var path = Relative(uri);
                if (path != null)
                {
                    if (Package.IsMatch(path)) local.Add(Mainland + path);
                    alternatives.Add(JsDelivr + path);
                    alternatives.Add(Fastly + path);
                }
                else if (uri.Host != "github.com" || !uri.IsDefaultPort || uri.Query.Length != 0 ||
                    !Regex.IsMatch(uri.AbsolutePath, @"\A/(?:florence130/Moniqi\.Practice|ottercorp/FFXIVQuickLauncher|AtmoOmen/FFXIVQuickLauncher|Dalamud-DailyRoutines/Dalamud)/releases/download/[a-zA-Z0-9._-]+/[a-zA-Z0-9._-]+\z"))
                    continue;
                alternatives.Add(Proxy + uri.AbsoluteUri);
                alternatives.Add(Fast + uri.AbsoluteUri);
            }
            return local.Concat(main).Concat(alternatives).Distinct(StringComparer.Ordinal).ToArray();
        }
    }
}
