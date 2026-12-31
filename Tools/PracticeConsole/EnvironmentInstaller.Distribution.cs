using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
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

        private static readonly string[] RequiredFrameworkFiles = {
            "Dalamud.dll", "FFXIVClientStructs.dll", "Dalamud.Injector.exe", "Lumina.dll",
            "Lumina.Excel.dll", "InteropGenerator.Runtime.dll", "Dalamud.Bindings.ImGui.dll"
        };

        private static Dictionary<string, string> ValidateFileList(string json)
        {
            Dictionary<string, string> files;
            try { files = new JavaScriptSerializer().Deserialize<Dictionary<string, string>>(json); }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException)
            { throw new InvalidDataException("官方文件清单无效。", ex); }
            if (files == null || RequiredFrameworkFiles.Any(name => !files.ContainsKey(name)) || files.Any(p =>
                    !Regex.IsMatch(p.Value ?? "", @"\A[0-9A-Fa-f]{32}\z") ||
                    p.Key.Split('/', '\\').Any(part => part == "" || part == "." || part == ".." || part.Contains(":"))))
                throw new InvalidDataException("官方文件清单不完整或路径无效。");
            return files;
        }

        private string layoutPluginHash;
        private NativeLayoutVerification pluginLayout;

        private NativeLayoutVerification LayoutFor(ReleaseInfo selected)
        {
            var digest = selected.files["tataruhelper.dll"];
            if (pluginLayout != null && layoutPluginHash == digest) return pluginLayout;
            var dll = PluginDll(selected);
            byte[] bytes = null;
            if (File.Exists(dll))
            {
                var installed = File.ReadAllBytes(dll);
                using var input = new MemoryStream(installed, false);
                if (string.Equals(StreamDigest(input), digest, StringComparison.OrdinalIgnoreCase)) bytes = installed;
            }
            if (bytes == null)
            {
                var path = preparedPluginArchive ?? Path.Combine(bundle, selected.ArchiveName);
                if (!Matches(path, selected.pluginHash)) return null;
                using var archive = ZipFile.OpenRead(path);
                var entry = archive.GetEntry("tataruhelper.dll") ?? throw new InvalidDataException("练习插件文件缺失。");
                using var source = entry.Open();
                using var output = new MemoryStream();
                source.CopyTo(output);
                output.Position = 0;
                if (!string.Equals(StreamDigest(output), digest, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("练习插件完整性校验失败。");
                bytes = output.ToArray();
            }
            pluginLayout = NativeLayoutVerification.FromPlugin(bytes, IsSoil);
            layoutPluginHash = digest;
            return pluginLayout;
        }

        // Older plugins only understand the primary layout. Reissue it on a change of plugin.
        private bool VerifiedForPlugin(CnFrameworkPatch patch, ReleaseInfo selected) =>
            patch != null && (patch.NativeLayout == null || patch.NativeLayout == LayoutFor(selected)?.Expected);

        private bool ChecksLoadedHost(ReleaseInfo selected)
        {
            try { return LayoutFor(selected)?.ChecksLoadedHost == true; }
            catch (Exception ex) when (ex is BadImageFormatException || ex is InvalidDataException || ex is IOException ||
                ex is ArgumentException || ex is InvalidOperationException || ex is System.Runtime.Serialization.SerializationException)
            { return false; }
        }

        // The publisher can rename a directory independently of the advertised build.
        // Only consider direct, ordinary children. Callers still verify the selected files.
        private static IEnumerable<string> FrameworkDirectories(string parent, params string[] preferred)
        {
            if (!Directory.Exists(parent)) yield break;
            RequireOrdinaryPath(Path.GetDirectoryName(parent));
            RequireOrdinaryPath(parent);
            foreach (var folder in preferred.Select(name => Path.Combine(parent, name))
                .Concat(Directory.EnumerateDirectories(parent)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!Directory.Exists(folder) || (File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0) continue;
                if (File.Exists(Path.Combine(folder, "Dalamud.dll"))) yield return folder;
            }
        }

        // Only the publisher's launcher may choose a host without a desktop receipt.
        // These paths are never used as a runner override or a source of trusted hashes.
        private bool HasLauncherFramework() => FrameworkDirectories(Path.Combine(profile, "addon", "Hooks"))
            .Any(folder => File.Exists(Path.Combine(folder, "hashes.json")) &&
                RequiredFrameworkFiles.All(name => File.Exists(Path.Combine(folder, name))));

        // A changed native layout needs a separate, exact review from the project's
        // official feed. Never use a custom package source as a compatibility authority.
        private async Task<bool> HasStructsReview(CnFrameworkPatch patch)
        {
            var url = GitHubReleaseNews.Feed + "/compatibility/" + CnClientRelease.Current.GameVersion +
                "/" + patch.Channel + "/" + patch.Archive.ToLowerInvariant() + ".json";
            try
            {
                var bytes = await PublishedMetadata(new Uri(url), 8192, CancellationToken.None).ConfigureAwait(false);
                return bytes != null && patch.Matches(CnFrameworkPatch.Decode(bytes));
            }
            catch (Exception ex) when (IsTransportFailure(ex) || ex is System.Runtime.Serialization.SerializationException)
            {
                return false;
            }
        }

        private async Task VerifyPatch(string root, string archive, string digest, string label)
        {
            var patch = await InspectPatch(root, archive, digest, label).ConfigureAwait(false);
            patch.Save(root);
        }

        private async Task<CnFrameworkPatch> InspectPatch(string root, string archive, string digest, string label)
        {
            var name = IsSoil ? "soil" : "blue";
            if (!Regex.IsMatch(archive ?? "", @"\A[A-F0-9]{64}\z") || !OfficialFilesReady(root, digest))
                throw new InvalidDataException("卫月官方发行包或组件校验失败。");
            var patch = CnFrameworkPatch.Inspect(root, name, archive, digest);
            if (patch == null) throw new FrameworkPendingException(IsSoil ? "橙月" : "蓝月", label);
            if (patch.NeedsReview)
            {
                var layout = LayoutFor(release) ?? throw new InvalidDataException("缺少经校验的练习插件，无法核对游戏结构。");
                if (!layout.Accept(root, patch) && !await HasStructsReview(patch).ConfigureAwait(false))
                    throw new FrameworkPendingException(IsSoil ? "橙月" : "蓝月", label);
            }
            RequireOrdinaryPath(Path.Combine(profile, "moniqi-install"));
            return patch;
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
            // The exact list shipped in this publisher archive allows an offline
            // inspection after receipt loss. It never authorizes a runner by itself.
            internal string PublishedList => Archive == "F9F0BE68B94BAFAB5DB834DD1D839B17809F9A804A01ACF7833C69BAE337B825"
                ? "B6B13848A4BB300EDAB95C35C7FD3530C41E6A0B0B4778550097BCD6B430AD38" : null;
            internal static BlueTarget Parse(string json, ReleaseInfo selected)
            {
                var item = new JavaScriptSerializer().Deserialize<BlueTarget>(json);
                var address = Regex.Match(item?.downloadUrl ?? "",
                    @"\Ahttps://aonyx\.ffxiv\.wang/File/Get/latest\.([0-9a-fA-F]{64})\.7z\z");
                if (!address.Success || !Regex.IsMatch(item.AssemblyVersion ?? "", @"\A\d+(\.\d+){3}(-\d+-g[0-9a-fA-F]{7,40})?\z") ||
                    !ReleaseInfo.IsGameVersion(item.SupportedGameVer) || (item.RuntimeVersion != null &&
                    (!Regex.IsMatch(item.RuntimeVersion, @"\A\d+\.\d+\.\d+\z") || !Version.TryParse(item.RuntimeVersion, out _))))
                    throw new InvalidDataException("蓝月官方版本或下载地址无效。");
                if (!Version.TryParse(item.AssemblyVersion.Split('-')[0], out _))
                    throw new InvalidDataException("蓝月官方卫月版本号无效。");
                if (item.SupportedGameVer != (selected.frameworkGameVersion ?? selected.gameVersion))
                    return null;
                item.Metadata = json;
                item.Archive = address.Groups[1].Value.ToUpperInvariant();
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

        private bool SelectLocalBlue(ReleaseInfo selected)
        {
            var cached = CachedBlueTarget(selected);
            bool Ready(BlueTarget target)
            {
                blueTarget = target;
                return BlueReady(selected) && SelectedRuntimeReady(selected);
            }
            // Prefer newer verified hosts, but keep the baseline ahead of an older same-version repack.
            var newer = cached != null && cached.VersionNumber > Version.Parse(selected.frameworkVersion.Split('-')[0]);
            if (newer && Ready(cached)) return true;
            if (Ready(null)) return true;
            if (!newer && cached != null && Ready(cached)) return true;
            blueFolder = null;
            blueTarget = null;
            return false;
        }
        private bool BlueChanged(ReleaseInfo selected) => blueTarget != null &&
            !string.Equals(blueTarget.Archive, selected.frameworkArchive, StringComparison.OrdinalIgnoreCase);
        private string BlueUpdateFolder => Path.Combine(profile, "addon", "Hooks", blueTarget.AssemblyVersion + "-" + blueTarget.Archive);
        private bool BlueReady(ReleaseInfo selected)
        {
            blueFolder = null;
            if (!BlueChanged(selected)) return FindBlueFramework(selected) != null;
            foreach (var folder in BluePatchFolders().Concat(FrameworkDirectories(
                Path.Combine(profile, "moniqi-framework"), blueTarget.AssemblyVersion)))
            {
                if (!BlueDistributionReady(folder, blueTarget, out var patch) ||
                    patch != null && !VerifiedForPlugin(patch, selected)) continue;
                blueFolder = folder;
                return true;
            }
            return false;
        }
        private static bool BlueDistributionReady(string folder, BlueTarget target, out CnFrameworkPatch patch)
        {
            patch = null;
            if (!Directory.Exists(folder)) return false;
            var known = CnClientRelease.Current.PreviousBlue?.FirstOrDefault(b => b.ArchiveSha256 == target.Archive);
            if (known != null)
                return FrameworkFilesReady(folder, known.HashListSha256, known.DalamudSha256, known.FfcsSha256);
            patch = CnFrameworkPatch.ReadDistribution(folder, "blue", target.Archive);
            return patch != null && OfficialFilesReady(folder, patch.List);
        }
        private IEnumerable<string> BluePatchFolders() => FrameworkDirectories(Path.Combine(profile, "addon", "Hooks"),
            Path.GetFileName(BlueUpdateFolder), blueTarget.AssemblyVersion);
        private BlueTarget CachedBlueTarget(ReleaseInfo selected)
        {
            var folders = FrameworkDirectories(Path.Combine(profile, "addon", "Hooks"))
                .Concat(FrameworkDirectories(Path.Combine(profile, "moniqi-framework")));
            foreach (var folder in folders.OrderByDescending(Directory.GetLastWriteTimeUtc))
            {
                var file = Path.Combine(folder, "version.json");
                if (!File.Exists(file) || new FileInfo(file).Length > 1048576) continue;
                try
                {
                    var candidate = BlueTarget.Parse(File.ReadAllText(file), selected);
                    if (candidate == null || candidate.Archive == selected.frameworkArchive.ToUpperInvariant()) continue;
                    if (BlueDistributionReady(folder, candidate, out _) ||
                        candidate.PublishedList != null && OfficialFilesReady(folder, candidate.PublishedList)) return candidate;
                }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is ArgumentException || ex is InvalidOperationException ||
                    ex is UnauthorizedAccessException || ex is FormatException || ex is OverflowException) { }
            }
            return null;
        }
        private string FindBlueFramework(ReleaseInfo selected)
        {
            foreach (var local in FrameworkDirectories(Path.Combine(profile, "moniqi-framework"), selected.frameworkVersion))
                if (FrameworkReady(local, selected)) return blueFolder = local;
            var folders = FrameworkDirectories(Path.Combine(profile, "addon", "Hooks"), selected.frameworkVersion,
                selected.frameworkVersion + "-" + selected.frameworkArchive.ToUpperInvariant());
            if (IsLiveConsoleBundle)
                folders = folders.Concat(FrameworkDirectories(Path.Combine(NativeSoilProfile, "addon", "Hooks"), selected.frameworkVersion));
            foreach (var folder in folders)
            {
                if (FrameworkFilesReady(folder, selected.frameworkHashList, selected.frameworkDll, selected.structsDll))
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
            foreach (var folder in BluePatchFolders())
            {
                var list = CnFrameworkPatch.ReadDistribution(folder, "blue", target.Archive)?.List
                    ?? target.PublishedList;
                if (list == null || !OfficialFilesReady(folder, list)) continue;
                await VerifyPatch(folder, target.Archive, list, target.AssemblyVersion).ConfigureAwait(false);
                blueFolder = folder;
                return;
            }
            var archive = await Fetch("蓝月卫月 " + target.AssemblyVersion, target.downloadUrl, target.Archive, progress).ConfigureAwait(false);
            var digest = ArchiveListDigest(archive);
            var next = BluePatchFolders().FirstOrDefault(folder => OfficialFilesReady(folder, digest));
            if (next == null)
            {
                next = BlueUpdateFolder;
                await StageAsync(next, async temp => {
                    ExtractVerifiedArchive(archive, temp);
                    var patch = await InspectPatch(temp, target.Archive, digest, target.AssemblyVersion).ConfigureAwait(false);
                    File.WriteAllText(Path.Combine(temp, "version.json"), target.Metadata);
                    patch.Save(next);
                }).ConfigureAwait(false);
            }
            else await VerifyPatch(next, target.Archive, digest, target.AssemblyVersion).ConfigureAwait(false);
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

        private static IEnumerable<LauncherRelease> PublisherReleases(LauncherAsset[] assets, bool soil)
        {
            foreach (var group in assets.Where(a => a?.Type == "Full" &&
                Regex.IsMatch(a.Version ?? "", @"\A" + LauncherNumber + @"\z")).GroupBy(a => a.Version))
            {
                var entry = group.First();
                if (group.Count() != 1 || (!soil || entry.PackageId != null) && entry.PackageId != "XIVLauncherCN" ||
                    (!soil || entry.FileName != null) && entry.FileName != "XIVLauncherCN-" + group.Key + "-full.nupkg" ||
                    !Regex.IsMatch(entry.SHA256 ?? "", @"\A[A-Fa-f0-9]{64}\z")) continue;
                yield return new LauncherRelease(soil, group.Key, entry.SHA256);
            }
        }

        private bool SelectBlueStable(LauncherAsset[] assets)
        {
            var currentFeed = false;
            var best = LauncherRelease.Number(Launcher.VersionName) < LauncherRelease.Number(BlueInPlaceVersion)
                ? new LauncherRelease(false, BlueInPlaceVersion, BlueInPlaceHash) : Launcher;
            publishedLaunchers = PublisherReleases(assets, false).ToArray();
            foreach (var entry in publishedLaunchers)
            {
                if (LauncherRelease.Number(entry.VersionName) < LauncherRelease.Number(best.VersionName)) continue;
                currentFeed = true;
                best = entry;
            }
            blueDownload = best;
            return currentFeed;
        }

        private async Task<LauncherRelease> ResolveBlueUpdate(LauncherAsset[] assets, Func<string, Task<string>> read, CancellationToken token)
        {
            var version = BluePortableUpdates().OrderByDescending(x => LauncherRelease.PortableNumber(x.version))
                .Select(x => x.version).FirstOrDefault();
            if (version == null) return null;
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
                if (KnownBlueUpdate(version) is LauncherRelease known && FindBlueSelfUpdate() != null) return known;
                var json = await read("https://api.github.com/repos/" + BluePublisher + "/releases/tags/" + version).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                var tag = json == null ? null : parser.Deserialize<Publication>(json);
                if (tag?.draft != false || tag.tag_name != version || !tag.prerelease.HasValue) return null;
                return new LauncherRelease(false, version, tag.Digest(name), portable: true);
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is ArgumentException ||
                ex is InvalidOperationException || ex is FormatException || ex is OverflowException) { return null; }
        }

        private Task CheckBlueDistribution(ReleaseInfo selected, IProgress<string> progress, CancellationToken token) =>
            ReadBlueDistribution(selected, progress, token, launcherOnly: false);

        private async Task ReadBlueDistribution(ReleaseInfo selected, IProgress<string> progress, CancellationToken token, bool launcherOnly)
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
                var info = launcherOnly ? Task.FromResult<string>(null) : Read(BlueInfo);
                var windows = Read(BlueDistribution + "releases.win.json");
                await Task.WhenAll(info, windows).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                var metadata = await info;
                var assets = BlueWindowsAssets(await windows);
                if (!launcherOnly)
                {
                    blueFolder = null;
                    blueTarget = metadata == null ? CachedBlueTarget(selected) : BlueTarget.Parse(metadata, selected);
                }
                officialLauncher = OfflineLauncher();
                // The publisher's Windows feed is sufficient for a complete stable offer.
                // Keep existing launchers eligible even when the download has advanced.
                var currentFeed = SelectBlueStable(assets);
                var publication = currentFeed ? null : await Read("https://api.github.com/repos/" + BluePublisher + "/releases/latest").ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                distributionOffline = !launcherOnly && metadata == null || !currentFeed && publication == null;
                if (publication != null)
                {
                    var latest = ParsePublication(publication);
                    if (LauncherRelease.Number(latest.tag_name) >= LauncherRelease.Number(Launcher.VersionName))
                        officialLauncher = new LauncherRelease(false, latest.tag_name,
                            latest.Digest("XIVLauncherCN-" + latest.tag_name + "-full.nupkg"));
                    SelectBlueStable(assets);
                }
                blueUpdate = null;
                blueUpdate = await ResolveBlueUpdate(assets, Read, token).ConfigureAwait(false);
            }
        }
    }
}
