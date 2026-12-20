using System;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;

namespace Moniqi.Desktop
{
    internal sealed partial class EnvironmentInstaller
    {
        // The CN portable URL tracks the newest release. Only the full package has a versioned URL.
        private const string LauncherFullUrl = "https://s3.ffxiv.wang/xivlauncher-cn/XIVLauncherCN-6.8.0-2-full.nupkg";
        private const string LauncherFullHash = "E37C313B75DFE59E88609A3A179AF12DA464CC48B25FDB98C6E481810425EC0C";

        private async Task<(string archive, bool isFullPackage)> ResolveLauncherArchive(IProgress<string> progress)
        {
            const string fileName = "XIVLauncherCN-win-Portable.7z";
            var local = Path.Combine(bundle, fileName);
            if (Matches(local, LauncherPackageHash)) return (local, false);
            var portable = Path.Combine(cache, LauncherPackageHash + ".package");
            if (Matches(portable, LauncherPackageHash)) return (portable, false);

            try
            {
                var full = await Fetch("国服启动器（国内）", LauncherFullUrl, LauncherFullHash, progress).ConfigureAwait(false);
                return (full, true);
            }
            catch (ComponentDownload.RouteFailure domestic)
            {
                progress?.Report("国服启动器国内线路不可用，正在切换至 GitHub 和备用线路…");
                try
                {
                    var archive = await Fetch("国服启动器（备用）", "https://github.com/ottercorp/FFXIVQuickLauncher/releases/download/6.8.0-2/" + fileName,
                        LauncherPackageHash, progress, "https://api.github.com/repos/ottercorp/FFXIVQuickLauncher/releases/assets/422339098").ConfigureAwait(false);
                    return (archive, false);
                }
                catch (ComponentDownload.RouteFailure fallback)
                {
                    throw new IOException(domestic.Message + " " + fallback.Message, fallback);
                }
            }
        }

        // Reproduce the pinned portable tree. Never run the package installer or its update hooks.
        private static void ExtractLauncherFullPackage(string archive, string root)
        {
            const string prefix = "lib/app/";
            using (var zip = ZipFile.OpenRead(archive))
            {
                foreach (var entry in zip.Entries)
                {
                    if (!entry.FullName.StartsWith(prefix, StringComparison.Ordinal) || entry.Name.Length == 0) continue;
                    var relative = entry.FullName.Substring(prefix.Length);
                    var name = relative == "Squirrel.exe" ? "Update.exe" :
                        relative == "XIVLauncherCN_ExecutionStub.exe" ? "XIVLauncherCN.exe" : "current/" + relative;
                    var target = Child(root, name);
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    entry.ExtractToFile(target);
                }
            }
            File.WriteAllBytes(Child(root, ".portable"), Array.Empty<byte>());
        }
    }
}
