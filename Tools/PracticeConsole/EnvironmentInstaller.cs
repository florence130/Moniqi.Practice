using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using SharpCompress.Archives.SevenZip;
using AnoMech.Cn;

namespace Moniqi.Desktop
{
    internal enum PracticeChannel { Blue, Soil }

    internal sealed partial class ReleaseInfo
    {
        public string pluginHash { get; set; }
        public string pluginUrl { get; set; }
        public string version { get; set; }
        public string soilRelease { get; set; }
        public Dictionary<string,string> files { get; set; }
        internal static ReleaseInfo Read()
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("release.json"))
            {
                if (stream == null) throw new InvalidOperationException("请使用附有发布清单的控制台。");
                using (var text = new StreamReader(stream))
                {
                    var release = Parse(text.ReadToEnd());
                    var contract = CnClientRelease.Current;
                    if (release.IsLegacy || release.IsSoilPackage || release.soilPlugin == null || !string.Equals(release.keepaliveReferenceHash, contract.KeepaliveReference.ExecutableSha256, StringComparison.OrdinalIgnoreCase) ||
                        release.gameVersion != contract.GameVersion || !string.Equals(release.gameHash, contract.ExecutableSha256, StringComparison.OrdinalIgnoreCase) ||
                        !string.Equals(release.structsDll, contract.FfcsSha256, StringComparison.OrdinalIgnoreCase) || !string.Equals(release.frameworkDll, contract.DalamudSha256, StringComparison.OrdinalIgnoreCase) ||
                        (release.soilRelease != null && release.soilRelease != contract.Soil?.Release))
                        throw new InvalidDataException("随包发布清单与游戏适配信息不一致。");
                    return release;
                }
            }
        }
    }

    internal sealed partial class EnvironmentInstaller
    {
        internal static string DefaultProfile => Path.Combine(ManagedDataPath, "PracticeClient");
        internal static string ProfileFor(PracticeChannel channel) => channel == PracticeChannel.Soil
            ? SelectSoilProfile(NativeSoilProfile, ManagedSoilProfile) : DefaultProfile;
        internal static string DataPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Moniqi", "Console");
        private static readonly Lazy<string> DefaultCache = new Lazy<string>(ResolveDefaultCachePath);
        internal static string CachePath => DefaultCache.Value;
        internal static string DownloadsPath => Path.Combine(CachePath, "downloads");
        internal bool ConsoleUpdatedPendingRestart { get; private set; }
        readonly string profile, cache, bundle;
        readonly ReleaseInfo release;
        readonly PracticeChannel channel;
        bool IsSoil => channel == PracticeChannel.Soil;
        internal EnvironmentInstaller(string profile, string cache, string bundle, ReleaseInfo release)
            : this(profile, cache, bundle, release, PracticeChannel.Blue) { }
        internal EnvironmentInstaller(string profile, string cache, string bundle, ReleaseInfo release, PracticeChannel channel)
        { this.profile = profile; this.cache = cache; this.bundle = bundle; this.release = release.ForChannel(channel); this.channel = channel; }
        internal static EnvironmentInstaller ForChannel(PracticeChannel channel, ReleaseInfo release) =>
            new EnvironmentInstaller(ProfileFor(channel), DownloadsPath, AppDomain.CurrentDomain.BaseDirectory, release, channel);
        internal static EnvironmentInstaller PrepareForChannel(PracticeChannel channel, ReleaseInfo release, IProgress<string> progress)
        {
            PrepareManagedProfile(DataPath, ManagedDataPath, ManagedName(channel), progress);
            return ForChannel(channel, release);
        }
        internal static string Hash(string file)
        {
            using (var f = File.OpenRead(file)) using (var h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(f)).Replace("-", "");
        }
        static bool Matches(string file, string hash) => File.Exists(file) && string.Equals(Hash(file), hash, StringComparison.OrdinalIgnoreCase);
        internal Task Install(string game, string url, bool looks, IProgress<string> progress) =>
            InstallForTarget(game, url, progress, null);

        private async Task<SoilTarget> InstallForTarget(string game, string url, IProgress<string> progress, SoilTarget soilTarget,
            string pluginDirectory = null, bool forLogin = false)
        {
            var version = ReadGameVersion(game);
            if (release.IsLegacy || IsSoil != release.IsSoilPackage || !release.AcceptsGame(version, Hash(game)))
                throw new IOException("所选游戏与此练习发布包的客户端版本或文件不匹配。");
            Directory.CreateDirectory(cache);
            using (var gate = new FileStream(Path.Combine(cache,"installation.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None))
            {
                var previous = InstalledRelease();
                if (previous != null && !previous.IsLegacy && (previous.gameVersion == release.gameVersion || previous.AcceptsGame(version, release.gameHash)) &&
                    (UpdateInspection.Number(previous.version) > UpdateInspection.Number(release.version) || previous.revision > release.revision ||
                    (previous.revision == release.revision && !string.Equals(previous.pluginHash,release.pluginHash,StringComparison.OrdinalIgnoreCase))))
                    throw new IOException("已有更新的练习版本，请重新检查更新。");
                if (IsSoil) ConfigureSoil(profile, game, false);
                try
                {
                    if (IsSoil) await EnsureSoilComponents(progress, soilTarget, forLogin).ConfigureAwait(false);
                    else await EnsureBlueComponents(progress).ConfigureAwait(false);
                }
                catch (Exception ex) when (forLogin && CanDeferComponentUpdate(ex))
                {
                    if (!TryUseLocalComponents(out soilTarget)) throw;
                    loginNotice = IsSoil
                        ? "橙月组件下载中断，本机已核验卫月 " + soilTarget.Release + "。实际版本由橙月启动器选择，下次登录会重试更新。"
                        : (ex is FrameworkPendingException ? "新版蓝月尚待兼容性核对，" : "蓝月组件更新中断，") +
                            "本次沿用本机已核验的卫月 " + (blueTarget?.AssemblyVersion ?? release.frameworkVersion) + "，下次登录会重试更新。";
                    progress.Report(loginNotice);
                }
                // Do not treat a failed plugin download as a publisher outage.
                await InstallPluginFrom(pluginDirectory ?? bundle, url, progress);
                if (IsSoil) EnsureSoilConfig(profile, game);
                else EnsureLauncherConfig(profile, game);
                SaveInstalledRelease(profile, release);
                RememberVerifiedLauncher();
                TryCleanup(PrunePreviousPlugins);
                TryCleanup(() => PruneDownloads(cache));
                return soilTarget;
            }
        }

        private bool CanDeferComponentUpdate(Exception error)
        {
            if (error is ComponentDownload.RouteFailure failure)
                return failure.Problem == ComponentDownload.RouteProblem.Network || failure.Problem == ComponentDownload.RouteProblem.Timeout;
            // Only Blue can pin the exact runner when a new layout is still under review.
            return !IsSoil && (error is FrameworkPendingException || error is HttpRequestException ||
                error is IOException && (error.InnerException is HttpRequestException || error.InnerException is OperationCanceledException));
        }

        // Re-select a complete installation under the installation lock. Assembly versions
        // alone cannot distinguish a repack or establish which runtime the runner needs.
        private bool TryUseLocalComponents(out SoilTarget soilTarget)
        {
            soilTarget = null;
            if (FindLauncher() == null)
            {
                var offered = Launcher;
                officialLauncher = OfflineLauncher();
                if (LauncherRelease.Number(Launcher.VersionName) >= LauncherRelease.Number(offered.VersionName)) return false;
                RejectLauncherRollback();
                if (FindLauncher() == null) return false;
            }
            if (IsSoil)
            {
                if (!SupportsSoil(release) || !SelectedRuntimeReady(release)) return false;
                soilTarget = CachedSoilTarget();
                return soilTarget != null;
            }
            blueTarget = null;
            if (BlueReady(release) && SelectedRuntimeReady(release)) return true;
            blueTarget = CachedBlueTarget(release);
            return blueTarget != null && BlueReady(release) && SelectedRuntimeReady(release);
        }
        private async Task EnsureBlueComponents(IProgress<string> progress)
        {
            progress.Report("正在检查蓝月卫月版本…");
            await EnsureLauncher(progress).ConfigureAwait(false);
            await StageBlueUpdate(progress).ConfigureAwait(false);
            var framework = FrameworkFolder(profile, release);
            if (blueFolder == null && FindBlueFramework(release) == null)
            {
                var archive = await Fetch("卫月框架", "https://aonyx.ffxiv.wang/File/Get/latest." + release.frameworkArchive.ToLowerInvariant() + ".7z", release.frameworkArchive, progress);
                Stage(framework, temp => {
                    ExtractVerifiedArchive(archive,temp);
                    File.WriteAllText(Path.Combine(temp,"version.json"),release.frameworkMetadata);
                    if (!FrameworkReady(temp, release)) throw new IOException("卫月组件校验失败。");
                });
            }
            await EnsureDotNetRuntime(progress, requirePortable: false);
        }
        private static string Child(string root, string name)
        {
            if (string.IsNullOrWhiteSpace(root) || string.IsNullOrWhiteSpace(name) || Path.IsPathRooted(name) || name.Contains(":"))
                throw new InvalidDataException("发布包文件路径无效。");
            // AppDomain.BaseDirectory already ends in a separator. Keep exactly one at the directory boundary.
            var fullRoot = Path.GetFullPath(root);
            var prefix = fullRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var path = Path.GetFullPath(Path.Combine(fullRoot, name));
            if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("发布包文件路径无效。");
            return path;
        }
        internal const string LoginArgument = "--practice-login";
        internal const string SoilLoginArgument = "--soil-login";
        internal string LauncherPath => FindLauncher() ?? ManagedLauncher;
        private string RuntimeProfile => IsSoil ? SoilSupportRoot(profile) : profile;
        static bool LauncherReady(string path) => Matches(path,"E8987FB1E6F3E7C61066C0568AC3442D4439BC1846360FA4B37AE3D7B12EB417") && Matches(Path.ChangeExtension(path,"dll"),LauncherAssemblyHash);
        private const string LauncherPackageHash="34C61D431476E15C810B5C91180C08130737B20A27E0AB3D76B4810FFD588314";
        private const string LauncherAssemblyHash="28AF2954E1BB141591425D25227692CC14EE5FF05CBCB84D6C9E59CD72D4CF54";
        private static void ExtractVerifiedArchive(string archive,string temp)
        {
            // Allow the 96 MiB Soil dictionary plus decoder history, only for a pinned archive.
            SharpCompress.Common.DictionarySizeLimits.Lzma2 = 132 * 1024 * 1024;
            using (var z = SevenZipArchive.OpenArchive(archive))
            using (var reader = z.ExtractAllEntries())
                while (reader.MoveToNextEntry())
                {
                    if (reader.Entry.IsDirectory) continue;
                    var path = Child(temp,reader.Entry.Key);
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    using(var output = new FileStream(path,FileMode.CreateNew)) reader.WriteEntryTo(output);
                }
        }
        static string FrameworkFolder(string profile, ReleaseInfo selected) => Path.Combine(profile,"moniqi-framework",selected.frameworkVersion);
        ProcessStartInfo LoginStartInfo(string profile, ReleaseInfo selected, string gameExecutable = null)
        {
            var launcher = FindLauncher() ?? throw new IOException("蓝月启动器已变化，请重新检查更新。");
            var framework = BluePracticeFolder(selected);
            if (!string.IsNullOrWhiteSpace(gameExecutable) && File.Exists(gameExecutable))
                EnsureLauncherConfig(profile, gameExecutable);
            DalamudRepository.Configure(profile, selected, true);
            var runner=Path.Combine(framework,"Dalamud.Injector.exe");
            var start=new ProcessStartInfo(launcher) {
                UseShellExecute=false, WorkingDirectory=Path.GetDirectoryName(launcher),
                Arguments="--roamingPath \""+Path.GetFullPath(profile)+"\" --dalamud-runner-override \""+runner+"\""
            };
            // Preflight normally updates the portable tree before login. Leave the publisher's
            // updater available as well, including when its release feed was temporarily offline.
            start.EnvironmentVariables.Remove("XL_NOAUTOUPDATE");
            var runtimeVer = RuntimeFor(selected);
            if (PortableRuntimeReady(profile, runtimeVer))
            {
                var portableRuntime = Path.GetFullPath(Path.Combine(profile, "runtime"));
                start.EnvironmentVariables["DOTNET_ROOT"] = portableRuntime;
                start.EnvironmentVariables["DOTNET_MULTILEVEL_LOOKUP"] = "0";
                start.EnvironmentVariables["DALAMUD_RUNTIME"] = portableRuntime;
            }
            else
            {
                var systemRuntime = SystemDesktopRuntime10Root(runtimeVer);
                if (!string.IsNullOrWhiteSpace(systemRuntime))
                    start.EnvironmentVariables["DOTNET_ROOT"] = systemRuntime;
            }
            return start;
        }

        internal static bool MakeShortcut(string profile,string shortcutPath,bool replaceOnlyPractice=false, PracticeChannel channel=PracticeChannel.Blue)
        {
            var shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic shortcut=null;
            try
            {
                var desktop=Assembly.GetExecutingAssembly().Location;
                var loginArgument = channel == PracticeChannel.Soil ? SoilLoginArgument : LoginArgument;
                bool exists=File.Exists(shortcutPath);
                shortcut=((dynamic)shell).CreateShortcut(shortcutPath);
                if(exists && replaceOnlyPractice)
                {
                    string target=shortcut.TargetPath;
                    string arguments=shortcut.Arguments;
                    var legacy=Path.Combine(profile,"moniqi-launcher","6.8.0-2","current","XIVLauncherCN.exe");
                    if(!((channel == PracticeChannel.Blue && string.Equals(target,legacy,StringComparison.OrdinalIgnoreCase)) ||
                         (string.Equals(Path.GetFileName(target),"MoniqiConsole.exe",StringComparison.OrdinalIgnoreCase) && arguments==loginArgument))) return false;
                }
                shortcut.TargetPath=desktop;
                shortcut.WorkingDirectory=Path.GetDirectoryName(desktop);
                shortcut.Arguments=loginArgument;
                shortcut.IconLocation=desktop+",0";
                shortcut.Description="塔塔露帮手 · " + (channel == PracticeChannel.Soil ? "橙月登录" : "蓝月登录") + "，登录前检查游戏和练习组件。";
                shortcut.Save();
                return true;
            }
            finally
            {
                if(shortcut!=null)System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shortcut);
                System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell);
            }
        }
        static bool FrameworkReady(string root, ReleaseInfo selected)
        {
            var metadataPath = Path.Combine(root, "version.json");
            if (!File.Exists(metadataPath) || new FileInfo(metadataPath).Length > 1048576) return false;
            try { if (!selected.FrameworkMatches(File.ReadAllText(metadataPath))) return false; }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException) { return false; }
            return FrameworkFilesReady(root, selected.frameworkHashList, selected.frameworkDll, selected.structsDll);
        }
        static bool FrameworkFilesReady(string root, string hashList, string dalamud, string structs)
        {
            return Matches(Path.Combine(root,"Dalamud.dll"),dalamud) &&
                Matches(Path.Combine(root,"FFXIVClientStructs.dll"),structs) && OfficialFilesReady(root, hashList);
        }
        static bool OfficialFilesReady(string root, string hashList)
        {
            var list=Path.Combine(root,"hashes.json");
            if (!Matches(list, hashList)) return false;
            var files = ValidateFileList(File.ReadAllText(list));
            using(var h=MD5.Create()) foreach(var p in files)
            {
                string file=Child(root,p.Key); if(!File.Exists(file))return false;
                using(var f=File.OpenRead(file)) if(!string.Equals(BitConverter.ToString(h.ComputeHash(f)).Replace("-",""),p.Value,StringComparison.OrdinalIgnoreCase))return false;
            }
            return true;
        }
        internal Task InstallPlugin(string url, IProgress<string> progress) => InstallPluginFrom(bundle, url, progress);

        private async Task InstallPluginFrom(string directory, string url, IProgress<string> progress)
        {
            if (release.IsLegacy) throw new InvalidDataException("请使用塔塔露帮手 1.0 或更新的插件包。");
            if (IsSoil != release.IsSoilPackage || (IsSoil && !SupportsSoil(release)))
                throw new InvalidDataException("插件与登录入口不匹配，请重新解压完整的塔塔露帮手安装包。");
            var destination = Path.Combine(profile,"installedPlugins","tataruhelper",release.version);
            if (IsSoil)
            {
                RequireOrdinaryPath(Path.Combine(profile, "moniqi-install"));
                RequireOrdinaryPath(Path.Combine(profile, "installedPlugins"));
                RequireOrdinaryPath(Path.GetDirectoryName(destination));
                RequireOrdinaryPath(destination);
            }
            if (PracticeFilesReady(destination, InstalledRelease()))
            {
                RetirePreviousPlugins();
                SyncOlderPracticeFolders(destination);
                DalamudRepository.Configure(profile, release, true);
                return;
            }
            progress.Report("正在校验练习插件…");
            var zip = Path.Combine(directory,release.ArchiveName);
            if (!Matches(zip, release.pluginHash))
            {
                var customOverride = !string.IsNullOrWhiteSpace(url) && !string.Equals(url.Trim(), release.pluginUrl, StringComparison.OrdinalIgnoreCase);
                var source = string.IsNullOrWhiteSpace(url) ? release.pluginUrl : url.Trim();
                var fallback = customOverride ? null : release.FeedPackageUrl;
                if (string.IsNullOrWhiteSpace(source)) source = fallback;
                if (string.IsNullOrWhiteSpace(source)) throw new IOException("缺少配套插件。请将 " + release.ArchiveName + " 放回控制台旁，或填写该版本的 HTTPS 下载地址。");
                zip = await Fetch("练习插件", source, release.pluginHash, progress, fallback);
            }
            Stage(destination, temp => {
                using (var z = ZipFile.OpenRead(zip))
                {
                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var e in z.Entries)
                    {
                        if (!release.files.ContainsKey(e.FullName) || !seen.Add(e.FullName)) throw new InvalidDataException("插件文件清单不匹配。");
                        e.ExtractToFile(Child(temp,e.FullName));
                    }
                }
                if (!release.files.All(p => Matches(Child(temp,p.Key),p.Value))) throw new InvalidDataException("插件完整性校验失败。");
                var metadata = new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(File.ReadAllText(Path.Combine(temp,"tataruhelper.json")));
                var assembly = AssemblyName.GetAssemblyName(Path.Combine(temp, "tataruhelper.dll"));
                if (assembly.Name != "tataruhelper" || assembly.Version.ToString() != release.version || !Equals(metadata["Name"],"塔塔露帮手") ||
                    !Equals(metadata["ApplicableVersion"],release.ManifestGameVersion) || !Equals(metadata["AssemblyVersion"],release.version)) throw new InvalidDataException("练习插件包版本与更新清单不匹配。");
                WriteInstallIdentity(temp,"tataruhelper",release.Repository,Directory.Exists(destination) ? destination : PreviousPracticeFolder());
            }, RetirePreviousPlugins);
            SyncOlderPracticeFolders(destination);
            DalamudRepository.Configure(profile, release, true);
        }

        private void SyncOlderPracticeFolders(string sourceDirectory)
        {
            if (IsSoil) return;
            var root = Path.Combine(profile, "installedPlugins", "tataruhelper");
            Version currentVersion;
            if (!Directory.Exists(root) || !Directory.Exists(sourceDirectory) || !Version.TryParse(release.version, out currentVersion)) return;
            RequireOrdinaryPath(Path.GetDirectoryName(root));
            RequireOrdinaryPath(root);
            foreach (var dir in Directory.GetDirectories(root)
                .Where(path => Version.TryParse(Path.GetFileName(path), out var v) && v < currentVersion &&
                    (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0)
                .OrderByDescending(path => Version.Parse(Path.GetFileName(path))).Take(1))
            {
                foreach (var entry in release.files)
                {
                    if (string.Equals(entry.Key, "tataruhelper.json", StringComparison.OrdinalIgnoreCase)) continue;
                    var src = Child(sourceDirectory, entry.Key);
                    if (!File.Exists(src) || InstalledFileMatches(dir, entry.Key, entry.Value)) continue;
                    try
                    {
                        var dst = Child(dir, entry.Key);
                        RequireOrdinaryPath(dst);
                        Directory.CreateDirectory(Path.GetDirectoryName(dst));
                        File.Copy(src, dst, true);
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }
        private bool PracticeFilesReady(string directory, ReleaseInfo installed)
        {
            // A launcher-managed install may predate the console receipt. It still has to match
            // every file of the selected channel before it can be adopted without a ZIP.
            return !release.IsLegacy && release.IsSoilPackage == IsSoil &&
                (installed == null || (installed.version == release.version && !installed.IsLegacy &&
                installed.IsSoilPackage == IsSoil && installed.ManifestGameVersion == release.ManifestGameVersion &&
                string.Equals(installed.files["tataruhelper.json"], release.files["tataruhelper.json"], StringComparison.OrdinalIgnoreCase))) &&
                release.files.All(p => InstalledFileMatches(directory, p.Key, p.Value));
        }

        private string PreviousPracticeFolder()
        {
            var previous = InstalledRelease();
            var root = Path.Combine(profile,"installedPlugins","tataruhelper");
            foreach (var folder in new[] { root, LegacyPluginRoot })
            {
                if (!Directory.Exists(folder)) continue;
                var manifest = Path.GetFileName(folder) + ".json";
                var found = Directory.GetDirectories(folder)
                    .Where(dir => Version.TryParse(Path.GetFileName(dir),out _) && File.Exists(Path.Combine(dir,manifest)))
                    .OrderByDescending(dir => Path.GetFileName(dir) == previous?.version)
                    .ThenByDescending(dir => Version.Parse(Path.GetFileName(dir))).FirstOrDefault();
                if (found != null) return found;
            }
            return null;
        }
        private static void WriteInstallIdentity(string temp,string name,string from,string previousDirectory=null)
        {
            var path=Path.Combine(temp,name+".json");var serializer=new JavaScriptSerializer();
            var manifest=serializer.Deserialize<Dictionary<string,object>>(File.ReadAllText(path));
            if((string)manifest["InternalName"]!=name || Convert.ToInt32(manifest["DalamudApiLevel"])!=15)throw new InvalidDataException("插件版本不兼容。");
            var identity = Guid.Empty;
            bool disabled = false;
            var previousName = previousDirectory != null && Path.GetFileName(Path.GetDirectoryName(previousDirectory)) == ReleaseInfo.LegacyName
                ? ReleaseInfo.LegacyName : name;
            var previous = previousDirectory == null ? null : Path.Combine(previousDirectory,previousName+".json");
            if (File.Exists(previous))
            {
                try
                {
                    var installed = serializer.Deserialize<Dictionary<string,object>>(File.ReadAllText(previous));
                    if (installed != null && installed.TryGetValue("InternalName",out var internalName) && Equals(internalName,previousName))
                    {
                        if (installed.TryGetValue("WorkingPluginId",out var existing)) Guid.TryParse(existing as string,out identity);
                        disabled = installed.TryGetValue("Disabled", out var value) && Equals(value, true);
                    }
                }
                catch (ArgumentException) { } // A damaged manifest can be repaired from the verified package.
                catch (InvalidOperationException) { }
            }
            manifest["WorkingPluginId"]=(identity == Guid.Empty ? Guid.NewGuid() : identity).ToString("D");
            manifest["InstalledFromUrl"]=from;manifest["Disabled"]=disabled;manifest["Testing"]=false;
            File.WriteAllText(path,serializer.Serialize(manifest));
        }
        private bool InstalledFileMatches(string root,string name,string hash)
        {
            var file=Child(root,name);
            if(Matches(file,hash))return true;
            if(name!="tataruhelper.json" || !File.Exists(file))return false;
            try
            {
                var manifest=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(File.ReadAllText(file));
                return manifest != null && Equals(manifest["InternalName"],"tataruhelper") && Equals(manifest["Name"],"塔塔露帮手") && Equals(manifest["AssemblyVersion"],release.version) &&
                    Equals(manifest["ApplicableVersion"],release.ManifestGameVersion) && Equals(manifest["DalamudApiLevel"],15) &&
                    manifest.TryGetValue("WorkingPluginId",out var existing) && Guid.TryParse(existing as string,out var id) && id != Guid.Empty;
            }
            catch(ArgumentException){return false;} catch(InvalidOperationException){return false;} catch(KeyNotFoundException){return false;}
        }
        internal Func<HttpMessageHandler> PackageHandler { get; set; }
        private async Task<string> Fetch(string component, string address, string expected, IProgress<string> progress,
            string fallback = null, string asset = null, Func<bool> canDeferAfterTimeout = null)
        {
            if (!Uri.TryCreate(address, UriKind.Absolute, out var firstUri) || firstUri.Scheme != "https" || firstUri.UserInfo.Length != 0)
                throw new ArgumentException("下载地址必须使用 HTTPS。");
            var candidates = CandidateDownloadUrls(address, fallback, asset);
            if (candidates.Count == 0) throw new ArgumentException("下载地址必须使用 HTTPS。");
            Directory.CreateDirectory(cache);
            var cached = Path.Combine(cache, expected + ".package");
            if (Matches(cached, expected)) return cached;

            using (var http = PackageHandler == null ? new HttpClient() : new HttpClient(PackageHandler()))
            {
                http.DefaultRequestHeaders.UserAgent.ParseAdd("Moniqi-PracticeConsole/1.0");
                await new ComponentDownload(http, progress).Save(component, candidates, cached,
                    part => Matches(part, expected), binary: true, canDeferAfterTimeout: canDeferAfterTimeout).ConfigureAwait(false);
            }
            return cached;
        }
        private static void MoveDirectory(string source,string target)
        {
            // Windows can temporarily hold newly extracted DLLs for scanning.
            for(int attempt=0;;attempt++)
            {
                try { Directory.Move(source,target); return; }
                catch(IOException e) when(attempt<12 && ((e.HResult & 0xffff)==5 || (e.HResult & 0xffff)==32 || (e.HResult & 0xffff)==33)) { Thread.Sleep(250); }
                catch(UnauthorizedAccessException) when(attempt<12) { Thread.Sleep(250); }
            }
        }
        private string ArchiveRollback(string directory, string group)
        {
            var rollback = Path.Combine(cache, "rollback");
            RequireOrdinaryPath(rollback);
            Directory.CreateDirectory(rollback);
            CheckOrdinaryTree(directory);
            var archive = Path.Combine(rollback, group + "-" + Guid.NewGuid().ToString("N") + ".zip");
            var partial = archive + ".part";
            try
            {
                ZipFile.CreateFromDirectory(directory, partial, CompressionLevel.Fastest, false);
                File.Move(partial, archive);
                return archive;
            }
            finally { if (File.Exists(partial)) File.Delete(partial); }
        }

        private void Stage(string destination, Action<string> fill, Func<Action> beforePublish = null)
        {
            // Stage outside the loader's plugin/version discovery directories, on the same volume.
            RequireOrdinaryPath(Path.Combine(profile,"moniqi-install"));
            var work=Directory.CreateDirectory(Path.Combine(profile,"moniqi-install")).FullName;
            TryCleanup(() => PruneStaging(work, "stage-"));
            var staging=Directory.CreateDirectory(Path.Combine(work,"stage-" + Guid.NewGuid().ToString("N"))).FullName;
            string backup=null;
            try
            {
                fill(staging);
                Directory.CreateDirectory(Path.GetDirectoryName(destination));
                if(Directory.Exists(destination))
                {
                    backup=Path.Combine(work,"backup-"+Guid.NewGuid().ToString("N"));
                    MoveDirectory(destination,backup);
                }
                Action undo = null;
                string archive = null;
                var group = BackupGroup(destination);
                try
                {
                    if (backup != null) archive = ArchiveRollback(backup, group);
                    undo = beforePublish?.Invoke();
                    MoveDirectory(staging,destination);
                }
                catch
                {
                    if(backup!=null&&!Directory.Exists(destination))MoveDirectory(backup,destination);
                    undo?.Invoke();
                    if (archive != null) TryCleanup(() => File.Delete(archive));
                    throw;
                }
                if (backup != null)
                {
                    TryCleanup(() => DeleteOrdinaryTree(backup));
                    TryCleanup(() => PruneRollback(Path.GetDirectoryName(archive), group));
                }
            }
            finally {if(Directory.Exists(staging) && Path.GetDirectoryName(staging)==work)TryCleanup(() => DeleteOrdinaryTree(staging));}
        }
    }
}
