using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
public sealed class PracticeMetadataFixture
{
    public string Offer, Orange, OrangeLauncher, Blue, BlueLauncher;
    public byte[] Files;
    public int FeedCalls, HostCalls;
    public bool HostTimeout;
    public Func<bool, HttpMessageHandler> Factory { get { return redirect => new Handler(this); } }
    public string PackageFailure;
    public int PackageCalls;
    public Func<HttpMessageHandler> PackageFactory { get { return () => new PackageHandler(this); } }
    private sealed class PackageHandler : HttpMessageHandler
    {
        private readonly PracticeMetadataFixture data;
        public PackageHandler(PracticeMetadataFixture data) { this.data = data; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            int call = Interlocked.Increment(ref data.PackageCalls);
            if (data.PackageFailure == "timeout") throw new TaskCanceledException("Download timeout");
            if (data.PackageFailure == "corrupt" || data.PackageFailure == "mixed" && call == 1)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    { RequestMessage = request, Content = new StringContent("wrong archive") });
            throw new HttpRequestException("Download interrupted");
        }
    }
    private sealed class Handler : HttpMessageHandler
    {
        private readonly PracticeMetadataFixture data;
        public Handler(PracticeMetadataFixture data) { this.data = data; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var host = request.RequestUri.Host;
            var path = request.RequestUri.AbsolutePath;
            var response = new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = request };
            if (host == "dalamud-dis.atmoomen.top" || host == "xl-dis.atmoomen.top" ||
                host == "aonyx.ffxiv.wang" || host == "api.github.com")
            {
                Interlocked.Increment(ref data.HostCalls);
                if (data.HostTimeout) throw new TaskCanceledException("Publisher timeout");
                if (path.EndsWith("/RELEASE")) response.Content = new StringContent(data.Orange);
                else if (path.EndsWith("/hashes.json")) response.Content = new ByteArrayContent(data.Files);
                else if (path.EndsWith("/releases.win.json")) response.Content = new StringContent(data.OrangeLauncher);
                else if (host == "aonyx.ffxiv.wang") response.Content = new StringContent(data.Blue);
                else if (path.Contains("/ottercorp/")) response.Content = new StringContent(data.BlueLauncher);
                else throw new InvalidOperationException("Unexpected publisher request");
            }
            else
            {
                Interlocked.Increment(ref data.FeedCalls);
                switch (data.Offer)
                {
                    case "timeout": throw new TaskCanceledException("Feed timeout");
                    case "wait": await Task.Delay(Timeout.Infinite, token).ConfigureAwait(false); break;
                    case "unreachable": throw new HttpRequestException("Feed offline");
                    case "missing": response.StatusCode = HttpStatusCode.NotFound; break;
                    default: response.Content = new StringContent(data.Offer); break;
                }
            }
            return response;
        }
    }
}
