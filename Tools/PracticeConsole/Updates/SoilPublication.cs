using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Moniqi.Desktop;

internal sealed partial class EnvironmentInstaller
{
    private const string SoilPublisher = "Dalamud-DailyRoutines/Dalamud";

    // Exact publisher list/archive pairs allow local inspection without GitHub.
    // The selected plugin still has to pass the native layout check.
    private static readonly Dictionary<string, string> PublishedSoilArchives = new(StringComparer.Ordinal) {
        ["CE366CA880AB5519A69226161CBCC097650A53D4FF75DF9643D8A9EF63B94D4C"] =
            "D7400255A1F66C5F4BB68224E1C183E1742FC005A32DDE86A925016513F6917C",
        ["D1AFA12E1D8A5FED86B1CDBF2FB5B0269080F610FC95E45A2238F8D11EEFDB64"] =
            "65D925B1B5E7A18CF376CD7D81BA12BE2C76FA05B34784CF81936AD30B2C0CD8"
    };

    private sealed class SoilPublicationPendingException : IOException
    {
        internal SoilPublicationPendingException()
            : base("橙月两个官方来源的卫月文件清单尚未同步。已保留原插件和卫月，请稍后再检查更新。") { }
    }

    private static async Task<string> SoilArchiveDigest(HttpClient http, string tag, string list, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (PublishedSoilArchives.TryGetValue(list, out var digest)) return digest;
        var publication = await ReadSoilPublication(http, SoilReleaseName(tag), cancellation).ConfigureAwait(false);
        if (publication.tag_name != tag) throw new InvalidDataException("橙月官方发行号与请求不一致。");
        var archive = publication.Digest("latest.7z");
        if (publication.Digest("hashes.json") != list) throw new SoilPublicationPendingException();
        return archive;
    }

    private static async Task<Publication> ReadSoilPublication(HttpClient http, string tag, CancellationToken cancellation)
    {
        async Task<string> Read(string url, CancellationToken token)
        {
            using var response = await http.GetAsync(url, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (response.RequestMessage?.RequestUri != new Uri(url)) throw new InvalidDataException("橙月官方发行清单地址已更改。");
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        }

        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        attempt.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            var json = await Read("https://api.github.com/repos/" + SoilPublisher + "/releases/tags/" + tag, attempt.Token).ConfigureAwait(false);
            return ParsePublication(json);
        }
        catch (Exception ex) when (!cancellation.IsCancellationRequested && IsTransportFailure(ex))
        {
            // GitHub's API rate limit does not apply to its official release asset list.
            var html = await Read("https://github.com/" + SoilPublisher + "/releases/expanded_assets/" + tag, cancellation).ConfigureAwait(false);
            return ParseSoilAssets(tag, html);
        }
    }

    private static Publication ParseSoilAssets(string tag, string html)
    {
        if (string.IsNullOrEmpty(html) || html.Length > 1048576) throw new InvalidDataException("橙月官方发行列表无效。");
        var prefix = "/" + SoilPublisher + "/releases/download/" + SoilReleaseName(tag) + "/";
        var assets = new List<Asset>();
        MatchCollection Find(string input, string pattern) => Regex.Matches(input, pattern,
            RegexOptions.CultureInvariant | RegexOptions.Singleline, TimeSpan.FromMilliseconds(250));
        try
        {
            foreach (Match row in Find(html, @"<li\b[^>]*>(.*?)</li>"))
            {
                var body = row.Groups[1].Value;
                var links = Find(body, @"<a\s+[^>]*?\bhref=""([^""]+)""");
                if (links.Count != 1) continue;
                var path = links[0].Groups[1].Value;
                if (path != prefix + "latest.7z" && path != prefix + "hashes.json") continue;
                var hashes = Find(body, @"<clipboard-copy\s+[^>]*?\bvalue=""([^""]*)""");
                if (hashes.Count != 1) throw new InvalidDataException("橙月官方发行文件缺少唯一校验值。");
                assets.Add(new Asset { name = path.Substring(prefix.Length), digest = hashes[0].Groups[1].Value });
            }
        }
        catch (RegexMatchTimeoutException ex) { throw new InvalidDataException("橙月官方发行列表格式异常。", ex); }
        var publication = new Publication { tag_name = tag, assets = assets };
        publication.Digest("hashes.json");
        publication.Digest("latest.7z");
        return publication;
    }
}
