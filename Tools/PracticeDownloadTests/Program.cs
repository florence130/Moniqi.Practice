using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Moniqi.Desktop;

internal static class Program
{
    private sealed class Routes : HttpMessageHandler, IProgress<string>
    {
        public readonly List<string> Updates = new List<string>();
        public readonly Queue<Func<HttpRequestMessage, Task<HttpResponseMessage>>> Replies =
            new Queue<Func<HttpRequestMessage, Task<HttpResponseMessage>>>();
        public void Report(string message) => Updates.Add(message);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (!request.Headers.Accept.Any(x => x.MediaType == "application/octet-stream"))
                throw new Exception("Missing GitHub asset Accept header");
            return Replies.Dequeue()(request);
        }

        internal void Body(Stream stream, int? length = null, HttpStatusCode code = HttpStatusCode.OK)
        {
            Replies.Enqueue(request =>
            {
                var response = new HttpResponseMessage(code) { RequestMessage = request, Content = new StreamContent(stream) };
                response.Content.Headers.ContentLength = length;
                return Task.FromResult(response);
            });
        }
    }

    // Deliberately ignore cancellation, as can happen during a pending net48 socket read.
    private sealed class Data : MemoryStream
    {
        internal readonly TaskCompletionSource<int> Late = new TaskCompletionSource<int>();
        internal bool Closed;
        private readonly int count, delay;
        private int sent;
        internal Data(int count, int delay = 0) { this.count = count; this.delay = delay; }
        public override bool CanSeek => false;
        public override async Task<int> ReadAsync(byte[] buffer, int offset, int size, CancellationToken token)
        {
            if (delay > 0) await Task.Delay(delay);
            if (sent == count) return delay > 0 ? 0 : await Late.Task;
            buffer[offset] = (byte)++sent;
            return 1;
        }
        protected override void Dispose(bool disposing) { Closed = true; base.Dispose(disposing); }
    }

    private static int passed;
    private static void Check(bool condition, string label)
    {
        if (!condition) throw new Exception(label);
        Console.WriteLine("PASS " + label);
        ++passed;
    }

    private static readonly byte[] Valid = { 1, 2, 3 };
    private static readonly byte[] Original = { 11, 12 };
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "MoniqiDownloadTest-" + Guid.NewGuid().ToString("N"));
    private static readonly string Target = Path.Combine(Root, "test.package");

    private static async Task Run(Routes routes, bool success, long limit = 64, int lifetime = 4000, ComponentDownload.RouteProblem? expected = null)
    {
        File.WriteAllBytes(Target, Original);
        using var http = new HttpClient(routes);
        var download = new ComponentDownload(http, routes, TimeSpan.FromMilliseconds(240), TimeSpan.FromMilliseconds(240),
            TimeSpan.FromMilliseconds(lifetime), TimeSpan.FromMilliseconds(25));
        var urls = Enumerable.Range(1, routes.Replies.Count).Select(n => "https://example.org/" + n + "?private=secret").ToArray();
        try
        {
            var save = download.Save("国服启动器", urls, Target, path => File.ReadAllBytes(path).SequenceEqual(Valid), limit, true);
            if (await Task.WhenAny(save, Task.Delay(5000)) != save) throw new Exception("Unbounded download wait");
            await save;
            if (!success) throw new Exception("Unexpected success");
        }
        catch (IOException ex) when (!success)
        {
            routes.Report(ex.Message);
            if (expected.HasValue) Check(ex is ComponentDownload.RouteFailure failure && failure.Problem == expected,
                "Download failure retains " + expected + " without inspecting error text");
        }
        if (!File.ReadAllBytes(Target).SequenceEqual(success ? Valid : Original) ||
            Directory.EnumerateFiles(Root, "*.part").Any() || routes.Updates.Any(x => x.Contains("secret")))
            throw new Exception("Cache, temporary file or URL privacy failure");
    }

    private static async Task Main()
    {
        Directory.CreateDirectory(Root);
        try
        {
            var pending = new TaskCompletionSource<HttpResponseMessage>();
            var routes = new Routes();
            routes.Replies.Enqueue(_ => pending.Task);
            routes.Body(new MemoryStream(Valid), 3);
            await Run(routes, true);
            Check(routes.Updates.Any(s => s.Contains("2/2") && s.Contains("连接超时")), "Missing headers switch to a working route");
            var late = new Data(0);
            pending.SetResult(new HttpResponseMessage { Content = new StreamContent(late) });
            for (var i = 0; i < 50 && !late.Closed; ++i) await Task.Delay(10);
            Check(late.Closed, "Late response is disposed without reopening the cache");

            foreach (var initial in new[] { 0, 1 })
            {
                routes = new Routes();
                var stalled = new Data(initial);
                routes.Body(stalled);
                routes.Body(new MemoryStream(Valid));
                await Run(routes, true);
                Check(stalled.Closed && routes.Updates.Any(s => s.Contains("未收到数据")) &&
                      routes.Updates.Any(s => s.Contains(initial == 0 ? "等待数据" : "1 B")), "Stall after " + initial + " bytes is visible and bounded");
                stalled.Late.SetResult(1);
                Check(File.ReadAllBytes(Target).SequenceEqual(Valid), "A stale read cannot replace a verified file");
            }

            routes = new Routes();
            routes.Body(new Data(3, 95));
            await Run(routes, true);
            Check(routes.Updates.Any(s => s.Contains("2 B")) && routes.Updates.All(s => !s.Contains("超时")),
                "Slow progress resets the idle deadline without a Content-Length");

            routes = new Routes();
            routes.Body(new MemoryStream(), code: HttpStatusCode.Forbidden);
            routes.Replies.Enqueue(_ => Task.FromException<HttpResponseMessage>(new HttpRequestException("secret")));
            routes.Body(new MemoryStream(new byte[] { 8, 8, 8 }));
            routes.Body(new MemoryStream(Valid), 3);
            await Run(routes, true);
            Check(routes.Updates.Any(s => s.Contains("HTTP 403")) && routes.Updates.Any(s => s.Contains("连接失败")) &&
                routes.Updates.Any(s => s.Contains("4/4") && s.Contains("校验失败")), "Throttling, network failure and wrong hash fall through to route four");

            routes = new Routes();
            routes.Body(new MemoryStream(Valid), 6);
            routes.Body(new MemoryStream(Valid), 2);
            routes.Body(new MemoryStream(Valid));
            await Run(routes, false, 2);
            Check(routes.Updates.Last().Contains("超过大小上限") && routes.Updates.Last().Contains("国服启动器"), "Declared and streamed size limits protect the existing cache");

            routes = new Routes();
            routes.Body(new MemoryStream(Valid), 5);
            routes.Body(new MemoryStream());
            routes.Body(new MemoryStream(new byte[] { 7 }));
            await Run(routes, false);
            Check(routes.Updates.Last().Contains("文件未下载完整") && routes.Updates.Last().Contains("校验失败"), "Truncated, empty and corrupt payloads leave no partial files");

            routes = new Routes();
            routes.Replies.Enqueue(request => Task.FromResult(new HttpResponseMessage {
                RequestMessage = new HttpRequestMessage(HttpMethod.Get, "http://example.org/insecure"),
                Content = new ByteArrayContent(Valid) }));
            await Run(routes, false);
            Check(routes.Updates.Last().Contains("HTTPS"), "Insecure redirects cannot publish an otherwise valid file");

            routes = new Routes();
            routes.Body(new Data(100, 45));
            await Run(routes, false, lifetime: 300, expected: ComponentDownload.RouteProblem.Timeout);
            Check(routes.Updates.Last().Contains("下载超时"), "Endless drips cannot hold one route forever");
            routes = new Routes();
            routes.Body(new MemoryStream(new byte[] { 7 }));
            await Run(routes, false, expected: ComponentDownload.RouteProblem.Integrity);
            Console.WriteLine(passed + " component download checks passed.");
        }
        finally
        {
            File.Delete(Target);
            Directory.Delete(Root);
        }
    }
}
