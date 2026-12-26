using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Moniqi.Desktop
{
    internal sealed partial class ReleaseInfo
    {
        public sealed class SoilPackage
        {
            public string pluginBuildId { get; set; }
            public string pluginHash { get; set; }
            public string pluginUrl { get; set; }
            public string pluginRepository { get; set; }
            public Dictionary<string, string> files { get; set; }
        }

        public SoilPackage soilPlugin { get; set; }
        public sealed class RoomBuildPair
        {
            public string version { get; set; }
            public string blue { get; set; }
            public string soil { get; set; }
        }
        public RoomBuildPair roomBuilds { get; set; }
        internal bool IsSoilPackage => soilPlugin != null &&
            string.Equals(pluginHash, soilPlugin.pluginHash, StringComparison.OrdinalIgnoreCase);
        internal string ArchiveName => IsSoilPackage ? "tataruhelper-soil.zip" : "tataruhelper.zip";

        // Keep the original fields as the blue payload for older desktops. Only a channel-specific
        // copy is used to compare, install and persist the Soil payload.
        internal ReleaseInfo ForChannel(PracticeChannel channel)
        {
            if (channel != PracticeChannel.Soil || soilPlugin == null || IsSoilPackage) return this;
            var result = (ReleaseInfo)MemberwiseClone();
            result.pluginBuildId = soilPlugin.pluginBuildId;
            result.pluginHash = soilPlugin.pluginHash;
            result.pluginUrl = soilPlugin.pluginUrl;
            result.pluginRepository = soilPlugin.pluginRepository;
            result.files = soilPlugin.files;
            return result;
        }

        public long revision { get; set; }
        public string pluginBuildId { get; set; }
        public string gameVersion { get; set; }
        public string gameHash { get; set; }
        public string pluginGameVersion { get; set; }
        internal string ManifestGameVersion => pluginGameVersion ?? gameVersion;
        internal bool AcceptsGame(string label, string imageHash) =>
            (gameVersion == label || ManifestGameVersion == "any") &&
            string.Equals(gameHash, imageHash, StringComparison.OrdinalIgnoreCase);
        public string keepaliveReferenceHash { get; set; }
        internal string PracticeAvailability => keepaliveReferenceHash != null && !string.Equals(keepaliveReferenceHash, gameHash, StringComparison.OrdinalIgnoreCase)
            ? " 塔塔露帮手尚未适配此客户端，练习暂不可用。" : "";
        public string frameworkGameVersion { get; set; }
        public string frameworkVersion { get; set; }
        public string frameworkArchive { get; set; }
        public string frameworkHashList { get; set; }
        public string frameworkDll { get; set; }
        public string structsDll { get; set; }
        public string frameworkMetadata { get; set; }
        public string updateBaseUrl { get; set; }
        public string previousConsoleVersion { get; set; }
        public string latestSourceConsoleVersion { get; set; }
        public string updateNotes { get; set; }
        public string pluginRepository { get; set; }
        public string consoleHash { get; set; }
        public string consoleZipHash { get; set; }
        public string consoleZipUrl { get; set; }
        internal string Repository => string.IsNullOrWhiteSpace(pluginRepository) ? DalamudRepository.PublisherIndex : pluginRepository;
        internal string FeedPackageUrl => string.IsNullOrWhiteSpace(updateBaseUrl) || string.IsNullOrWhiteSpace(pluginHash)
            ? null : new Uri(Https(updateBaseUrl.TrimEnd('/') + "/"), "packages/" + pluginHash.ToLowerInvariant() + "/" + ArchiveName).AbsoluteUri;
        internal string FeedConsoleZipUrl => string.IsNullOrWhiteSpace(updateBaseUrl) || string.IsNullOrWhiteSpace(consoleZipHash)
            ? null : new Uri(Https(updateBaseUrl.TrimEnd('/') + "/"), "packages/" + consoleZipHash.ToLowerInvariant() + "/Moniqi-Practice-Windows.zip").AbsoluteUri;
        static readonly string[] PackageFiles = { "tataruhelper.dll", "tataruhelper.json", "tataruhelper.deps.json", "AnoMech.Relay.dll", "NAudio.Core.dll", "NAudio.WinMM.dll", "NVorbis.dll", "LICENSE.AnoMech.md", "NOTICE.txt" };
        internal const string LegacyName = "Moniqi.Practice";
        // Read 0.x receipts to migrate existing profiles. They are never installation candidates.
        internal bool IsLegacy => files != null && files.ContainsKey(LegacyName + ".dll");
        internal static bool IsGameVersion(string value) => Regex.IsMatch(value ?? "", @"\A[0-9]{4}(\.[0-9]{2}){2}(\.[0-9]{4}){2}\z");
        internal static Uri Https(string text)
        {
            if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || uri.UserInfo.Length != 0 || uri.Fragment.Length != 0)
                throw new InvalidDataException("更新地址必须是有效的 HTTPS 地址。");
            return uri;
        }
        internal bool FrameworkMatches(string text)
        {
            var meta = new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(text);
            if (meta == null) return false;
            // The official launcher rewrites this single field in PascalCase.
            bool published = meta.TryGetValue("downloadUrl", out var address);
            if (meta.TryGetValue("DownloadUrl", out var local))
            {
                if (published && !Equals(address, local)) return false;
                address = local;
            }
            return meta.TryGetValue("AssemblyVersion", out var v) && Equals(v, frameworkVersion) &&
                meta.TryGetValue("SupportedGameVer", out var game) && Equals(game, frameworkGameVersion ?? gameVersion) &&
                string.Equals(address as string,
                    "https://aonyx.ffxiv.wang/File/Get/latest." + frameworkArchive + ".7z", StringComparison.OrdinalIgnoreCase);
        }
        internal void Validate()
        {
            if (revision <= 0 || !IsGameVersion(gameVersion) || (ManifestGameVersion != "any" && ManifestGameVersion != gameVersion) || !IsGameVersion(frameworkGameVersion ?? gameVersion) || !Version.TryParse(version, out var numeric) || version != numeric.ToString() ||
                !Regex.IsMatch(frameworkVersion ?? "", @"\A[0-9]+(\.[0-9]+){3}(-[0-9]+-g[0-9a-fA-F]{7,40})?\z") ||
                files == null || files.Count != PackageFiles.Length ||
                !PackageFiles.All(file => files.ContainsKey(numeric.Major == 0 ? file.Replace("tataruhelper.", LegacyName + ".") : file)) ||
                !files.Values.Concat(new[]{pluginHash,gameHash,frameworkArchive,frameworkHashList,frameworkDll,structsDll}).All(s => Regex.IsMatch(s ?? "", @"\A[0-9a-fA-F]{64}\z")) ||
                string.IsNullOrWhiteSpace(frameworkMetadata) || !FrameworkMatches(frameworkMetadata))
                throw new InvalidDataException("发布清单不完整，或其中的组件版本不一致。");
            Version previous = null;
            if (previousConsoleVersion != null && (!Version.TryParse(previousConsoleVersion, out previous) ||
                previous.Revision < 0 || previous.ToString() != previousConsoleVersion || previous >= numeric))
                throw new InvalidDataException("发布清单中的上一版控制台版本无效。");
            if (latestSourceConsoleVersion != null && (previous == null || previous < new Version(1, 0, 3, 2) ||
                !Version.TryParse(latestSourceConsoleVersion, out var latest) || latest.Revision < 0 ||
                latest.ToString() != latestSourceConsoleVersion || latest < previous || latest >= numeric ||
                previous.ToString(3) != numeric.ToString(3) || latest.ToString(3) != numeric.ToString(3)))
                throw new InvalidDataException("发布清单中的控制台补丁升级范围无效。");
            if (keepaliveReferenceHash != null && !Regex.IsMatch(keepaliveReferenceHash, @"\A[0-9a-fA-F]{64}\z"))
                throw new InvalidDataException("心跳配置的游戏校验值无效。");
            if ((soilRelease == null) != (soilPlugin == null) ||
                (soilRelease != null && !Regex.IsMatch(soilRelease, @"\A[0-9]{2}(-[0-9]{2}){3}\z")))
                throw new InvalidDataException("橙月卫月发行编号无效。");
            if (soilPlugin != null)
            {
                if (soilRelease == null || IsLegacy || !Guid.TryParse(soilPlugin.pluginBuildId, out var id) || id == Guid.Empty ||
                    soilPlugin.files == null || soilPlugin.files.Count != PackageFiles.Length || !PackageFiles.All(soilPlugin.files.ContainsKey) ||
                    !soilPlugin.files.Values.Concat(new[] { soilPlugin.pluginHash }).All(s => Regex.IsMatch(s ?? "", @"\A[0-9a-fA-F]{64}\z")) ||
                    (IsSoilPackage ? pluginBuildId != soilPlugin.pluginBuildId || !PackageFiles.All(name => files[name] == soilPlugin.files[name]) ||
                        pluginRepository != soilPlugin.pluginRepository || pluginUrl != soilPlugin.pluginUrl :
                        string.Equals(pluginBuildId, soilPlugin.pluginBuildId, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(Repository, soilPlugin.pluginRepository, StringComparison.OrdinalIgnoreCase) ||
                        (!string.IsNullOrWhiteSpace(pluginUrl) && string.Equals(pluginUrl, soilPlugin.pluginUrl, StringComparison.OrdinalIgnoreCase)) ||
                        string.Equals(files["tataruhelper.dll"], soilPlugin.files["tataruhelper.dll"], StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidDataException("橙月插件清单不完整，或与蓝月插件混用。");
                Https(soilPlugin.pluginRepository);
                if (!string.IsNullOrWhiteSpace(soilPlugin.pluginUrl)) Https(soilPlugin.pluginUrl);
            }
            if (roomBuilds != null && (soilPlugin == null || roomBuilds.version != version ||
                !Regex.IsMatch(roomBuilds.blue ?? "", @"\A[0-9A-F]{64}\z") || roomBuilds.blue == roomBuilds.soil ||
                roomBuilds.soil != soilPlugin.files["tataruhelper.dll"] || !IsSoilPackage && roomBuilds.blue != files["tataruhelper.dll"]))
                throw new InvalidDataException("双登录联机版本与插件文件不匹配，请重新检查更新。");
            if (consoleHash != null && !Regex.IsMatch(consoleHash, @"\A[0-9a-fA-F]{64}\z"))
                throw new InvalidDataException("控制台校验值无效。");
            if (consoleZipHash != null && !Regex.IsMatch(consoleZipHash, @"\A[0-9a-fA-F]{64}\z"))
                throw new InvalidDataException("控制台发布包校验值无效。");
            Https(Repository);
            if (!string.IsNullOrWhiteSpace(pluginUrl)) Https(pluginUrl);
            if (!string.IsNullOrWhiteSpace(consoleZipUrl)) Https(consoleZipUrl);
            if (!string.IsNullOrWhiteSpace(updateBaseUrl)) Https(updateBaseUrl);
        }
        internal static ReleaseInfo ParseOffer(string text)
        {
            var current = Parse(text);
            if (current.IsSoilPackage) throw new InvalidDataException("更新源返回了单独的橙月安装记录，请检查更新源。");
            return current.IsLegacy ? null : current;
        }
        internal static ReleaseInfo Parse(string text)
        {
            var release = new JavaScriptSerializer { MaxJsonLength = 65536 }.Deserialize<ReleaseInfo>(text);
            if (release == null) throw new InvalidDataException("发布清单为空。");
            release.Validate();
            return release;
        }
    }

    internal sealed partial class EnvironmentInstaller
    {
        static string ReadGameVersion(string game)
        {
            if (!File.Exists(game) || !string.Equals(Path.GetFileName(game), "ffxiv_dx11.exe", StringComparison.OrdinalIgnoreCase))
                throw new IOException("请选择国服 game 文件夹里的 ffxiv_dx11.exe。");
            var version = File.ReadAllText(Path.Combine(Path.GetDirectoryName(game), "ffxivgame.ver")).Trim();
            if (!ReleaseInfo.IsGameVersion(version)) throw new InvalidDataException("无法读取游戏版本号。");
            return version;
        }
        internal static ReleaseInfo ReadInstalledRelease(string root)
        {
            var path = Path.Combine(root, "moniqi-release.json");
            return File.Exists(path) ? ReleaseInfo.Parse(File.ReadAllText(path)) : null;
        }
        internal static ReleaseInfo ReadChannelRelease(string root, PracticeChannel channel)
        {
            var installed = ReadInstalledRelease(root);
            return installed != null && installed.IsSoilPackage == (channel == PracticeChannel.Soil) ? installed : null;
        }
        private ReleaseInfo InstalledRelease() => ReadChannelRelease(profile, channel);
        static void SaveInstalledRelease(string root, ReleaseInfo selected)
        {
            Directory.CreateDirectory(root);
            var path = Path.Combine(root, "moniqi-release.json");
            var contents = new JavaScriptSerializer().Serialize(selected);
            if (File.Exists(path) && File.ReadAllText(path) == contents) return;
            var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(tmp, contents);
                if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
            }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }
        // Only metadata queries use this transport. Package downloads always verify the selected digest.
        internal Func<bool, HttpMessageHandler> MetadataHandler { get; set; }
        private HttpMessageHandler CreateMetadataHandler(bool redirect = false) =>
            MetadataHandler?.Invoke(redirect) ?? new HttpClientHandler { AllowAutoRedirect = redirect, UseCookies = false };

        private async Task<ReleaseInfo> RemoteRelease(Uri address, CancellationToken cancellation)
        {
            var candidates = CandidateDownloadUrls(address.AbsoluteUri);
            Exception lastError = null;
            for (int index = 0; index < candidates.Count; index++)
            {
                cancellation.ThrowIfCancellationRequested();
                var candidate = new Uri(candidates[index]);
                try
                {
                    using (var http = new HttpClient(CreateMetadataHandler(index > 0)) { MaxResponseContentBufferSize = 131072, Timeout = TimeSpan.FromSeconds(10) })
                    using (var response = await http.GetAsync(candidate, cancellation).ConfigureAwait(false))
                    {
                        if (index == 0 && response.StatusCode == HttpStatusCode.NotFound) return null;
                        response.EnsureSuccessStatusCode();
                        if (response.RequestMessage?.RequestUri != null && response.RequestMessage.RequestUri.Scheme != Uri.UriSchemeHttps)
                            throw new IOException("更新清单重定向未使用 HTTPS。");
                        return ReleaseInfo.ParseOffer(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                    }
                }
                catch (Exception ex) when (!cancellation.IsCancellationRequested && index + 1 < candidates.Count &&
                    (ex is HttpRequestException || ex is OperationCanceledException))
                {
                    lastError = ex;
                }
            }
            if (lastError != null) throw lastError;
            return null;
        }
        private bool bundleOnly, distributionOffline;
        private string loginNotice;
        internal string UpdateNotice => (bundleOnly ? "帮手更新源暂时不可用。" : "") +
            (loginNotice ?? (distributionOffline ? "暂时无法核对" + (IsSoil ? "橙月" : "蓝月") + "官方版本。" : ""));
        internal string CurrentStatus => UpdateNotice.Length == 0 ? UpdateInspection.CurrentMessage :
            (bundleOnly ? "已安装的插件与随包版本一致。" : "帮手插件已是最新版本。") + UpdateNotice;

        private bool CanUseBundle(string version, string imageHash, ReleaseInfo installed)
        {
            if (!AcceptsPracticeLogin(release, version, imageHash)) return false;
            if (installed != null && !installed.IsLegacy &&
                (installed.revision > release.revision || UpdateInspection.Number(installed.version) > UpdateInspection.Number(release.version) ||
                installed.revision == release.revision && !string.Equals(installed.pluginHash, release.pluginHash, StringComparison.OrdinalIgnoreCase)))
                return false;
            return Matches(Path.Combine(bundle, release.ArchiveName), release.pluginHash) ||
                PracticePluginReady(release, installed);
        }

        private async Task<(ReleaseInfo selected, string packageDir, string packageUrl)> ResolveRelease(string version, string imageHash,
            string updateSource, bool forPracticeLogin = false, CancellationToken cancellation = default, bool allowBundle = true)
        {
            cancellation.ThrowIfCancellationRequested();
            bundleOnly = false;
            bool MatchesClient(ReleaseInfo candidate) => candidate != null && !candidate.IsLegacy && candidate.IsSoilPackage == IsSoil &&
                (forPracticeLogin ? AcceptsPracticeLogin(candidate, version, imageHash) : candidate.AcceptsGame(version, imageHash));

            var installed = InstalledRelease();
            var selected = release.gameVersion == version && release.IsSoilPackage == IsSoil ? release : null;
            if (installed?.gameVersion == version && !installed.IsLegacy && (selected == null || installed.revision > selected.revision)) selected = installed;
            string packageDir = bundle;
            string packageUrl = null;
            var source = string.IsNullOrWhiteSpace(updateSource) ? release.updateBaseUrl : updateSource.Trim();
            var local = Path.GetFullPath(Path.Combine(bundle, "..", "practice-updates"));
            ReleaseInfo offered;
            Uri feed = null;
            if (string.IsNullOrWhiteSpace(source))
            {
                var path = Path.Combine(local, "desktop", version + ".json");
                if (!File.Exists(path)) path = Path.Combine(local, version + ".json");
                offered = File.Exists(path) ? ReleaseInfo.ParseOffer(File.ReadAllText(path)) : null;
            }
            else
            {
                feed = ReleaseInfo.Https(source.TrimEnd('/') + "/");
                if (feed.Query.Length != 0) throw new InvalidDataException("更新源应填写发布目录地址。");
                // Pre-1.0.3 readers cannot enforce a predecessor. Keep future official
                // descriptors out of their unversioned path. Custom sources retain their layout.
                var official = GitHubReleaseNews.IsOfficial(source, release);
                var relativeFeed = official ? "desktop/" : "";
                var canUseBundle = official && allowBundle && CanUseBundle(version, imageHash, installed);
                using (var lookup = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
                {
                    // Do not spend four sequential network timeouts on a usable full Windows package.
                    if (canUseBundle) lookup.CancelAfter(TimeSpan.FromSeconds(8));
                    try
                    {
                        offered = await RemoteRelease(new Uri(feed, relativeFeed + version + ".json"), lookup.Token).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (canUseBundle && !cancellation.IsCancellationRequested &&
                        (ex is HttpRequestException || ex is OperationCanceledException))
                    {
                        cancellation.ThrowIfCancellationRequested();
                        bundleOnly = true;
                        return (release, bundle, null);
                    }
                }
            }
            if (offered != null)
            {
                offered = offered.ForChannel(channel);
                if (offered.gameVersion != version) throw new InvalidDataException("发布清单的游戏版本不匹配。");
                if (offered.IsSoilPackage == IsSoil && ((selected == null && !forPracticeLogin) || (MatchesClient(offered) &&
                    (!MatchesClient(selected) || offered.revision >= selected.revision))))
                {
                    if (selected?.revision == offered.revision && !string.Equals(selected.pluginHash, offered.pluginHash,StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("同一发布编号对应了不同的插件包。");
                    selected = offered;
                    var relative = "packages/" + offered.pluginHash.ToLowerInvariant() + "/";
                    if (feed == null) packageDir = Path.Combine(local, relative.Replace('/',Path.DirectorySeparatorChar));
                    else
                    {
                        if (string.IsNullOrWhiteSpace(offered.updateBaseUrl)) offered.updateBaseUrl = feed.AbsoluteUri.TrimEnd('/');
                        packageUrl = string.IsNullOrWhiteSpace(offered.pluginUrl)
                            ? new Uri(feed, relative + offered.ArchiveName).AbsoluteUri : offered.pluginUrl;
                    }
                }
            }
            // Keep the newest usable revision, including when only the client's date label changed.
            foreach (var localRelease in new[] { installed, release })
            {
                if (!MatchesClient(localRelease) || (MatchesClient(selected) && selected.revision >= localRelease.revision)) continue;
                selected = localRelease;
                packageDir = bundle;
                packageUrl = null;
            }
            return (selected, packageDir, packageUrl);
        }

        internal string PracticeGamePath(string configuredGame)
        {
            // Soil stores separate SDO and WeGame roots. Only the console's explicit choice
            // can distinguish them. Do not import or rewrite a V3 profile on this path.
            if (IsSoil) return configuredGame;
            var hasConfigured = !string.IsNullOrWhiteSpace(configuredGame) && File.Exists(configuredGame) &&
                string.Equals(Path.GetFileName(configuredGame), "ffxiv_dx11.exe", StringComparison.OrdinalIgnoreCase);
            var launcherConfig = Path.Combine(profile, "launcherConfigV3.json");
            if (File.Exists(launcherConfig))
            {
                try
                {
                    var config = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(launcherConfig));
                    if (config != null && config.TryGetValue("GamePath", out var value) &&
                        value is string root && !string.IsNullOrWhiteSpace(root))
                    {
                        var game = Path.Combine(root, "game", "ffxiv_dx11.exe");
                        if (File.Exists(game))
                        {
                            if (hasConfigured && !string.Equals(Path.GetFullPath(game), Path.GetFullPath(configuredGame), StringComparison.OrdinalIgnoreCase))
                            {
                                EnsureLauncherConfig(profile, configuredGame);
                                return Path.GetFullPath(configuredGame);
                            }
                            return game;
                        }
                        if (hasConfigured)
                        {
                            EnsureLauncherConfig(profile, configuredGame);
                            return Path.GetFullPath(configuredGame);
                        }
                        throw new IOException("练习启动器配置的游戏目录中找不到客户端。请恢复该游戏目录，或在控制台中重新选择 ffxiv_dx11.exe。");
                    }
                }
                catch (ArgumentException) { }
                catch (InvalidOperationException) { }
            }
            return configuredGame;
        }

        private bool PracticeLoginFilesReady(ReleaseInfo selected, SoilTarget soilTarget)
        {
            if (selected == null || selected.IsLegacy || selected.IsSoilPackage != IsSoil || Directory.Exists(LegacyPluginRoot)) return false;
            var plugin = Path.Combine(profile, "installedPlugins", "tataruhelper", selected.version);
            var verifier = ForSelection(selected);
            return verifier.PracticeFilesReady(plugin, selected) && !verifier.OlderSoilPlugins().Any() && FindLauncher() != null &&
                (IsSoil ? SupportsSoil(selected) && soilTarget != null && soilTarget.Ready(soilTarget.DirectoryFor(profile)) &&
                    soilTarget.VerifiedForPractice(soilTarget.DirectoryFor(profile)) :
                    BlueReady(selected)) &&
                SelectedRuntimeReady(selected);
        }

        private bool AcceptsPracticeLogin(ReleaseInfo selected, string version, string imageHash) =>
            selected != null && !selected.IsLegacy && selected.IsSoilPackage == IsSoil && (!IsSoil || SupportsSoil(selected)) &&
            selected.AcceptsGame(version, imageHash) &&
            string.Equals(selected.keepaliveReferenceHash, imageHash, StringComparison.OrdinalIgnoreCase);

        internal async Task<System.Diagnostics.ProcessStartInfo> PreparePracticeLogin(string configuredGame, string updateSource,
            string zipOverride, IProgress<string> progress)
        {
            bundleOnly = distributionOffline = false;
            loginNotice = null;
            var game = PracticeGamePath(configuredGame);
            var version = ReadGameVersion(game);
            var imageHash = Hash(game);
            var installed = InstalledRelease();
            SoilTarget soilTarget = null;
            if (IsSoil)
            {
                if (!AcceptsPracticeLogin(release, version, imageHash))
                    throw new InvalidDataException("此帮手尚未适配当前游戏与橙月组合。请检查更新或下载新版完整包。");
                soilTarget = await ResolveSoilDistribution(progress).ConfigureAwait(false);
                officialLauncher = soilTarget.Launcher;
            }
            else await CheckBlueDistribution(release, progress, default).ConfigureAwait(false);
            RejectLauncherRollback();
            // A compatible installation can still predate the console's bundled plugin.
            bool compareBundle = string.IsNullOrWhiteSpace(updateSource) &&
                string.IsNullOrWhiteSpace(zipOverride) && release.gameVersion == version &&
                AcceptsPracticeLogin(release, version, imageHash);
            if (compareBundle && installed != null && !installed.IsLegacy && release.revision == installed.revision &&
                !string.Equals(release.pluginHash, installed.pluginHash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("同一发布编号对应了不同的插件包。");

            // A ready profile takes precedence unless this desktop shipped a newer build.
            // First use and repair can both use the adjacent verified archive without a feed request.
            if (AcceptsPracticeLogin(installed, version, imageHash) && (!compareBundle || installed.revision >= release.revision) &&
                PracticeLoginFilesReady(installed, soilTarget))
            {
                TryRecoverBlueLauncher(progress, installationLocked: false);
                RememberVerifiedLauncher();
                return IsSoil ? SoilStartInfo(profile, installed, game) : LoginStartInfo(profile, installed, game);
            }

            (ReleaseInfo selected, string packageDir, string packageUrl) offer;
            if (AcceptsPracticeLogin(installed, version, imageHash) && string.IsNullOrWhiteSpace(updateSource) &&
                installed.revision >= release.revision && PracticePluginReady(installed, installed))
                offer = (installed, bundle, null);
            else if (compareBundle && (installed == null || installed.IsLegacy || release.revision >= installed.revision) &&
                (PracticePluginReady(release, installed) || Matches(Path.Combine(bundle, release.ArchiveName), release.pluginHash)))
            {
                progress.Report("正在更新随帮手提供的练习组件…");
                offer = (release, bundle, null);
            }
            else
            {
                progress.Report("正在查找游戏 " + version + " 的练习适配包…");
                try
                {
                    offer = await ResolveRelease(version, imageHash, updateSource, forPracticeLogin: true,
                        allowBundle: string.IsNullOrWhiteSpace(zipOverride)).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is HttpRequestException || ex is OperationCanceledException)
                {
                    throw new IOException("暂时无法连接练习更新服务。请稍后重试，或用常用启动器登录正式游戏。", ex);
                }
            }
            var (selected, packageDir, packageUrl) = offer;
            if (!AcceptsPracticeLogin(selected, version, imageHash))
                throw new IOException("游戏 " + version + " 的客户端文件尚无匹配的练习适配包。请用常用启动器登录正式游戏，或稍后重试练习入口。");

            UpdateInspection.RequireSupportedUpdate(selected);
            if (!Directory.Exists(packageDir) && Matches(Path.Combine(bundle, selected.ArchiveName), selected.pluginHash))
                packageDir = bundle;
            var installer = ForSelection(selected);
            soilTarget = await installer.InstallForTarget(game, packageUrl ?? zipOverride, progress, soilTarget, packageDir,
                forLogin: true).ConfigureAwait(false);
            officialLauncher = installer.officialLauncher;
            blueTarget = installer.blueTarget;
            loginNotice = installer.loginNotice;

            game = PracticeGamePath(configuredGame);
            if (!AcceptsPracticeLogin(selected, ReadGameVersion(game), Hash(game)))
                throw new IOException("检查期间游戏文件发生变化。请在游戏更新完成后重新打开练习入口。");
            var prepared = InstalledRelease();
            if (prepared == null || prepared.revision != selected.revision || !string.Equals(prepared.pluginHash, selected.pluginHash, StringComparison.OrdinalIgnoreCase) ||
                !PracticeLoginFilesReady(prepared, soilTarget))
                throw new IOException("练习组件尚未就绪。请在控制台中重新检查并更新。");
            return IsSoil ? SoilStartInfo(profile, prepared, game) : LoginStartInfo(profile, prepared, game);
        }


        private EnvironmentInstaller ForSelection(ReleaseInfo selected) =>
            new EnvironmentInstaller(profile, cache, bundle, selected, channel)
                { officialLauncher = this.officialLauncher, blueTarget = this.blueTarget, blueUpdate = this.blueUpdate,
                    PreviousLauncher = this.PreviousLauncher, PreferredLauncher = this.PreferredLauncher,
                    blueDownload = this.blueDownload,
                    PackageHandler = this.PackageHandler };

        private bool PracticePluginReady(ReleaseInfo selected, ReleaseInfo installed)
        {
            var verifier = ForSelection(selected);
            return !Directory.Exists(LegacyPluginRoot) && !verifier.OlderSoilPlugins().Any() &&
                verifier.PracticeFilesReady(Path.Combine(profile, "installedPlugins", "tataruhelper", selected.version), installed);
        }

        private bool NeedsDesktop(ReleaseInfo selected) => IsLiveConsoleBundle &&
            (UpdateInspection.Number(selected.version) > UpdateInspection.Number(release.version) ||
             selected.version == release.version && selected.revision > release.revision) &&
            ConsoleUpdateAvailable(CurrentConsoleExecutablePath(), selected);

        internal bool AlreadyCurrent { get; private set; }

        internal async Task<string> CheckAvailable(string game, string updateSource, bool looks)
            => (await InspectUpdates(game, updateSource, true).ConfigureAwait(false)).Status;

        // Alerts and the full environment check must use the same game and release selection.
        // Periodic checks do not need to re-hash the entire framework or inspect the launcher.
        internal async Task<UpdateInspection> InspectUpdates(string game, string updateSource, bool inspectEnvironment,
            CancellationToken cancellation = default, string zipOverride = null)
        {
            distributionOffline = false;
            loginNotice = null;
            var version = ReadGameVersion(game);
            var imageHash = Hash(game);
            var offer = await ResolveRelease(version, imageHash, updateSource, cancellation: cancellation,
                allowBundle: string.IsNullOrWhiteSpace(zipOverride)).ConfigureAwait(false);
            cancellation.ThrowIfCancellationRequested();
            var selected = offer.selected;
            if (selected == null) return new UpdateInspection("当前更新源没有适配游戏 " + version + " 的练习包。");
            if (!selected.AcceptsGame(version, imageHash)) return new UpdateInspection("游戏文件与版本 " + version + " 的发布清单不匹配。");
            if (selected.PracticeAvailability.Length == 0 && UpdateInspection.RequiresFullDownload(release.version, selected))
                return UpdateInspection.Download(selected);
            var updates = new List<string>();
            var verifier = new EnvironmentInstaller(profile, cache, offer.packageDir, selected, channel);
            var plugin = Path.Combine(profile, "installedPlugins", "tataruhelper", selected.version);
            var installed = InstalledRelease();
            bool needsPlugin = Directory.Exists(LegacyPluginRoot) || !verifier.PracticeFilesReady(plugin, installed) ||
                verifier.OlderSoilPlugins().Any();
            bool needsConsole = NeedsDesktop(selected);
            if (needsPlugin)
                updates.Add("塔塔露帮手插件 " + UpdateInspection.Display(selected.version));
            else
            {
                // A launcher can leave intact files behind without the selected channel's
                // receipt. Repair the record without advertising or reinstalling the DLL.
                if (installed == null) updates.Add((IsSoil ? "橙月" : "蓝月") + "插件安装记录");
                if (inspectEnvironment && !DalamudRepository.Configure(profile, selected, false))
                    updates.Add("卫月的塔塔露帮手插件仓库");
            }
            if (inspectEnvironment)
            {
                if (IsSoil)
                {
                    // Never let the old desktop's framework check hide a newer desktop offer.
                    if (needsConsole) updates.Add("橙月卫月 " + selected.soilRelease + "（重启后核对）");
                    else if (!SupportsSoil(selected)) updates.Add("与橙月配套的帮手完整包");
                    else
                    {
                        SoilTarget target;
                        try { target = await ResolveSoilDistribution(null, cancellation).ConfigureAwait(false); }
                        catch (InvalidDataException ex) { return new UpdateInspection(ex.Message); }
                        catch (SoilOfflineException ex) { return new UpdateInspection(ex.Message); }
                        officialLauncher = target.Launcher;
                        if (!target.Ready(target.DirectoryFor(profile))) updates.Add("橙月卫月 " + target.Release);
                        else if (!target.VerifiedForPractice(target.DirectoryFor(profile))) updates.Add("橙月卫月兼容性核对");
                    }
                    if (FindLauncher() == null)
                    {
                        if (ManualLauncher && !needsConsole) return new UpdateInspection(LauncherProblem);
                        updates.Add("橙月启动器");
                    }
                    if (!ConfigureSoil(profile, game, false)) updates.Add("橙月登录配置");
                }
                else
                {
                    await CheckBlueDistribution(selected, null, cancellation).ConfigureAwait(false);
                    if (!BlueReady(selected)) updates.Add("蓝月卫月 " + (blueTarget?.AssemblyVersion ?? selected.frameworkVersion));
                    var launcher = FindLauncher();
                    if (launcher == null)
                    {
                        if (ManualLauncher && !needsConsole) return new UpdateInspection(LauncherProblem);
                        updates.Add("蓝月启动器 " + (blueDownload ?? Launcher).VersionName);
                    }
                    else if (BlueRecoveryPackage(launcher) != null) updates.Add("从本机备份恢复蓝月 " + BlueInPlaceVersion);
                }
                if (IsLiveConsoleBundle && !SelectedRuntimeReady(selected)) updates.Add("x64 .NET 10 运行时");
            }
            if (needsConsole) updates.Add("塔塔露帮手控制台");
            // Publishing can also activate a framework that is already present on disk.
            if (updates.Count == 0 && installed != null && (installed.gameVersion != selected.gameVersion ||
                (IsSoil ? installed.soilRelease != selected.soilRelease :
                    installed.frameworkVersion != selected.frameworkVersion || !string.Equals(installed.frameworkDll, selected.frameworkDll, StringComparison.OrdinalIgnoreCase))))
                updates.Add("练习启动配置");
            if (selected.PracticeAvailability.Length > 0 && updates.Count == 0)
                return new UpdateInspection(selected.PracticeAvailability.Trim());
            cancellation.ThrowIfCancellationRequested();
            var status = (updates.Count == 0 ? CurrentStatus
                : "可安装或更新：" + string.Join("、", updates) + "。点击「一键检查更新」安装。" + UpdateNotice) + selected.PracticeAvailability;
            var result = UpdateInspection.Compare(status, release, installed, selected, needsPlugin, needsConsole, updates.Count != 0);
            result.Notice = UpdateNotice;
            result.BundledPlugin = result.Plugin && !result.Console && ReferenceEquals(selected, release) &&
                Matches(Path.Combine(bundle, release.ArchiveName), release.pluginHash);
            return result;
        }

        // A desktop that cannot validate the new host replaces the Windows bundle first.
        // Require the matching download, the previous installation and the new executable
        // before finishing that update. A fresh extraction alone must not install anything.
        internal async Task<bool> TryResumeSoilUpdate(string game, ReleaseInfo selected, IProgress<string> progress,
            CancellationToken cancellation)
        {
            if (!IsSoil || !IsLiveConsoleBundle || !SupportsSoil(selected) ||
                selected.version != release.version || selected.revision != release.revision ||
                selected.previousConsoleVersion != release.previousConsoleVersion ||
                selected.latestSourceConsoleVersion != release.latestSourceConsoleVersion ||
                selected.pluginHash != release.pluginHash || selected.consoleZipHash == null || selected.consoleHash == null)
                return false;
            var before = InstalledRelease();
            if (before == null || before.IsLegacy || !UpdateInspection.SupportsUpdateFrom(before.version, selected) ||
                before.revision >= release.revision || !Matches(CurrentConsoleExecutablePath(), selected.consoleHash) ||
                !Matches(Path.Combine(bundle, release.ArchiveName), release.pluginHash) ||
                !HasConsoleDownload(before, selected))
                return false;
            cancellation.ThrowIfCancellationRequested();
            await Install(game, null, false, progress).ConfigureAwait(false);
            return true;
        }

        internal async Task<bool> CheckAndUpdate(string game, string updateSource, string zipOverride, bool looks, IProgress<string> progress,
            ReleaseInfo expected = null)
        {
            var version = ReadGameVersion(game);
            AlreadyCurrent = false;
            distributionOffline = false;
            loginNotice = null;
            progress.Report("正在检查游戏 " + version + " 对应的练习版本…");
            var imageHash = Hash(game);
            var (selected, packageDir, packageUrl) = await ResolveRelease(version, imageHash, updateSource,
                allowBundle: string.IsNullOrWhiteSpace(zipOverride)).ConfigureAwait(false);
            if (bundleOnly) progress.Report(UpdateNotice);
            UpdateInspection.RequireSupportedUpdate(selected);
            if (expected != null && !UpdateInspection.SameOffer(expected, selected))
                throw new InvalidDataException("可用版本已变化，请在消息中心重新检查后再更新。");
            if (selected == null)
            {
                return false;
            }
            if (!Directory.Exists(packageDir) && Matches(Path.Combine(bundle,selected.ArchiveName), selected.pluginHash)) packageDir = bundle;
            if (!NeedsDesktop(selected))
            {
                var installed = InstalledRelease();
                var samePlugin = (installed == null || installed.revision == selected.revision && installed.version == selected.version &&
                    string.Equals(installed.pluginHash, selected.pluginHash, StringComparison.OrdinalIgnoreCase)) &&
                    PracticePluginReady(selected, installed);
                SoilTarget soil = null;
                if (IsSoil)
                {
                    soil = await ResolveSoilDistribution(progress).ConfigureAwait(false);
                    officialLauncher = soil.Launcher;
                }
                else await CheckBlueDistribution(selected, progress, default).ConfigureAwait(false);
                RejectLauncherRollback();
                if (samePlugin && installed != null && selected.AcceptsGame(version, imageHash) && selected.PracticeAvailability.Length == 0 &&
                    PracticeLoginFilesReady(selected, soil) && DalamudRepository.Configure(profile, selected, false) &&
                    (!IsSoil || ConfigureSoil(profile, game, false)))
                {
                    if (!IsSoil) EnsureLauncherConfig(profile, game);
                    TryRecoverBlueLauncher(progress, installationLocked: false);
                    RememberVerifiedLauncher();
                    AlreadyCurrent = true;
                    progress.Report(CurrentStatus);
                    return true;
                }
                var installer = ForSelection(selected);
                await installer.InstallForTarget(game, packageUrl ?? zipOverride, progress, soil, packageDir).ConfigureAwait(false);
                ResolvedLauncher = installer.ResolvedLauncher;
                blueFolder = installer.blueFolder;
                loginNotice = installer.loginNotice;
                AlreadyCurrent = samePlugin && installed == null && selected.PracticeAvailability.Length == 0;
                return true;
            }

            // The verified Windows bundle already contains both plugin archives. Keep the
            // original bundle path for optional launcher files supplied by the player.
            async Task InstallComponents(string staged)
            {
                SoilTarget target = null;
                if (IsSoil)
                {
                    if (!SupportsSoil(selected)) return;
                    // A newer desktop can extend the verified host list without changing its
                    // build label. Only a preflight failure may defer this part of the update.
                    try { target = await CheckSoilDistribution(progress).ConfigureAwait(false); }
                    catch (Exception ex) when ((ex is InvalidDataException || ex is IOException) &&
                        GitHubReleaseNews.IsOfficial(updateSource, release))
                    {
                        progress.Report("当前帮手无法核对橙月组件，将先更新控制台，重启后再检查。");
                        return;
                    }
                }
                if (!IsSoil) await CheckBlueDistribution(selected, progress, default).ConfigureAwait(false);
                var installer = ForSelection(selected);
                if (target != null) installer.officialLauncher = target.Launcher;
                if (ManualLauncher && installer.FindLauncher() == null)
                {
                    progress.Report(LauncherProblem + "将先更新控制台，重启后请重新选择启动器。");
                    return;
                }
                try { await installer.InstallForTarget(game, packageUrl ?? zipOverride, progress, target, staged).ConfigureAwait(false); }
                catch (FrameworkPendingException)
                {
                    progress.Report("官方组件已更新，将在控制台重启后继续核对插件。");
                }
            }
            var feedRoot = string.IsNullOrWhiteSpace(updateSource)
                ? Path.GetFullPath(Path.Combine(bundle, "..", "practice-updates"))
                : null;
            await StageAndApplyConsoleUpdate(bundle, selected, feedRoot, progress, InstallComponents).ConfigureAwait(false);
            ConsoleUpdatedPendingRestart = true;
            return true;
        }
    }
}
