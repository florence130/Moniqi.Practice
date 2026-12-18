using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace Moniqi.Desktop
{
    internal sealed class DalamudLaunchSpec
    {
        internal string InjectorPath { get; set; }
        internal string FrameworkDirectory { get; set; }
        internal string ConfigurationPath { get; set; }
        internal string PluginDirectory { get; set; }
        internal string AssetDirectory { get; set; }
        internal string RuntimeDirectory { get; set; }
    }

    internal sealed partial class EnvironmentInstaller
    {
        internal static string ResolveCachePath(string configured, string systemRoot, string appBaseRoot, IEnumerable<string> fixedDrives, string localDataPath)
        {
            if (!string.IsNullOrWhiteSpace(configured))
            {
                if (!Path.IsPathRooted(configured))
                    throw new IOException("请将 MONIQI_CACHE_ROOT 设置为有效的绝对路径。");
                return Path.GetFullPath(configured);
            }
            var drives = (fixedDrives ?? Enumerable.Empty<string>())
                .Where(d => !string.IsNullOrWhiteSpace(d))
                .Select(d => Path.GetPathRoot(Path.GetFullPath(d)))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            bool IsDataVolume(string root) =>
                !string.IsNullOrWhiteSpace(root) &&
                !string.Equals(root, systemRoot, StringComparison.OrdinalIgnoreCase) &&
                drives.Any(d => string.Equals(d, root, StringComparison.OrdinalIgnoreCase));

            string volume = null;
            if (IsDataVolume(@"F:\")) volume = @"F:\";
            else if (IsDataVolume(appBaseRoot)) volume = appBaseRoot;
            else volume = drives.FirstOrDefault(d => !string.Equals(d, systemRoot, StringComparison.OrdinalIgnoreCase));

            if (!string.IsNullOrWhiteSpace(volume))
                return Path.GetFullPath(Path.Combine(volume, "MoniqiCache", Environment.UserName));

            return Path.GetFullPath(Path.Combine(localDataPath, "Cache"));
        }

        internal static string ResolveDefaultCachePath()
        {
            var configured = Environment.GetEnvironmentVariable("MONIQI_CACHE_ROOT");
            var systemRoot = Path.GetPathRoot(Environment.SystemDirectory);
            var appBaseRoot = Path.GetPathRoot(AppDomain.CurrentDomain.BaseDirectory);
            var fixedDrives = new List<string>();
            try
            {
                foreach (var drive in DriveInfo.GetDrives())
                {
                    try
                    {
                        if (drive.DriveType == DriveType.Fixed && drive.IsReady && drive.AvailableFreeSpace >= 512L * 1024 * 1024)
                            fixedDrives.Add(drive.Name);
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return ResolveCachePath(configured, systemRoot, appBaseRoot, fixedDrives, DataPath);
        }

        internal static IReadOnlyList<string> CandidateDownloadUrls(params string[] baseUrls)
        {
            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void AddCandidate(string candidate)
            {
                if (string.IsNullOrWhiteSpace(candidate)) return;
                if (Uri.TryCreate(candidate, UriKind.Absolute, out var u) && u.Scheme == "https" && u.UserInfo.Length == 0 && seen.Add(u.AbsoluteUri))
                    result.Add(u.AbsoluteUri);
            }

            var primaries = (baseUrls ?? Array.Empty<string>()).Where(u => !string.IsNullOrWhiteSpace(u)).Select(u => u.Trim()).ToList();
            foreach (var primary in primaries) AddCandidate(primary);
            foreach (var primary in primaries)
            {
                if (!Uri.TryCreate(primary, UriKind.Absolute, out var uri) || uri.Scheme != "https" || uri.UserInfo.Length != 0)
                    continue;
                if (string.Equals(uri.Host, "raw.githubusercontent.com", StringComparison.OrdinalIgnoreCase))
                {
                    var segments = uri.AbsolutePath.Trim('/').Split(new[] { '/' }, 4);
                    if (segments.Length == 4)
                        AddCandidate("https://fastly.jsdelivr.net/gh/" + segments[0] + "/" + segments[1] + "@" + segments[2] + "/" + segments[3]);
                    AddCandidate("https://ghfast.top/" + uri.AbsoluteUri);
                    AddCandidate("https://gh-proxy.com/" + uri.AbsoluteUri);
                }
                else if (string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase))
                {
                    AddCandidate("https://ghfast.top/" + uri.AbsoluteUri);
                    AddCandidate("https://gh-proxy.com/" + uri.AbsoluteUri);
                }
            }
            return result;
        }

        internal static string RequiredRuntimeVersion(ReleaseInfo selected)
        {
            if (!string.IsNullOrWhiteSpace(selected?.frameworkMetadata))
            {
                try
                {
                    var meta = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(selected.frameworkMetadata);
                    if (meta != null && meta.TryGetValue("RuntimeVersion", out var raw) && raw is string ver &&
                        Regex.IsMatch(ver.Trim(), @"\A\d+\.\d+\.\d+\z"))
                        return ver.Trim();
                }
                catch (ArgumentException) { }
                catch (InvalidOperationException) { }
            }
            return "10.0.1";
        }

        internal static bool PortableRuntimeReady(string profileRoot, string runtimeVersion)
        {
            if (string.IsNullOrWhiteSpace(profileRoot) || string.IsNullOrWhiteSpace(runtimeVersion)) return false;
            var root = Path.Combine(profileRoot, "runtime");
            var versionFile = Path.Combine(root, "version");
            var hashesFile = Path.Combine(root, "hashes-" + runtimeVersion + ".json");
            if (!File.Exists(versionFile) || !File.Exists(hashesFile)) return false;
            if (!string.Equals(File.ReadAllText(versionFile).Trim(), runtimeVersion, StringComparison.OrdinalIgnoreCase)) return false;
            return File.Exists(Path.Combine(root, "host", "fxr", runtimeVersion, "hostfxr.dll")) &&
                File.Exists(Path.Combine(root, "shared", "Microsoft.NETCore.App", runtimeVersion, "coreclr.dll")) &&
                File.Exists(Path.Combine(root, "shared", "Microsoft.NETCore.App", runtimeVersion, "hostpolicy.dll")) &&
                File.Exists(Path.Combine(root, "shared", "Microsoft.WindowsDesktop.App", runtimeVersion, "PresentationFramework.dll"));
        }

        internal static string SystemDesktopRuntime10Root(string minimumVersionText = "10.0.0")
        {
            if (!Version.TryParse(minimumVersionText, out var minimumVersion)) minimumVersion = new Version(10, 0, 0);
            var candidates = new List<string>();
            var envRoot = Environment.GetEnvironmentVariable("DOTNET_ROOT");
            if (!string.IsNullOrWhiteSpace(envRoot)) candidates.Add(envRoot);
            var progW64 = Environment.GetEnvironmentVariable("ProgramW6432");
            if (!string.IsNullOrWhiteSpace(progW64)) candidates.Add(Path.Combine(progW64, "dotnet"));
            candidates.Add(@"C:\Program Files\dotnet");

            foreach (var root in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var desktopDir = Path.Combine(root, "shared", "Microsoft.WindowsDesktop.App");
                    var netcoreDir = Path.Combine(root, "shared", "Microsoft.NETCore.App");
                    var fxrDir = Path.Combine(root, "host", "fxr");
                    if (!Directory.Exists(desktopDir) || !Directory.Exists(netcoreDir) || !Directory.Exists(fxrDir)) continue;
                    var hasDesktop = Directory.GetDirectories(desktopDir)
                        .Select(Path.GetFileName)
                        .Any(name => Version.TryParse(name.Split('-')[0], out var v) && v.Major == 10 && v >= minimumVersion &&
                            File.Exists(Path.Combine(desktopDir, name, "PresentationFramework.dll")) &&
                            File.Exists(Path.Combine(netcoreDir, name, "coreclr.dll")) &&
                            File.Exists(Path.Combine(fxrDir, name, "hostfxr.dll")));
                    if (hasDesktop) return Path.GetFullPath(root);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return null;
        }

        internal static bool DotNetDesktopRuntimeReady(string profileRoot, ReleaseInfo selected)
        {
            var ver = RequiredRuntimeVersion(selected);
            return PortableRuntimeReady(profileRoot, ver) || !string.IsNullOrWhiteSpace(SystemDesktopRuntime10Root(ver));
        }

        private async Task EnsureDotNetRuntime(IProgress<string> progress, bool requirePortable)
        {
            var runtimeVer = RequiredRuntimeVersion(release);
            if (PortableRuntimeReady(profile, runtimeVer)) return;
            if (!requirePortable && !string.IsNullOrWhiteSpace(SystemDesktopRuntime10Root(runtimeVer))) return;

            progress?.Report("正在部署 x64 .NET " + runtimeVer + " 运行时…");
            Directory.CreateDirectory(cache);
            string hashesJson;
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30)))
            using (var http = new HttpClient())
            {
                http.DefaultRequestHeaders.UserAgent.ParseAdd("Moniqi-PracticeConsole/1.0");
                hashesJson = await http.GetStringAsync("https://aonyx.ffxiv.wang/Dalamud/Release/Runtime/Hashes/" + runtimeVer).ConfigureAwait(false);
            }
            var expectedHashes = new JavaScriptSerializer { MaxJsonLength = 524288 }.Deserialize<Dictionary<string, string>>(hashesJson);
            if (expectedHashes == null || expectedHashes.Count < 50)
                throw new InvalidDataException("无法校验 .NET 运行时文件清单。");

            var dotnetZip = Path.Combine(cache, "dotnet-runtime-" + runtimeVer + "-win-x64.zip");
            var desktopZip = Path.Combine(cache, "windowsdesktop-runtime-" + runtimeVer + "-win-x64.zip");
            await DownloadUnpinnedHttpsArchive("https://aonyx.ffxiv.wang/Dalamud/Release/Runtime/DotNet/" + runtimeVer, dotnetZip, progress).ConfigureAwait(false);
            await DownloadUnpinnedHttpsArchive("https://aonyx.ffxiv.wang/Dalamud/Release/Runtime/WindowsDesktop/" + runtimeVer, desktopZip, progress).ConfigureAwait(false);

            var runtimeDest = Path.Combine(profile, "runtime");
            Stage(runtimeDest, temp =>
            {
                ExtractZipSafely(dotnetZip, temp, overwrite: true);
                ExtractZipSafely(desktopZip, temp, overwrite: true);
                // The runtime manifest includes this locally generated marker, not shipped in either archive.
                File.WriteAllText(Path.Combine(temp, "version"), runtimeVer, new UTF8Encoding(false));
                using (var md5 = MD5.Create())
                {
                    foreach (var pair in expectedHashes)
                    {
                        var normalizedKey = pair.Key.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
                        var targetFile = Child(temp, normalizedKey);
                        if (!File.Exists(targetFile))
                            throw new InvalidDataException(".NET 运行时缺少组件文件：" + pair.Key);
                        using (var stream = File.OpenRead(targetFile))
                        {
                            var actual = BitConverter.ToString(md5.ComputeHash(stream)).Replace("-", "");
                            if (!string.Equals(actual, pair.Value, StringComparison.OrdinalIgnoreCase))
                                throw new InvalidDataException(".NET 运行时文件校验失败：" + pair.Key);
                        }
                    }
                }
                File.WriteAllText(Path.Combine(temp, "hashes-" + runtimeVer + ".json"), hashesJson, new UTF8Encoding(false));
            });
        }

        private static async Task DownloadUnpinnedHttpsArchive(string url, string destination, IProgress<string> progress)
        {
            var uri = ReleaseInfo.Https(url);
            if (File.Exists(destination) && new FileInfo(destination).Length > 1024 * 1024)
            {
                try { using (var z = ZipFile.OpenRead(destination)) { if (z.Entries.Count > 10) return; } }
                catch (InvalidDataException) { File.Delete(destination); }
            }
            var part = destination + "." + Guid.NewGuid().ToString("N") + ".part";
            try
            {
                using (var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(8)))
                using (var http = new HttpClient())
                using (var request = new HttpRequestMessage(HttpMethod.Get, uri))
                {
                    request.Headers.UserAgent.ParseAdd("Moniqi-PracticeConsole/1.0");
                    using (var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false))
                    {
                        response.EnsureSuccessStatusCode();
                        if (response.RequestMessage.RequestUri.Scheme != Uri.UriSchemeHttps)
                            throw new IOException("运行时下载重定向未使用 HTTPS。");
                        using (var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using (var output = File.Create(part))
                        {
                            var buffer = new byte[81920]; int n; long total = 0; long shown = 0;
                            while ((n = await input.ReadAsync(buffer, 0, buffer.Length, timeout.Token).ConfigureAwait(false)) > 0)
                            {
                                total += n;
                                if (total > 128 * 1024 * 1024) throw new InvalidDataException("运行时包体积超过安全上限。");
                                await output.WriteAsync(buffer, 0, n, timeout.Token).ConfigureAwait(false);
                                if (total - shown >= 2 * 1048576) { shown = total; progress?.Report("正在下载运行时 · " + (total / 1048576) + " MiB"); }
                            }
                        }
                    }
                }
                if (File.Exists(destination)) File.Replace(part, destination, null);
                else File.Move(part, destination);
            }
            finally { if (File.Exists(part)) File.Delete(part); }
        }

        private static void ExtractZipSafely(string zipPath, string destinationRoot, bool overwrite)
        {
            using (var z = ZipFile.OpenRead(zipPath))
            {
                foreach (var entry in z.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name) && (entry.FullName.EndsWith("/") || entry.FullName.EndsWith("\\")))
                        continue;
                    var normalized = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
                    var target = Child(destinationRoot, normalized);
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    entry.ExtractToFile(target, overwrite);
                }
            }
        }

        internal static void EnsureLauncherConfig(string profileRoot, string gameExecutable)
        {
            if (string.IsNullOrWhiteSpace(profileRoot) || string.IsNullOrWhiteSpace(gameExecutable)) return;
            var fullGame = Path.GetFullPath(gameExecutable);
            var gameDir = Path.GetDirectoryName(fullGame);
            string gameRoot = null;
            if (!string.IsNullOrWhiteSpace(gameDir) && string.Equals(Path.GetFileName(gameDir), "game", StringComparison.OrdinalIgnoreCase))
                gameRoot = Path.GetDirectoryName(gameDir);

            Directory.CreateDirectory(profileRoot);
            var configPath = Path.Combine(profileRoot, "launcherConfigV3.json");
            var serializer = new JavaScriptSerializer { MaxJsonLength = 262144 };
            Dictionary<string, object> config = null;
            if (File.Exists(configPath))
            {
                try { config = serializer.Deserialize<Dictionary<string, object>>(File.ReadAllText(configPath)); }
                catch (ArgumentException) { config = null; }
                catch (InvalidOperationException) { config = null; }
            }
            if (config == null) config = new Dictionary<string, object>(StringComparer.Ordinal);

            bool changed = false;
            void SetIfNeeded(string key, object value, bool force = false)
            {
                if (!config.TryGetValue(key, out var existing) || existing == null || (existing is string s && string.IsNullOrWhiteSpace(s)) || force)
                {
                    if (!Equals(existing, value))
                    {
                        config[key] = value;
                        changed = true;
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(gameRoot))
                SetIfNeeded("GamePath", gameRoot, force: true);
            SetIfNeeded("InGameAddonEnabled", true, force: true);
            SetIfNeeded("InGameAddonLoadMethod", "EntryPoint");
            SetIfNeeded("LauncherLanguage", "SimplifiedChinese");
            SetIfNeeded("PatchPath", Path.GetFullPath(Path.Combine(profileRoot, "patches")));

            if (!changed && File.Exists(configPath)) return;
            var temp = configPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, serializer.Serialize(config), new UTF8Encoding(false));
                if (File.Exists(configPath)) File.Replace(temp, configPath, null);
                else File.Move(temp, configPath);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        private sealed class AssetMetaResponse
        {
            public int Version { get; set; }
            public List<AssetMetaEntry> Assets { get; set; }
        }

        private sealed class AssetMetaEntry
        {
            public string Url { get; set; }
            public string FileName { get; set; }
            public string Hash { get; set; }
        }

        private static readonly string[] CtanFontMirrors =
        {
            "https://mirrors.ustc.edu.cn/CTAN/fonts/notocjksc/NotoSansCJKsc-Medium.otf",
            "https://mirrors.tuna.tsinghua.edu.cn/CTAN/fonts/notocjksc/NotoSansCJKsc-Medium.otf",
            "https://mirrors.aliyun.com/CTAN/fonts/notocjksc/NotoSansCJKsc-Medium.otf",
            "https://mirror.iscas.ac.cn/CTAN/fonts/notocjksc/NotoSansCJKsc-Medium.otf"
        };

        private static bool AssetsReady(string assetsRoot, out string activeAssetDir)
        {
            activeAssetDir = null;
            var verFile = Path.Combine(assetsRoot, "asset.ver");
            if (!File.Exists(verFile)) return false;
            var devDir = Path.Combine(assetsRoot, "dev");
            var verText = File.ReadAllText(verFile).Trim();
            var verDir = string.IsNullOrWhiteSpace(verText) ? null : Path.Combine(assetsRoot, verText);
            foreach (var candidate in new[] { devDir, verDir })
            {
                if (!string.IsNullOrWhiteSpace(candidate) &&
                    File.Exists(Path.Combine(candidate, "UIRes", "serveropcode.json")) &&
                    File.Exists(Path.Combine(candidate, "UIRes", "NotoSansCJKsc-Medium.otf")))
                {
                    activeAssetDir = Path.GetFullPath(candidate);
                    return true;
                }
            }
            return false;
        }

        private async Task<string> EnsureDalamudAssets(IProgress<string> progress)
        {
            var assetsRoot = Path.Combine(profile, "dalamudAssets");
            if (AssetsReady(assetsRoot, out var existingDir)) return existingDir;

            progress?.Report("正在同步卫月界面字体与资源…");
            string metaJson;
            using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(25) })
            {
                http.DefaultRequestHeaders.UserAgent.ParseAdd("Moniqi-PracticeConsole/1.0");
                metaJson = await http.GetStringAsync("https://aonyx.ffxiv.wang/Dalamud/Asset/Meta").ConfigureAwait(false);
            }
            var meta = new JavaScriptSerializer { MaxJsonLength = 262144 }.Deserialize<AssetMetaResponse>(metaJson);
            if (meta == null || meta.Version <= 0 || meta.Assets == null || meta.Assets.Count == 0)
                throw new InvalidDataException("无法解析卫月资源清单。");

            var versionDir = Path.Combine(assetsRoot, meta.Version.ToString());
            var devDir = Path.Combine(assetsRoot, "dev");
            Directory.CreateDirectory(versionDir);
            Directory.CreateDirectory(devDir);

            using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(3) })
            {
                http.DefaultRequestHeaders.UserAgent.ParseAdd("Moniqi-PracticeConsole/1.0");
                foreach (var item in meta.Assets)
                {
                    if (string.IsNullOrWhiteSpace(item?.FileName) || string.IsNullOrWhiteSpace(item.Url)) continue;
                    var relPath = item.FileName.Replace('/', Path.DirectorySeparatorChar);
                    var verTarget = Child(versionDir, relPath);
                    var devTarget = Child(devDir, relPath);
                    if (!Sha1Matches(verTarget, item.Hash))
                    {
                        var urls = item.FileName.EndsWith("NotoSansCJKsc-Medium.otf", StringComparison.OrdinalIgnoreCase)
                            ? new[] { item.Url }.Concat(CtanFontMirrors).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
                            : new[] { item.Url };
                        await DownloadAssetWithSha1(http, urls, verTarget, item.Hash).ConfigureAwait(false);
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(devTarget));
                    if (!Sha1Matches(devTarget, item.Hash))
                        File.Copy(verTarget, devTarget, overwrite: true);
                }
            }
            File.WriteAllText(Path.Combine(assetsRoot, "asset.ver"), meta.Version.ToString(), new UTF8Encoding(false));
            return Path.GetFullPath(devDir);
        }

        private static bool Sha1Matches(string file, string expectedSha1)
        {
            if (!File.Exists(file)) return false;
            if (string.IsNullOrWhiteSpace(expectedSha1)) return true;
            using (var stream = File.OpenRead(file))
            using (var sha1 = SHA1.Create())
                return string.Equals(BitConverter.ToString(sha1.ComputeHash(stream)).Replace("-", ""), expectedSha1.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        private static async Task DownloadAssetWithSha1(HttpClient http, IReadOnlyList<string> urls, string target, string expectedSha1)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            Exception last = null;
            for (int i = 0; i < urls.Count; i++)
            {
                var uri = ReleaseInfo.Https(urls[i]);
                var part = target + "." + Guid.NewGuid().ToString("N") + ".part";
                try
                {
                    using (var resp = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
                    {
                        resp.EnsureSuccessStatusCode();
                        if (resp.RequestMessage.RequestUri.Scheme != Uri.UriSchemeHttps)
                            throw new IOException("资源下载重定向未使用 HTTPS。");
                        using (var input = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using (var output = File.Create(part))
                            await input.CopyToAsync(output).ConfigureAwait(false);
                    }
                    if (!Sha1Matches(part, expectedSha1))
                        throw new InvalidDataException("卫月资源校验失败：" + Path.GetFileName(target));
                    if (File.Exists(target)) File.Replace(part, target, null);
                    else File.Move(part, target);
                    return;
                }
                catch (Exception ex) when (i + 1 < urls.Count && (ex is HttpRequestException || ex is OperationCanceledException || ex is IOException || ex is InvalidDataException))
                {
                    last = ex;
                }
                finally { if (File.Exists(part)) File.Delete(part); }
            }
            throw last ?? new IOException("下载卫月资源失败：" + Path.GetFileName(target));
        }

        internal async Task<DalamudLaunchSpec> PrepareLocalWorldDalamud(string game, string updateSource, string zipOverride, IProgress<string> progress)
        {
            await PreparePracticeLogin(game, updateSource, zipOverride, progress).ConfigureAwait(false);
            var prepared = ReadInstalledRelease(profile) ?? release;
            var installer = new EnvironmentInstaller(profile, cache, bundle, prepared);
            await installer.EnsureDotNetRuntime(progress, requirePortable: true).ConfigureAwait(false);
            var assetDir = await installer.EnsureDalamudAssets(progress).ConfigureAwait(false);
            var frameworkDir = Path.GetFullPath(FrameworkFolder(profile, prepared));
            DalamudRepository.Configure(profile, prepared.version, prepared.Repository, true);
            return new DalamudLaunchSpec
            {
                InjectorPath = Path.Combine(frameworkDir, "Dalamud.Injector.exe"),
                FrameworkDirectory = frameworkDir,
                ConfigurationPath = Path.GetFullPath(Path.Combine(profile, "dalamudConfig.json")),
                PluginDirectory = Path.GetFullPath(Path.Combine(profile, "installedPlugins")),
                AssetDirectory = assetDir,
                RuntimeDirectory = Path.GetFullPath(Path.Combine(profile, "runtime"))
            };
        }

        internal bool IsLiveConsoleBundle
        {
            get
            {
                try
                {
                    var currentDir = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    var targetDir = Path.GetFullPath(bundle).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    return string.Equals(currentDir, targetDir, StringComparison.OrdinalIgnoreCase);
                }
                catch (Exception) { return false; }
            }
        }

        internal static string CurrentConsoleExecutablePath()
        {
            var location = Assembly.GetExecutingAssembly().Location;
            return string.IsNullOrWhiteSpace(location)
                ? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "MoniqiConsole.exe")
                : location;
        }

        internal static bool ConsoleUpdateAvailable(string executablePath, ReleaseInfo selected)
        {
            if (selected == null || string.IsNullOrWhiteSpace(selected.consoleHash) || string.IsNullOrWhiteSpace(selected.consoleZipHash))
                return false;
            if (string.IsNullOrWhiteSpace(selected.consoleZipUrl) && string.IsNullOrWhiteSpace(selected.FeedConsoleZipUrl))
                return false;
            if (string.IsNullOrWhiteSpace(executablePath) || !File.Exists(executablePath))
                return false;
            return !Matches(executablePath, selected.consoleHash);
        }

        internal static void CleanupReplacedConsoleFiles(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory)) return;
            try
            {
                foreach (var bak in Directory.GetFiles(directory, "*.old.bak"))
                {
                    try { File.Delete(bak); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        internal async Task ApplyConsoleUpdateToDirectory(string targetDirectory, ReleaseInfo selected, string localFeedRoot, IProgress<string> progress)
        {
            if (selected == null || string.IsNullOrWhiteSpace(selected.consoleHash) || string.IsNullOrWhiteSpace(selected.consoleZipHash))
                return;
            progress?.Report("正在下载新版塔塔露帮手控制台…");
            string zipPath = null;
            if (!string.IsNullOrWhiteSpace(localFeedRoot))
            {
                var localCandidate = Path.Combine(localFeedRoot, "packages", selected.consoleZipHash.ToLowerInvariant(), "Moniqi-Practice-Windows.zip");
                if (Matches(localCandidate, selected.consoleZipHash))
                    zipPath = localCandidate;
            }
            if (zipPath == null)
            {
                var primary = !string.IsNullOrWhiteSpace(selected.consoleZipUrl) ? selected.consoleZipUrl : selected.FeedConsoleZipUrl;
                var fallback = !string.IsNullOrWhiteSpace(selected.consoleZipUrl) ? selected.FeedConsoleZipUrl : null;
                if (string.IsNullOrWhiteSpace(primary))
                    throw new IOException("更新清单未提供控制台发布包下载地址。");
                zipPath = await Fetch(primary, selected.consoleZipHash, progress, fallback).ConfigureAwait(false);
            }

            Directory.CreateDirectory(cache);
            var stageRoot = Path.Combine(cache, "console-stage-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stageRoot);
            var movedBackups = new List<KeyValuePair<string, string>>();
            try
            {
                ExtractZipSafely(zipPath, stageRoot, overwrite: true);
                var stagedExe = Path.Combine(stageRoot, "MoniqiConsole.exe");
                if (!Matches(stagedExe, selected.consoleHash))
                    throw new InvalidDataException("新版控制台主程序校验失败。");

                Directory.CreateDirectory(targetDirectory);
                CleanupReplacedConsoleFiles(targetDirectory);
                var stamp = DateTime.UtcNow.Ticks.ToString();
                foreach (var file in Directory.GetFiles(stageRoot))
                {
                    var name = Path.GetFileName(file);
                    var dest = Child(targetDirectory, name);
                    if (File.Exists(dest))
                    {
                        var bak = dest + "." + stamp + ".old.bak";
                        if (File.Exists(bak)) File.Delete(bak);
                        File.Move(dest, bak);
                        movedBackups.Add(new KeyValuePair<string, string>(dest, bak));
                    }
                    File.Copy(file, dest, overwrite: true);
                }
                CleanupReplacedConsoleFiles(targetDirectory);
            }
            catch
            {
                foreach (var pair in movedBackups)
                {
                    try
                    {
                        if (!File.Exists(pair.Key) && File.Exists(pair.Value))
                            File.Move(pair.Value, pair.Key);
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                throw;
            }
            finally
            {
                if (Directory.Exists(stageRoot))
                {
                    try { Directory.Delete(stageRoot, true); }
                    catch (IOException) { }
                }
            }
        }

        internal static string DetectGameExecutable()
        {
            try
            {
                using (var process = Process.GetProcessesByName("ffxiv_dx11").FirstOrDefault())
                {
                    var live = process?.MainModule?.FileName;
                    if (!string.IsNullOrWhiteSpace(live) && File.Exists(live)) return live;
                }
            }
            catch (System.ComponentModel.Win32Exception) { }
            catch (InvalidOperationException) { }

            var launcherConfigs = new[]
            {
                Path.Combine(DefaultProfile, "launcherConfigV3.json"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "XIVLauncherCN", "launcherConfigV3.json")
            };
            var serializer = new JavaScriptSerializer();
            foreach (var cfgPath in launcherConfigs)
            {
                if (!File.Exists(cfgPath)) continue;
                try
                {
                    var cfg = serializer.Deserialize<Dictionary<string, object>>(File.ReadAllText(cfgPath));
                    if (cfg != null && cfg.TryGetValue("GamePath", out var gp) && gp is string root && !string.IsNullOrWhiteSpace(root))
                    {
                        var exe = Path.Combine(root, "game", "ffxiv_dx11.exe");
                        if (File.Exists(exe)) return Path.GetFullPath(exe);
                    }
                }
                catch (Exception) { }
            }

            foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
            {
                foreach (var subKeyPath in new[]
                {
                    @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall",
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"
                })
                {
                    try
                    {
                        using (var uninstall = hive.OpenSubKey(subKeyPath))
                        {
                            if (uninstall == null) continue;
                            foreach (var subName in uninstall.GetSubKeyNames())
                            {
                                using (var appKey = uninstall.OpenSubKey(subName))
                                {
                                    var loc = appKey?.GetValue("InstallLocation") as string;
                                    if (string.IsNullOrWhiteSpace(loc)) continue;
                                    foreach (var candidate in new[]
                                    {
                                        Path.Combine(loc, "game", "ffxiv_dx11.exe"),
                                        Path.Combine(loc, "ffxiv_dx11.exe")
                                    })
                                    {
                                        if (File.Exists(candidate) && File.Exists(Path.Combine(Path.GetDirectoryName(candidate), "ffxivgame.ver")))
                                            return Path.GetFullPath(candidate);
                                    }
                                }
                            }
                        }
                    }
                    catch (Exception) { }
                }
            }

            var relativeFolders = new[]
            {
                @"WeGameApps\rail_apps\ffxiv(2000340)\game\ffxiv_dx11.exe",
                @"Program Files (x86)\SNDA\FFXIV\game\ffxiv_dx11.exe",
                @"SNDA\FFXIV\game\ffxiv_dx11.exe",
                @"FFXIV\game\ffxiv_dx11.exe",
                @"ffxivsd\ff14_sd\game\ffxiv_dx11.exe",
                @"Games\FFXIV\game\ffxiv_dx11.exe"
            };
            try
            {
                foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
                {
                    foreach (var rel in relativeFolders)
                    {
                        var candidate = Path.Combine(drive.Name, rel);
                        if (File.Exists(candidate) && File.Exists(Path.Combine(Path.GetDirectoryName(candidate), "ffxivgame.ver")))
                            return Path.GetFullPath(candidate);
                    }
                }
            }
            catch (Exception) { }
            return "";
        }
    }
}
