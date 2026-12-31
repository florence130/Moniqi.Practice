using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Moniqi.Desktop
{
    // ResponseHeadersRead completes before the body is read. A .NET Framework
    // response stream can also ignore cancellation while a read is pending.
    internal sealed class ComponentDownload
    {
        internal const long PackageLimit = 128L * 1024 * 1024;
        private readonly HttpClient http;
        private readonly IProgress<string> progress;
        private readonly TimeSpan connect, idle, lifetime, interval;

        internal ComponentDownload(HttpClient http, IProgress<string> progress,
            TimeSpan? connect = null, TimeSpan? idle = null, TimeSpan? lifetime = null, TimeSpan? interval = null)
        {
            this.http = http;
            this.progress = progress;
            this.connect = connect ?? TimeSpan.FromSeconds(15);
            this.idle = idle ?? TimeSpan.FromSeconds(20);
            this.lifetime = lifetime ?? TimeSpan.FromMinutes(20);
            this.interval = interval ?? TimeSpan.FromSeconds(1);
        }

        internal enum RouteProblem { Network, Timeout, Integrity }
        internal sealed class RouteFailure : IOException
        {
            internal RouteProblem Problem { get; }
            internal RouteFailure(string reason, RouteProblem problem = RouteProblem.Network) : base(reason) => Problem = problem;
        }

        internal async Task Save(string component, IReadOnlyList<string> urls, string destination,
            Func<string, bool> verify, long limit = PackageLimit, bool binary = false, Func<bool> canDeferAfterTimeout = null)
        {
            if (urls.Count == 0) throw new ArgumentException("缺少下载地址。");
            var failures = new List<string>();
            RouteProblem? problem = null;
            for (var index = 0; index < urls.Count; ++index)
            {
                var uri = new Uri(urls[index]);
                if (uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length != 0)
                    throw new InvalidDataException("下载地址必须使用 HTTPS。");
                var route = component + " · 线路 " + (index + 1) + "/" + urls.Count;
                if (UpdateRoutes.IsMainlandPackage(uri)) route += " · 内地 CDN";
                var part = destination + "." + Guid.NewGuid().ToString("N") + ".part";
                try
                {
                    var previous = index == 0 ? "" : "（上一条" + failures[index - 1] + "）";
                    progress?.Report(route + " · 正在连接" + previous);
                    await Transfer(uri, route, part, limit, binary).ConfigureAwait(false);
                    if (verify != null && !verify(part)) throw new RouteFailure("文件校验失败", RouteProblem.Integrity);
                    if (File.Exists(destination)) File.Replace(part, destination, null);
                    else File.Move(part, destination);
                    return;
                }
                catch (RouteFailure ex)
                {
                    failures.Add(ex.Message);
                    // A later outage must not turn a rejected payload into an offline login.
                    if (problem != RouteProblem.Integrity)
                        problem = ex.Problem == RouteProblem.Integrity || problem == null || problem == ex.Problem
                            ? ex.Problem : RouteProblem.Network;
                    if (ex.Problem == RouteProblem.Timeout && problem != RouteProblem.Integrity &&
                        index + 1 < urls.Count && canDeferAfterTimeout?.Invoke() == true) break;
                }
                finally { if (File.Exists(part)) File.Delete(part); }
            }
            throw new RouteFailure(component + "下载失败。各线路依次为 " + string.Join("、", failures) + "。请稍后重试或切换网络。",
                problem ?? RouteProblem.Network);
        }

        private async Task Transfer(Uri uri, string route, string part, long limit, bool binary)
        {
            using (var stop = new CancellationTokenSource())
            using (var request = new HttpRequestMessage(HttpMethod.Get, uri))
            {
                if (binary) request.Headers.Accept.ParseAdd("application/octet-stream");
                var clock = Stopwatch.StartNew();
                var lastData = TimeSpan.Zero;
                var nextReport = interval;
                var pulse = Task.Delay(interval, stop.Token);
                long received = 0;
                long? length = null;
                bool connecting = true;

                void Update()
                {
                    var now = clock.Elapsed;
                    var waiting = now - lastData;
                    if (now >= lifetime) throw new RouteFailure("下载超时", RouteProblem.Timeout);
                    if (waiting >= (connecting ? connect : idle))
                        throw new RouteFailure(connecting ? "连接超时" : "连续 " + (int)idle.TotalSeconds + " 秒未收到数据", RouteProblem.Timeout);
                    if (now < nextReport) return;
                    nextReport = now + interval;
                    var status = connecting ? "连接中" : received == 0 ? "等待数据" : FormatSize(received) +
                        (length.HasValue ? " / " + FormatSize(length.Value) : "");
                    if (connecting || received == 0 || waiting.TotalSeconds >= 2)
                        status += " · 已等 " + (int)waiting.TotalSeconds + " 秒";
                    progress?.Report(route + " · " + status);
                }

                async Task<T> Receive<T>(Func<Task<T>> begin)
                {
                    Task<T> pending = null;
                    try
                    {
                        pending = begin();
                        while (!pending.IsCompleted)
                        {
                            if (await Task.WhenAny(pending, pulse).ConfigureAwait(false) == pending) break;
                            pulse = Task.Delay(interval, stop.Token);
                            Update();
                        }
                        return await pending.ConfigureAwait(false);
                    }
                    catch (RouteFailure)
                    {
                        // A late response owns its stream only. It must never write into the next attempt.
                        if (pending != null) _ = DiscardLateResult(pending);
                        stop.Cancel();
                        throw;
                    }
                    catch (OperationCanceledException) { throw new RouteFailure("请求超时", RouteProblem.Timeout); }
                    catch (HttpRequestException) { throw new RouteFailure(connecting ? "连接失败" : "传输中断"); }
                    catch (IOException) { throw new RouteFailure("传输中断"); }
                }

                using (var response = await Receive(() => http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stop.Token)).ConfigureAwait(false))
                {
                    if (!response.IsSuccessStatusCode) throw new RouteFailure("HTTP " + (int)response.StatusCode);
                    if (response.RequestMessage?.RequestUri?.Scheme != Uri.UriSchemeHttps)
                        throw new RouteFailure("重定向未使用 HTTPS", RouteProblem.Integrity);
                    length = response.Content.Headers.ContentLength;
                    if (length > limit) throw new RouteFailure("文件超过大小上限", RouteProblem.Integrity);
                    connecting = false;
                    lastData = clock.Elapsed;
                    using (var input = await Receive(response.Content.ReadAsStreamAsync).ConfigureAwait(false))
                    using (var output = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        var buffer = new byte[81920];
                        while (true)
                        {
                            var n = await Receive(() => input.ReadAsync(buffer, 0, buffer.Length, stop.Token)).ConfigureAwait(false);
                            if (n == 0) break;
                            if (n > limit - received) throw new RouteFailure("文件超过大小上限", RouteProblem.Integrity);
                            lastData = clock.Elapsed;
                            if (received == 0) nextReport = TimeSpan.Zero;
                            received += n;
                            Update();
                            await output.WriteAsync(buffer, 0, n).ConfigureAwait(false);
                        }
                        if (received == 0 || length.HasValue && length != received) throw new RouteFailure("文件未下载完整");
                    }
                }
            }
        }

        private static async Task DiscardLateResult<T>(Task<T> pending)
        {
            try { (await pending.ConfigureAwait(false) as IDisposable)?.Dispose(); }
            catch (Exception) { } // The timed-out request has already been reported.
        }

        private static string FormatSize(long bytes) => bytes >= 1048576 ? (bytes / 1048576d).ToString("0.0") + " MiB"
            : bytes >= 1024 ? (bytes / 1024d).ToString("0.0") + " KiB" : bytes + " B";
    }
}
