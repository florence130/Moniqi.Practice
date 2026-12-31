using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Moniqi.Desktop
{
    internal sealed partial class EnvironmentInstaller
    {
        // A package hash can be checked locally. A new hash or compatibility
        // decision cannot be delegated to any single third-party mirror.
        private async Task<byte[]> PublishedMetadata(Uri origin, int limit, CancellationToken cancellation)
        {
            var mirrors = UpdateRoutes.MetadataFallbacks(origin);
            using (var http = new HttpClient(CreateMetadataHandler())
            {
                MaxResponseContentBufferSize = limit,
                Timeout = TimeSpan.FromSeconds(mirrors == null ? 10 : 3)
            })
            {
                async Task<byte[]> Read(Uri uri, bool authoritative)
                {
                    using (var response = await http.GetAsync(uri, cancellation).ConfigureAwait(false))
                    {
                        cancellation.ThrowIfCancellationRequested();
                        if (response.RequestMessage?.RequestUri is Uri final && final != uri)
                            throw new InvalidDataException("更新清单来源已变化，已停止本次更新。");
                        if (authoritative && response.StatusCode == HttpStatusCode.NotFound) return null;
                        response.EnsureSuccessStatusCode();
                        return await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
                    }
                }
                try { return await Read(origin, true).ConfigureAwait(false); }
                catch (Exception ex) when (mirrors != null && !cancellation.IsCancellationRequested && IsTransportFailure(ex))
                {
                    // The CDN fronts may share a cache. Require a byte-for-byte
                    // match from a separate GitHub relay, even when both agree.
                    async Task<byte[]> TryRead(Uri url)
                    {
                        try { return await Read(url, false).ConfigureAwait(false); }
                        catch (Exception error) when (!cancellation.IsCancellationRequested && IsTransportFailure(error))
                        { return null; }
                    }
                    var relay = TryRead(mirrors.Relay);
                    var local = TryRead(mirrors.LocalCdn);
                    var global = TryRead(mirrors.GlobalCdn);
                    await Task.WhenAll(relay, local, global).ConfigureAwait(false);
                    cancellation.ThrowIfCancellationRequested();
                    var reference = await relay;
                    var cdns = new[] { await local, await global }.Where(bytes => bytes != null).ToArray();
                    if (reference == null || cdns.Length == 0)
                        throw new HttpRequestException("暂时无法交叉核对帮手更新清单。", ex);
                    if (cdns.All(bytes => bytes.SequenceEqual(reference))) return reference;
                    throw new InvalidDataException("不同线路返回的更新清单不一致，已保留本机版本。");
                }
            }
        }

        private static bool IsTransportFailure(Exception ex) => ex is HttpRequestException || ex is OperationCanceledException;
    }
}
