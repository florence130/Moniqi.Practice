using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using AnoMech.Cn;
using SharpCompress.Archives.SevenZip;

namespace Moniqi.Desktop
{
    internal sealed class FrameworkPendingException : InvalidOperationException
    {
        internal FrameworkPendingException(string channel, string version)
            : base(channel + "卫月 " + version + " 的接口或游戏结构尚未通过兼容性验证。请稍后重新检查更新，无需重复安装。") { }
    }

    internal sealed partial class EnvironmentInstaller
    {
        private sealed class Publication
        {
            public string tag_name { get; set; }
            public bool? draft { get; set; }
            public bool? prerelease { get; set; }
            public List<Asset> assets { get; set; }
            internal string Digest(string name)
            {
                var found = assets?.Where(a => a?.name == name).ToArray();
                if (found?.Length != 1 || !Regex.IsMatch(found[0].digest ?? "", @"\Asha256:[a-fA-F0-9]{64}\z"))
                    throw new InvalidDataException("官方发行包缺少有效的文件校验值。");
                return found[0].digest.Substring(7).ToUpperInvariant();
            }
        }
        private sealed class Asset
        {
            public string name { get; set; }
            public string digest { get; set; }
        }
        private sealed class LauncherFeed { public List<LauncherAsset> Assets { get; set; } }
        private sealed class LauncherAsset
        {
            public string Type { get; set; }
            public string Version { get; set; }
            public string SHA256 { get; set; }
            public string FileName { get; set; }
            public string PackageId { get; set; }
        }
        private static Publication ParsePublication(string json)
        {
            var item = new JavaScriptSerializer().Deserialize<Publication>(json);
            if (item?.draft != false || item.prerelease != false || string.IsNullOrWhiteSpace(item.tag_name))
                throw new InvalidDataException("官方发行清单无效。");
            return item;
        }

        private static Dictionary<string, string> ValidateFileList(string json)
        {
            Dictionary<string, string> files;
            try { files = new JavaScriptSerializer().Deserialize<Dictionary<string, string>>(json); }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException)
            { throw new InvalidDataException("官方文件清单无效。", ex); }
            if (files == null || new[] { "Dalamud.dll", "FFXIVClientStructs.dll", "Dalamud.Injector.exe",
                    "Lumina.dll", "Lumina.Excel.dll", "InteropGenerator.Runtime.dll", "Dalamud.Bindings.ImGui.dll" }
                .Any(name => !files.ContainsKey(name)) || files.Any(p =>
                    !Regex.IsMatch(p.Value ?? "", @"\A[0-9A-Fa-f]{32}\z") ||
                    p.Key.Split('/', '\\').Any(part => part == "" || part == "." || part == ".." || part.Contains(":"))))
                throw new InvalidDataException("官方文件清单不完整或路径无效。");
            return files;
        }

        // A changed native layout needs a separate, exact review from the project's
        // official feed. Never use a custom package source as a compatibility authority.
        private static async Task<bool> HasStructsReview(CnFrameworkPatch patch)
        {
            var url = GitHubReleaseNews.Feed + "/compatibility/" + CnClientRelease.Current.GameVersion +
                "/" + patch.Channel + "/" + patch.Archive.ToLowerInvariant() + ".json";
            using (var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
                { Timeout = TimeSpan.FromSeconds(8), MaxResponseContentBufferSize = 8192 })
            {
                try
                {
                    using (var response = await http.GetAsync(url).ConfigureAwait(false))
                    {
                        if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return false;
                        response.EnsureSuccessStatusCode();
                        return patch.Matches(CnFrameworkPatch.Decode(await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false)));
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException || ex is OperationCanceledException ||
                    ex is System.Runtime.Serialization.SerializationException)
                {
                    throw new IOException("暂时无法核对卫月的游戏结构兼容记录，请稍后重试。已保留现有插件。", ex);
                }
            }
        }

        private async Task VerifyPatch(string root, string archive, string digest, string label, Version advertised = null)
        {
            var name = IsSoil ? "soil" : "blue";
            if (!Regex.IsMatch(archive ?? "", @"\A[A-F0-9]{64}\z") || !OfficialFilesReady(root, digest))
                throw new InvalidDataException("卫月官方发行包或组件校验失败。");
            var patch = CnFrameworkPatch.Inspect(root, name, archive, digest, advertised);
            if (patch == null || (patch.NeedsReview && !await HasStructsReview(patch).ConfigureAwait(false)))
                throw new FrameworkPendingException(IsSoil ? "橙月" : "蓝月", label);
            RequireOrdinaryPath(Path.Combine(profile, "moniqi-install"));
            patch.Save(root);
        }

        private const string BlueInfo = "https://aonyx.ffxiv.wang/Dalamud/Release/VersionInfo?track=release";
        private sealed class BlueTarget
        {
            public string AssemblyVersion { get; set; }
            public string SupportedGameVer { get; set; }
            public string downloadUrl { get; set; }
            public string RuntimeVersion { get; set; }
            internal string Metadata, Archive;
            internal Version VersionNumber => Version.Parse(AssemblyVersion.Split('-')[0]);
            internal static BlueTarget Parse(string json, ReleaseInfo selected)
            {
                var item = new JavaScriptSerializer().Deserialize<BlueTarget>(json);
                var address = Regex.Match(item?.downloadUrl ?? "",
                    @"\Ahttps://aonyx\.ffxiv\.wang/File/Get/latest\.([0-9a-fA-F]{64})\.7z\z");
                if (!address.Success || !Regex.IsMatch(item.AssemblyVersion ?? "", @"\A\d+(\.\d+){3}(-\d+-g[0-9a-fA-F]{7,40})?\z") ||
                    !ReleaseInfo.IsGameVersion(item.SupportedGameVer) || (item.RuntimeVersion != null &&
                    (!Regex.IsMatch(item.RuntimeVersion, @"\A\d+\.\d+\.\d+\z") || !Version.TryParse(item.RuntimeVersion, out _))))
                    throw new InvalidDataException("蓝月官方版本或下载地址无效。");
                if (!Version.TryParse(item.AssemblyVersion.Split('-')[0], out var advertised))
                    throw new InvalidDataException("蓝月官方卫月版本号无效。");
                if (item.SupportedGameVer != (selected.frameworkGameVersion ?? selected.gameVersion) ||
                    !CnFrameworkPatch.AcceptsDalamud(advertised))
                    return null;
                item.Metadata = json;
                item.Archive = address.Groups[1].Value.ToUpperInvariant();
                if (string.Equals(item.Archive, selected.frameworkArchive, StringComparison.OrdinalIgnoreCase) &&
                    advertised != Version.Parse(selected.frameworkVersion.Split('-')[0]))
                    throw new InvalidDataException("蓝月官方版本号与已验证的发行包不一致。");
                return item;
            }
        }

        private BlueTarget blueTarget;
        private string blueFolder;
        private string RuntimeFor(ReleaseInfo selected)
        {
            var baseline = RequiredRuntimeVersion(selected);
            var current = IsSoil ? null : blueTarget?.RuntimeVersion;
            return current != null && Version.Parse(current) > Version.Parse(baseline) ? current : baseline;
        }
        private string BluePracticeFolder(ReleaseInfo selected) => blueFolder ?? FrameworkFolder(profile, selected);
        private bool BlueChanged(ReleaseInfo selected) => blueTarget != null &&
            !string.Equals(blueTarget.Archive, selected.frameworkArchive, StringComparison.OrdinalIgnoreCase);
        private string BlueUpdateFolder => Path.Combine(profile, "addon", "Hooks", blueTarget.AssemblyVersion + "-" + blueTarget.Archive);
        private bool BlueReady(ReleaseInfo selected)
        {
            blueFolder = null;
            if (!BlueChanged(selected)) return FindBlueFramework(selected) != null;
            var managed = Path.Combine(profile, "moniqi-framework", blueTarget.AssemblyVersion);
            foreach (var folder in BluePatchFolders().Concat(new[] { managed }))
            {
                if (!VerifiedBlueFolder(folder, blueTarget)) continue;
                blueFolder = folder;
                return true;
            }
            return false;
        }
        private static bool VerifiedBlueFolder(string folder, BlueTarget target)
        {
            if (!Directory.Exists(folder)) return false;
            var known = CnClientRelease.Current.PreviousBlue?.FirstOrDefault(b =>
                b.ArchiveSha256 == target.Archive && Version.Parse(b.DalamudVersion) == target.VersionNumber);
            if (known != null)
                return FrameworkFilesReady(folder, known.HashListSha256, known.DalamudSha256, known.FfcsSha256);
            var verified = CnFrameworkPatch.Read(folder, "blue", target.Archive, target.VersionNumber);
            return verified != null && OfficialFilesReady(folder, verified.List);
        }
        private IEnumerable<string> BluePatchFolders()
        {
            yield return BlueUpdateFolder;
            yield return Path.Combine(profile, "addon", "Hooks", blueTarget.AssemblyVersion);
        }
        private BlueTarget CachedBlueTarget(ReleaseInfo selected)
        {
            var folders = new[] { Path.Combine(profile, "addon", "Hooks"), Path.Combine(profile, "moniqi-framework") }
                .Where(Directory.Exists).SelectMany(path => Directory.EnumerateDirectories(path));
            foreach (var folder in folders.OrderByDescending(Directory.GetLastWriteTimeUtc))
            {
                var file = Path.Combine(folder, "version.json");
                if (!File.Exists(file) || new FileInfo(file).Length > 1048576) continue;
                try
                {
                    var candidate = BlueTarget.Parse(File.ReadAllText(file), selected);
                    if (candidate == null || candidate.Archive == selected.frameworkArchive.ToUpperInvariant()) continue;
                    var label = Path.GetFileName(folder);
                    if (label != candidate.AssemblyVersion && label != candidate.AssemblyVersion + "-" + candidate.Archive) continue;
                    if (VerifiedBlueFolder(folder, candidate)) return candidate;
                }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is ArgumentException || ex is InvalidOperationException ||
                    ex is UnauthorizedAccessException || ex is FormatException || ex is OverflowException) { }
            }
            return null;
        }
        private string FindBlueFramework(ReleaseInfo selected)
        {
            var local = FrameworkFolder(profile, selected);
            foreach (var folder in new[] { local, Path.Combine(profile, "addon", "Hooks", selected.frameworkVersion),
                Path.Combine(profile, "addon", "Hooks", selected.frameworkVersion + "-" + selected.frameworkArchive.ToUpperInvariant()),
                IsLiveConsoleBundle ? Path.Combine(NativeSoilProfile, "addon", "Hooks", selected.frameworkVersion) : null })
            {
                if (folder == null || !Directory.Exists(folder)) continue;
                if (folder == local ? FrameworkReady(folder, selected) :
                    FrameworkFilesReady(folder, selected.frameworkHashList, selected.frameworkDll, selected.structsDll))
                    return blueFolder = folder;
            }
            return null;
        }

        // Publisher updates and the release that owns the practice API are separate decisions.
        // Keep a changed, as yet unsupported Blue host alongside the working practice runner.
        private async Task StageBlueUpdate(IProgress<string> progress)
        {
            var target = blueTarget;
            if (!BlueChanged(release)) return;
            if (BlueReady(release)) return;
            var archive = await Fetch("蓝月卫月 " + target.AssemblyVersion, target.downloadUrl, target.Archive, progress).ConfigureAwait(false);
            var digest = ArchiveListDigest(archive);
            var next = BluePatchFolders().FirstOrDefault(folder => OfficialFilesReady(folder, digest));
            if (next == null)
            {
                next = BlueUpdateFolder;
                Stage(next, temp => {
                    ExtractVerifiedArchive(archive, temp);
                    if (!OfficialFilesReady(temp, digest))
                        throw new InvalidDataException("蓝月卫月组件校验失败。");
                    File.WriteAllText(Path.Combine(temp, "version.json"), target.Metadata);
                });
            }
            await VerifyPatch(next, target.Archive, digest, target.AssemblyVersion, target.VersionNumber).ConfigureAwait(false);
            blueFolder = next;
        }

        private static string ArchiveListDigest(string archive)
        {
            SharpCompress.Common.DictionarySizeLimits.Lzma2 = 132 * 1024 * 1024;
            using (var zip = SevenZipArchive.OpenArchive(archive))
            using (var hash = SHA256.Create())
            {
                var entry = zip.Entries.SingleOrDefault(e => e.Key == "hashes.json");
                if (entry == null || entry.Size > 1048576) throw new InvalidDataException("蓝月发行包缺少有效文件清单。");
                using (var stream = entry.OpenEntryStream())
                    return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "");
            }
        }

        private const string BlueDistribution = "https://s3.ffxiv.wang/xivlauncher-cn/";

        // The public Windows channel can advance while the GitHub release remains
        // unchanged. Only a unique full package with the publisher's exact name
        // can select a new download. A preview may only verify an existing tree.
        private static LauncherAsset[] BlueWindowsAssets(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return Array.Empty<LauncherAsset>();
            try
            {
                var feed = new JavaScriptSerializer { MaxJsonLength = 1048576 }.Deserialize<LauncherFeed>(json);
                return feed?.Assets?.Where(x => x?.Type == "Full").ToArray() ?? Array.Empty<LauncherAsset>();
            }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is FormatException || ex is OverflowException)
            { return Array.Empty<LauncherAsset>(); }
        }

        private void SelectBlueStable(LauncherAsset[] assets)
        {
            var best = LauncherRelease.Number(Launcher.VersionName) < LauncherRelease.Number(BlueInPlaceVersion)
                ? new LauncherRelease(false, BlueInPlaceVersion, BlueInPlaceHash) : Launcher;
            foreach (var group in assets.Where(a => Regex.IsMatch(a.Version ?? "", @"\A" + LauncherNumber + @"\z"))
                .GroupBy(a => a.Version))
            {
                var entry = group.First();
                if (LauncherRelease.Number(group.Key) <= LauncherRelease.Number(best.VersionName) || group.Count() != 1 ||
                    entry.PackageId != "XIVLauncherCN" || entry.FileName != "XIVLauncherCN-" + group.Key + "-full.nupkg" ||
                    !Regex.IsMatch(entry.SHA256 ?? "", @"\A[A-Fa-f0-9]{64}\z"))
                    continue;
                best = new LauncherRelease(false, group.Key, entry.SHA256);
            }
            blueDownload = best;
        }

        private async Task<LauncherRelease> ResolveBlueUpdate(LauncherAsset[] assets, Func<string, Task<string>> read, CancellationToken token)
        {
            var version = BluePortableUpdates().OrderByDescending(x => LauncherRelease.PortableNumber(x.version))
                .Select(x => x.version).FirstOrDefault();
            if (version == null) return null;
            var known = KnownBlueUpdate(version);
            if (known != null) return known;
            var name = "XIVLauncherCN-" + version + "-full.nupkg";
            var parser = new JavaScriptSerializer { MaxJsonLength = 1048576 };
            try
            {
                token.ThrowIfCancellationRequested();
                var matches = assets.Where(x => x.Version == version).ToArray();
                if (matches.Length > 0)
                {
                    if (matches.Length != 1 || matches[0].PackageId != "XIVLauncherCN" || matches[0].FileName != name) return null;
                    return new LauncherRelease(false, version, matches[0].SHA256, portable: true);
                }
                var json = await read("https://api.github.com/repos/" + BluePublisher + "/releases/tags/" + version).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                var tag = json == null ? null : parser.Deserialize<Publication>(json);
                if (tag?.draft != false || tag.tag_name != version || !tag.prerelease.HasValue) return null;
                return new LauncherRelease(false, version, tag.Digest(name), portable: true);
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is ArgumentException ||
                ex is InvalidOperationException || ex is FormatException || ex is OverflowException) { return null; }
        }

        private async Task CheckBlueDistribution(ReleaseInfo selected, IProgress<string> progress, CancellationToken token)
        {
            if (!IsLiveConsoleBundle && MetadataHandler == null) return;
            using (var http = new HttpClient(CreateMetadataHandler())
                { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 1048576 })
            using (token.Register(http.CancelPendingRequests))
            {
                http.DefaultRequestHeaders.UserAgent.ParseAdd("Moniqi-PracticeConsole/1.0");
                async Task<string> Read(string url)
                {
                    token.ThrowIfCancellationRequested();
                    try { return await http.GetStringAsync(url).ConfigureAwait(false); }
                    catch (Exception ex) when (!token.IsCancellationRequested &&
                        (ex is HttpRequestException || ex is OperationCanceledException))
                    {
                        progress?.Report("暂时无法连接蓝月官方更新源，正在检查本机已验证的组件。");
                        return null;
                    }
                }
                var info = Read(BlueInfo);
                var launcher = Read("https://api.github.com/repos/" + BluePublisher + "/releases/latest");
                var windows = Read(BlueDistribution + "releases.win.json");
                await Task.WhenAll(info, launcher, windows).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                var metadata = await info;
                var publication = await launcher;
                var assets = BlueWindowsAssets(await windows);
                distributionOffline = metadata == null || publication == null && assets.Length == 0;
                blueFolder = null;
                blueTarget = metadata == null ? CachedBlueTarget(selected) : BlueTarget.Parse(metadata, selected);
                officialLauncher = publication == null ? OfflineLauncher() : null;
                if (publication != null)
                {
                    var latest = ParsePublication(publication);
                    if (LauncherRelease.Number(latest.tag_name) >= LauncherRelease.Number(BlueLauncherVersion))
                        officialLauncher = new LauncherRelease(false, latest.tag_name,
                            latest.Digest("XIVLauncherCN-" + latest.tag_name + "-full.nupkg"));
                }
                SelectBlueStable(assets);
                blueUpdate = null;
                blueUpdate = await ResolveBlueUpdate(assets, Read, token).ConfigureAwait(false);
            }
        }
    }
}
