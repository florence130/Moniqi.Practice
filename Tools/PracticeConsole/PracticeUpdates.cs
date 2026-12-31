using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Moniqi.Desktop
{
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
            var bytes = await PublishedMetadata(address, 131072, cancellation).ConfigureAwait(false);
            if (bytes == null) return null;
            using (var reader = new StreamReader(new MemoryStream(bytes))) return ReleaseInfo.ParseOffer(reader.ReadToEnd());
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
                (IsSoil ? SupportsSoilLogin(selected) && soilTarget != null && soilTarget.Ready(soilTarget.DirectoryFor(profile)) &&
                    SoilVerifiedForPlugin(soilTarget, selected) :
                    BlueReady(selected)) &&
                SelectedRuntimeReady(selected);
        }

        private bool AcceptsPracticeLogin(ReleaseInfo selected, string version, string imageHash) =>
            selected != null && !selected.IsLegacy && selected.IsSoilPackage == IsSoil && (!IsSoil || SupportsSoilLogin(selected)) &&
            selected.AcceptsGame(version, imageHash) &&
            string.Equals(selected.keepaliveReferenceHash, imageHash, StringComparison.OrdinalIgnoreCase);

        internal async Task<System.Diagnostics.ProcessStartInfo> PreparePracticeLogin(string configuredGame, string updateSource,
            string zipOverride, IProgress<string> progress)
        {
            LauncherOnly = false;
            try { return await PrepareVerifiedPractice(configuredGame, updateSource, zipOverride, progress).ConfigureAwait(false); }
            catch (Exception ex) when (ex is FrameworkPendingException || ex is SoilOfflineException || ex is SoilPublicationPendingException)
            {
                // A launcher can still sign in normally. Leave the plugin, runner selection,
                // repository and verification receipts untouched until practice is verified.
                var game = PracticeGamePath(configuredGame);
                if (!AcceptsPracticeLogin(release, ReadGameVersion(game), Hash(game))) throw;
                var launcher = FindLauncher();
                if (launcher == null) throw;
                LauncherOnly = true;
                loginNotice = "卫月更新尚未核验，本次仅启动登录器。原插件已保留，练习可能暂不可用，下次登录会重新核对。";
                progress?.Report(loginNotice);
                return PublisherStartInfo(launcher, profile);
            }
        }

        internal bool LauncherOnly { get; private set; }

        private static System.Diagnostics.ProcessStartInfo PublisherStartInfo(string launcher, string root)
        {
            var start = new System.Diagnostics.ProcessStartInfo(launcher) {
                UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(launcher),
                Arguments = "--roamingPath \"" + Path.GetFullPath(root) + "\""
            };
            start.EnvironmentVariables.Remove("XL_NOAUTOUPDATE");
            start.EnvironmentVariables.Remove("DALAMUD_RUNTIME");
            return start;
        }

        private async Task<bool> LocalLoginReady(ReleaseInfo installed, bool requireVerifiedRunner, IProgress<string> progress)
        {
            officialLauncher = OfflineLauncher();
            blueUpdate = blueDownload = null;
            publishedLaunchers = Array.Empty<LauncherRelease>();
            blueTarget = null;
            blueFolder = null;
            if (!PracticePluginReady(installed, installed)) return false;
            if (FindLauncher() == null)
            {
                // A launcher can update at the same time as Hooks. Authenticate its
                // installed files independently of the framework publication service.
                if (requireVerifiedRunner || !HasLauncherFramework() || !ChecksLoadedHost(installed) ||
                    !SelectedRuntimeReady(installed) || !LauncherCandidates().Any(File.Exists) ||
                    !IsLiveConsoleBundle && MetadataHandler == null) return false;
                if (IsSoil)
                {
                    using var client = new HttpClient(CreateMetadataHandler()) {
                        Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = 1048576 };
                    client.DefaultRequestHeaders.UserAgent.ParseAdd("Moniqi-PracticeConsole/1.0");
                    try
                    {
                        publishedLaunchers = SoilLauncherReleases(await client.GetStringAsync(
                            SoilLauncherDistribution + "releases.win.json").ConfigureAwait(false));
                    }
                    catch (Exception ex) when (ex is HttpRequestException || ex is OperationCanceledException)
                    {
                        throw new IOException("暂时无法核对本机橙月启动器的官方更新，请联网后重试。已保留原目录。", ex);
                    }
                    officialLauncher = publishedLaunchers[0];
                }
                else await ReadBlueDistribution(installed, progress, default, launcherOnly: true).ConfigureAwait(false);
                if (FindLauncher() == null && !await VerifyExistingLauncher(progress).ConfigureAwait(false)) return false;
            }
            if (!IsSoil && SelectLocalBlue(installed)) return true;
            if (requireVerifiedRunner || !SelectedRuntimeReady(installed)) return false;
            // The official launcher can update again after we return. New plugins verify
            // the host that actually loads them. No unknown runner is pinned here.
            if (HasLauncherFramework() && ChecksLoadedHost(installed)) return true;
            if (!IsSoil) return false;
            var local = CachedSoilTarget();
            return local != null && SoilVerifiedForPlugin(local, installed);
        }

        private System.Diagnostics.ProcessStartInfo ExistingLogin(ReleaseInfo installed, string game, IProgress<string> progress)
        {
            TryRecoverBlueLauncher(progress, installationLocked: false);
            RememberVerifiedLauncher();
            return IsSoil ? SoilStartInfo(profile, installed, game) : LoginStartInfo(profile, installed, game);
        }

        private async Task<System.Diagnostics.ProcessStartInfo> PrepareVerifiedPractice(string configuredGame, string updateSource,
            string zipOverride, IProgress<string> progress, bool requireVerifiedRunner = false)
        {
            bundleOnly = distributionOffline = false;
            loginNotice = null;
            var game = PracticeGamePath(configuredGame);
            var version = ReadGameVersion(game);
            var imageHash = Hash(game);
            var installed = InstalledRelease();
            var ordinaryLogin = string.IsNullOrWhiteSpace(updateSource) && string.IsNullOrWhiteSpace(zipOverride);
            var compareBundle = ordinaryLogin && release.gameVersion == version && AcceptsPracticeLogin(release, version, imageHash);
            if (compareBundle && installed != null && !installed.IsLegacy && release.revision == installed.revision &&
                !string.Equals(release.pluginHash, installed.pluginHash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("同一发布编号对应了不同的插件包。");
            var reuse = AcceptsPracticeLogin(installed, version, imageHash) && (!compareBundle || installed.revision >= release.revision);
            if (ordinaryLogin && reuse && await LocalLoginReady(installed, requireVerifiedRunner, progress).ConfigureAwait(false))
                return ExistingLogin(installed, game, progress);

            SoilTarget soilTarget = null;
            if (IsSoil)
            {
                if (!AcceptsPracticeLogin(release, version, imageHash))
                    throw new InvalidDataException("此帮手尚未适配当前游戏与橙月组合。请检查更新或下载新版完整包。");
                soilTarget = await ResolveSoilDistribution(progress).ConfigureAwait(false);
                officialLauncher = soilTarget.Launcher;
            }
            else await CheckBlueDistribution(release, progress, default).ConfigureAwait(false);
            if (reuse && PracticeLoginFilesReady(installed, soilTarget))
                return ExistingLogin(installed, game, progress);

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
            try
            {
                soilTarget = await installer.InstallForTarget(game, packageUrl ?? zipOverride, progress, soilTarget, packageDir,
                    forLogin: true).ConfigureAwait(false);
            }
            finally { officialLauncher = installer.officialLauncher; }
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
                    blueDownload = this.blueDownload, publishedLaunchers = this.publishedLaunchers,
                    PackageHandler = this.PackageHandler, MetadataHandler = this.MetadataHandler };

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
                    else if (!SupportsSoilLogin(selected)) updates.Add("与橙月配套的帮手完整包");
                    else
                    {
                        SoilTarget target;
                        try { target = await ResolveSoilDistribution(null, cancellation).ConfigureAwait(false); }
                        catch (InvalidDataException ex) { return new UpdateInspection(ex.Message); }
                        catch (SoilOfflineException ex) { return new UpdateInspection(ex.Message); }
                        catch (SoilPublicationPendingException ex) { return new UpdateInspection(ex.Message); }
                        officialLauncher = target.Launcher;
                        if (!target.Ready(target.DirectoryFor(profile))) updates.Add("橙月卫月 " + target.Release);
                        else if (!SoilVerifiedForPlugin(target, selected)) updates.Add("橙月卫月兼容性核对");
                    }
                    if (FindLauncher() == null)
                    {
                        if (ManualLauncher && !needsConsole && LauncherToVerify() == null) return new UpdateInspection(LauncherProblem);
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
                        if (ManualLauncher && !needsConsole && LauncherToVerify() == null) return new UpdateInspection(LauncherProblem);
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
            if (!IsSoil || !IsLiveConsoleBundle || !SupportsSoilLogin(selected) ||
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
                    if (!SupportsSoilLogin(selected)) return;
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
                if (ManualLauncher && installer.FindLauncher() == null && installer.LauncherToVerify() == null)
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
