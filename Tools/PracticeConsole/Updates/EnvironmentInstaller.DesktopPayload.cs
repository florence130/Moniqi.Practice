using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Moniqi.Desktop
{
    internal sealed partial class EnvironmentInstaller
    {
        private const string WindowsBundle = "Moniqi-Practice-Windows.zip";

        private async Task StageDesktopPayload(string target, string stage, ReleaseInfo selected,
            string localFeed, IProgress<string> progress)
        {
            if (selected.consoleFiles != null)
            {
                try
                {
                    if (await StageIndexedFiles(target, stage, selected, localFeed, progress).ConfigureAwait(false)) return;
                }
                catch (ComponentDownload.RouteFailure error) when (error.Problem != ComponentDownload.RouteProblem.Integrity)
                {
                    progress?.Report("分文件下载暂不可用，正在尝试完整包…");
                }
                // Discard only the verified files copied into this private transaction.
                foreach (string name in selected.consoleFiles.Keys) File.Delete(Child(stage, name));
            }
            await StageWindowsBundle(stage, selected, localFeed, progress).ConfigureAwait(false);
            if (selected.consoleFiles != null && selected.consoleFiles.Any(item => !Matches(Child(stage, item.Key), item.Value)))
                throw new InvalidDataException("控制台完整包与文件清单不匹配。");
        }

        private async Task<bool> StageIndexedFiles(string target, string stage, ReleaseInfo selected,
            string localFeed, IProgress<string> progress)
        {
            var files = selected.consoleFiles;
            var sources = new Dictionary<string, string>();
            foreach (var item in files)
            {
                var installed = Child(target, item.Key);
                RequireOrdinaryPath(installed);
                if (Matches(installed, item.Value)) sources.Add(item.Key, installed);
                else if (VerifiedDesktopSource(localFeed, item.Value, DesktopPayload.PackageName(item.Key)) is string path)
                    sources.Add(item.Key, path);
            }
            int count = files.Count - sources.Count;
            if (count > 0 && (string.IsNullOrWhiteSpace(selected.updateBaseUrl) ||
                VerifiedDesktopSource(localFeed, selected.consoleZipHash, WindowsBundle) != null)) return false;
            progress?.Report($"控制台已核对 {files.Count} 个文件，复用 {sources.Count} 个，需要下载 {count} 个。");
            foreach (var item in files)
            {
                if (!sources.TryGetValue(item.Key, out var path))
                {
                    var relative = "packages/" + item.Value.ToLowerInvariant() + "/" + DesktopPayload.PackageName(item.Key);
                    var root = ReleaseInfo.Https(selected.updateBaseUrl.TrimEnd('/') + "/");
                    var url = new Uri(root, relative).AbsoluteUri;
                    path = await Fetch("控制台 · " + item.Key, url, item.Value, progress).ConfigureAwait(false);
                }
                var copy = Child(stage, item.Key);
                File.Copy(path, copy);
                if (!Matches(copy, item.Value)) throw new InvalidDataException("控制台文件校验失败，已停止更新。" + item.Key);
            }
            return true;
        }

        private string VerifiedDesktopSource(string localFeed, string digest, string name)
        {
            var cached = Child(cache, digest + ".package");
            RequireOrdinaryPath(cached);
            if (Matches(cached, digest)) return cached;
            if (string.IsNullOrWhiteSpace(localFeed)) return null;
            var asset = Path.Combine(localFeed, "packages", digest.ToLowerInvariant(), name);
            RequireOrdinaryPath(asset);
            if (!File.Exists(asset)) return null;
            if (!Matches(asset, digest)) throw new InvalidDataException("本地更新文件校验失败。" + name);
            return asset;
        }

        private async Task StageWindowsBundle(string stage, ReleaseInfo selected, string localFeed, IProgress<string> progress)
        {
            var zip = VerifiedDesktopSource(localFeed, selected.consoleZipHash, WindowsBundle);
            if (zip == null)
            {
                var explicitUrl = !string.IsNullOrWhiteSpace(selected.consoleZipUrl);
                var primary = explicitUrl ? selected.consoleZipUrl : selected.FeedConsoleZipUrl;
                if (string.IsNullOrWhiteSpace(primary)) throw new IOException("更新清单未提供控制台发布包下载地址。");
                zip = await Fetch("帮手控制台", primary, selected.consoleZipHash, progress,
                    explicitUrl ? selected.FeedConsoleZipUrl : null).ConfigureAwait(false);
            }
            using (File.OpenRead(zip))
            {
                if (!Matches(zip, selected.consoleZipHash)) throw new InvalidDataException("控制台发布包校验失败。");
                ExtractZipSafely(zip, stage, overwrite: false, consoleBundle: true);
            }
        }

    }
}
