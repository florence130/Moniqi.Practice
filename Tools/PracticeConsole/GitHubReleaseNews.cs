using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Moniqi.Desktop
{
    // Public release notes are display data only. Installation always resolves the CN update manifest again.
    internal sealed class GitHubReleaseNews : IDisposable
    {
        private const string Repository = "florence130/Moniqi.Practice";
        internal const string Feed = "https://raw.githubusercontent.com/" + Repository + "/updates";
        private const string Releases = "https://github.com/" + Repository + "/releases/";
        internal const string LatestWindows = Releases + "latest/download/Moniqi-Practice-Windows.zip";
        private const string Latest = "https://api.github.com/repos/" + Repository + "/releases/latest";
        private readonly HttpClient http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        {
            Timeout = TimeSpan.FromSeconds(7),
            MaxResponseContentBufferSize = 256 * 1024
        };
        private EntityTagHeaderValue etag;
        private DateTime nextRequest;
        private Publication cached;

        internal sealed class Publication
        {
            public string tag_name { get; set; }
            public bool? draft { get; set; }
            public bool? prerelease { get; set; }
            public string body { get; set; }
            internal string Version => UpdateInspection.Number(tag_name.TrimStart('v', 'V')).ToString();
        }

        internal static bool IsOfficial(string source, ReleaseInfo bundled) =>
            string.Equals((string.IsNullOrWhiteSpace(source) ? bundled.updateBaseUrl : source)?.Trim().TrimEnd('/'),
                Feed, StringComparison.OrdinalIgnoreCase);

        private static bool ValidTag(string tag) =>
            Regex.IsMatch(tag ?? "", @"\A[vV]?[0-9]{1,6}(?:\.[0-9]{1,6}){2,3}\z") &&
            Version.TryParse(tag.TrimStart('v', 'V'), out _);

        internal static string ReleasePage(string tag) => ValidTag(tag) ? Releases + "tag/" + tag : null;

        internal static string LatestTag(Uri redirect)
        {
            if (redirect == null || !redirect.IsAbsoluteUri) return null;
            var tag = redirect.Segments.LastOrDefault();
            return redirect.AbsoluteUri == ReleasePage(tag) ? tag : null;
        }

        internal static string PackageTag(ReleaseInfo offer)
        {
            if (offer == null) return null;
            var tag = offer.version == "1.0.3.1" ? "v1.0.3.0" : "v" + offer.version;
            var prefix = Releases + "download/" + tag + "/";
            return ValidTag(tag) && (offer.pluginUrl == prefix + offer.ArchiveName ||
                offer.consoleZipUrl == prefix + "Moniqi-Practice-Windows.zip") ? tag : null;
        }

        internal static Publication Parse(string text)
        {
            var item = new JavaScriptSerializer { MaxJsonLength = 262144 }.Deserialize<Publication>(text);
            if (item == null || item.draft != false || item.prerelease != false || !ValidTag(item.tag_name)) return null;
            item.body = Preview(item.body);
            return item;
        }

        internal static string Preview(string text)
        {
            // Render a bounded plain-text preview. Never open a URL supplied by a release body.
            var lines = (text ?? "").Replace("\r", "").Split('\n')
                .Select(line => line.Trim().TrimStart('#', '*', '-', ' ', '•', '>'))
                .Where(line => line.Length > 0 && !line.StartsWith("![") && !line.StartsWith("<") &&
                    !line.StartsWith("```") && !line.StartsWith("|"))
                .Take(5)
                .Select(line => Regex.Replace(line, @"\[([^\]]{1,180})\]\([^)]{1,2048}\)", "$1")
                    .Replace("**", "").Replace("`", ""));
            var preview = string.Join("\n", lines);
            if (preview.Length > 240)
                preview = preview.Substring(0, char.IsHighSurrogate(preview[238]) ? 238 : 239).TrimEnd() + "…";
            return preview;
        }

        // The public latest-release redirect can still identify the version when the API quota is exhausted.
        // Do not follow it or use its target to download a package.
        private async Task<Publication> ReadLatestTag(CancellationToken cancellation)
        {
            using (var request = new HttpRequestMessage(HttpMethod.Head, Releases + "latest"))
            using (var response = await http.SendAsync(request, cancellation).ConfigureAwait(false))
            {
                var tag = LatestTag(response.Headers.Location);
                if (tag == null || tag == cached?.tag_name || (int)response.StatusCode / 100 != 3) return cached;
                etag = null;
                return cached = new Publication { tag_name = tag, draft = false, prerelease = false };
            }
        }

        internal async Task<Publication> Read(CancellationToken cancellation)
        {
            if (DateTime.UtcNow < nextRequest) return cached;
            nextRequest = DateTime.UtcNow.AddMinutes(1);
            using (var request = new HttpRequestMessage(HttpMethod.Get, Latest))
            {
                request.Headers.UserAgent.ParseAdd("TataruHelper-Console/" + typeof(GitHubReleaseNews).Assembly.GetName().Version);
                request.Headers.Accept.ParseAdd("application/vnd.github+json");
                if (etag != null) request.Headers.IfNoneMatch.Add(etag);
                using (var response = await http.SendAsync(request, cancellation).ConfigureAwait(false))
                {
                    if (response.StatusCode == HttpStatusCode.NotModified) return cached;
                    if (response.StatusCode == HttpStatusCode.Forbidden || (int)response.StatusCode == 429)
                    {
                        var retry = response.Headers.RetryAfter;
                        nextRequest = retry?.Date?.UtcDateTime ?? DateTime.UtcNow.Add(retry?.Delta ?? TimeSpan.FromMinutes(15));
                        if (response.Headers.TryGetValues("X-RateLimit-Reset", out var reset) &&
                            long.TryParse(reset.FirstOrDefault(), out var until) && until > 0 && until < 253402300800L)
                        {
                            var limit = DateTimeOffset.FromUnixTimeSeconds(until).UtcDateTime;
                            if (limit > nextRequest) nextRequest = limit;
                        }
                        return await ReadLatestTag(cancellation).ConfigureAwait(false);
                    }
                    response.EnsureSuccessStatusCode();
                    cached = Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                    etag = response.Headers.ETag;
                    return cached;
                }
            }
        }

        public void Dispose() => http.Dispose();
    }
}
