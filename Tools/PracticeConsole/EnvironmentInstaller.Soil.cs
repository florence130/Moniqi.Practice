using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Xml.Linq;
using AnoMech.Cn;

namespace Moniqi.Desktop
{
    internal sealed partial class EnvironmentInstaller
    {
        private const string SoilLauncherVersion = "3.1.1";
        private const string SoilDistribution = "https://dalamud-dis.atmoomen.top/";
        private const string SoilLauncherDistribution = "https://xl-dis.atmoomen.top/";
        private const string SoilFullHash = "AA48D28F2EADF47E6942A3621BC075449D7AFEEBA63B1D1E86BB366A0C55B6C3";
        private const string SoilPortableHash = "A2A1815C67729918392DD1AEF7E6A4C889492F2CB64E7CD35AE864693EAB5C40";
        private static CnClientRelease.SoilBuild Soil => CnClientRelease.Current.Soil
            ?? throw new InvalidDataException("此版本尚未适配橙月，请更新塔塔露帮手。");

        private static string NativeSoilProfile =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "XIVLauncherCN");
        private static string ManagedSoilProfile => Path.Combine(DataPath, "PracticeClient-Soil");
        internal bool UsesNativeSoilProfile => IsSoil && string.Equals(profile, NativeSoilProfile, StringComparison.OrdinalIgnoreCase);

        // Both launchers can use XIVLauncherCN. A V3 config or installedPlugins alone
        // is not evidence of Soil. Probe without creating a profile or copying plugins.
        internal static string SelectSoilProfile(string local, string fallback)
        {
            try
            {
                var config = Path.Combine(local, "launcherConfig.json");
                if (!File.Exists(config))
                    return !File.Exists(Path.Combine(local, "launcherConfigV3.json")) &&
                        File.Exists(Path.Combine(local, "dalamudConfig.json")) &&
                        CnClientRelease.Current.SoilBuilds.Any(build =>
                            Matches(Path.Combine(local, "addon", "Hooks", build.Release, "Dalamud.dll"), build.DalamudSha256))
                        ? local : fallback;
                bool soil = false;
                DalamudRepository.Edit(config, false, root => {
                    soil = (string)root.Element("SchemaVersion") == "4" &&
                        (string)root.Element("SchemaVersion")?.Attribute("type") == "number" &&
                        (string)root.Element("Game")?.Attribute("type") == "object" &&
                        (string)root.Element("Dalamud")?.Attribute("type") == "object";
                    return false;
                });
                return soil ? local : fallback;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
                ex is System.Xml.XmlException || ex is InvalidDataException) { return fallback; }
        }

        // Keep helper downloads and the portable runtime out of the user's normal launcher.
        private static string SoilSupportRoot(string root) =>
            string.Equals(root, NativeSoilProfile, StringComparison.OrdinalIgnoreCase) ? ManagedSoilProfile : root;

        private static string InstalledSoilLauncher => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "XIVLauncherCN", "current", "XIVLauncherCN.exe");

        private static bool FindSoilLauncher(string root, out string path)
        {
            var support = SoilSupportRoot(root);
            path = InstalledSoilLauncher;
            if (support != root && SoilLauncherReady(path)) return true;
            path = Path.Combine(support, "moniqi-launcher", "soil", SoilLauncherVersion, "current", "XIVLauncherCN.exe");
            return SoilLauncherReady(path);
        }
        // The launcher chooses its Hooks directory from RELEASE. The plugin's build
        // target and the directory that the launcher will use need not be identical.
        private sealed class SoilTarget
        {
            internal readonly string Release;
            internal readonly CnClientRelease.SoilBuild Build;
            internal SoilTarget(string release, CnClientRelease.SoilBuild build)
            {
                Release = release;
                Build = build;
            }
            internal string DirectoryFor(string root) => Path.Combine(root, "addon", "Hooks", Release);
            internal bool Ready(string root) => FrameworkFilesReady(root, Build.HashListSha256, Build.DalamudSha256, Build.FfcsSha256);
        }

        // Never infer that an older plugin also supports a newer host.
        private static bool SupportsSoil(ReleaseInfo selected) => selected != null && !selected.IsLegacy && selected.IsSoilPackage &&
            selected.soilRelease == Soil.Release &&
            string.Equals(selected.gameHash, CnClientRelease.Current.ExecutableSha256, StringComparison.OrdinalIgnoreCase);

        private static bool SoilLauncherReady(string path)
        {
            var current = Path.GetDirectoryName(path);
            return (string.Equals(path, InstalledSoilLauncher, StringComparison.OrdinalIgnoreCase) ||
                File.Exists(Path.Combine(Path.GetDirectoryName(current), ".portable"))) &&
                Matches(Path.Combine(Path.GetDirectoryName(current), "Update.exe"), "865A3BC1610659E0F2DA4C5EC47B9603F6FC0B3FFFD42165A5FA2C6FB35F442B") &&
                Matches(Path.Combine(current, "sq.version"), "34B35916FAE40A23B038046341A2B61FD256E56B27B7F561DD177B3622832BA5") &&
                Matches(Path.Combine(current, "XIVLauncherCN.deps.json"), "35B7748EE0EBCA83A2BB22A345A74AFAAD03C08CD3A8C392ABBFE1B53537458F") &&
                Matches(Path.Combine(current, "XIVLauncherCN.runtimeconfig.json"), "42BDF3FF1BC458718481097CB192E129BABE98117BFDCB7DA9CE75BB0AF4FBB8") &&
                Matches(path, "9EC55748F0536B2115276F0D9AFB7FE0809434C263CB00FDB1F83F5D8106196D") &&
                Matches(Path.ChangeExtension(path, "dll"), "FE7F7217E2B86322C0896C07F88CB66413F88CE474F3D79A496A3DDAC6F4F6B6") &&
                Matches(Path.Combine(current, "XIVLauncher.Accounts.dll"), "7E36D2EABAAAD1166ADE262A8635244367EA56D2765800BA66CAC27343C7B0A5") &&
                Matches(Path.Combine(current, "XIVLauncher.Application.dll"), "CDED5981D9534F2E02CA3944DF6B4C34DB162F8076F95CF432BF34F5D6387C0F") &&
                Matches(Path.Combine(current, "XIVLauncher.Core.dll"), "9FF348BA0492D9424265A9BB9E583C8F367F3DB752BFAE78B4041F70D564064A") &&
                Matches(Path.Combine(current, "XIVLauncher.Dalamud.dll"), "E23123190B5603DA800B98DE549B53E29410FF7035C17F76300BC65B5ECE9026") &&
                Matches(Path.Combine(current, "XIVLauncher.Game.dll"), "8E656DCFACBD8B1919D400E11B26E393011BEB6ADDFE90375EA231A3CFB529EE") &&
                Matches(Path.Combine(current, "XIVLauncher.GamePatch.dll"), "8487893202B6E34EBA5C95B4A408265162E0A223A10072DBCE7928373DA5E8A6") &&
                Matches(Path.Combine(current, "XIVLauncher.Login.dll"), "1F73C62B75238B9BD902C48933488EFE666AFB5694209A5789782A64AAEB43B2") &&
                Matches(Path.Combine(current, "XIVLauncher.Settings.dll"), "E0C40B2B31889315DE448F027C6D529F448D83EEB3D0CF9FA630856BD5EA9B52");
        }

        private async Task<(string archive, bool full)> ResolveSoilLauncher(IProgress<string> progress)
        {
            const string fileName = "XIVLauncherCN-win-Portable.zip";
            foreach (var file in new[] { Path.Combine(bundle, fileName), Path.Combine(cache, SoilPortableHash + ".package") })
                if (Matches(file, SoilPortableHash)) return (file, false);
            try
            {
                return (await Fetch("橙月启动器（官方）", SoilLauncherDistribution + "XIVLauncherCN-" +
                    SoilLauncherVersion + "-full.nupkg", SoilFullHash, progress).ConfigureAwait(false), true);
            }
            catch (ComponentDownload.RouteFailure primary)
            {
                progress.Report("橙月启动器官方线路不可用，正在切换至 GitHub 和备用线路…");
                try
                {
                    return (await Fetch("橙月启动器（备用）", "https://github.com/AtmoOmen/FFXIVQuickLauncher/releases/download/" +
                        SoilLauncherVersion + "/" + fileName, SoilPortableHash, progress,
                        "https://api.github.com/repos/AtmoOmen/FFXIVQuickLauncher/releases/assets/896947857").ConfigureAwait(false), false);
                }
                catch (ComponentDownload.RouteFailure fallback) { throw new IOException(primary.Message + " " + fallback.Message, fallback); }
            }
        }

        private async Task EnsureSoilComponents(IProgress<string> progress, SoilTarget target)
        {
            if (!SupportsSoil(release))
                throw new InvalidDataException("此练习包与橙月版本不匹配，请更新塔塔露帮手完整包。");
            target = target ?? await CheckSoilDistribution(progress).ConfigureAwait(false);
            progress.Report("正在检查橙月卫月 " + target.Release + "…");
            var framework = target.DirectoryFor(profile);
            if (!target.Ready(framework))
            {
                var build = target.Build;
                var archive = await Fetch("橙月卫月 " + target.Release, SoilDistribution + target.Release + "/latest.7z", build.ArchiveSha256, progress,
                    "https://github.com/Dalamud-DailyRoutines/Dalamud/releases/download/" + build.Release + "/latest.7z",
                    build.ArchiveAssetId > 0 ? "https://api.github.com/repos/Dalamud-DailyRoutines/Dalamud/releases/assets/" + build.ArchiveAssetId : null).ConfigureAwait(false);
                progress.Report("正在解压并校验橙月卫月 " + target.Release + "…");
                Stage(framework, temp => {
                    ExtractVerifiedArchive(archive, temp);
                    if (!target.Ready(temp)) throw new IOException("橙月卫月组件校验失败。");
                });
            }
            var support = RuntimeProfile == profile ? this : new EnvironmentInstaller(RuntimeProfile, cache, bundle, release, channel);
            await support.EnsureDotNetRuntime(progress, requirePortable: false).ConfigureAwait(false);
            if (FindSoilLauncher(profile, out var launcher)) return;
            var (package, full) = await ResolveSoilLauncher(progress).ConfigureAwait(false);
            progress.Report("正在解压并校验橙月启动器…");
            support.Stage(Path.GetDirectoryName(Path.GetDirectoryName(launcher)), temp => {
                if (full) ExtractLauncherFullPackage(package, temp);
                else ExtractZipSafely(package, temp, overwrite: false);
                if (!SoilLauncherReady(Path.Combine(temp, "current", "XIVLauncherCN.exe")))
                    throw new IOException("橙月启动器校验失败。");
            });
        }

        private sealed class SoilFeed { public List<SoilAsset> Assets { get; set; } }
        private sealed class SoilAsset
        {
            public string Type { get; set; }
            public string Version { get; set; }
            public string SHA256 { get; set; }
        }

        private static string SoilReleaseName(string text)
        {
            var name = text?.Trim() ?? "";
            if (!Regex.IsMatch(name, @"\A[0-9]{2}(-[0-9]{2}){3}\z"))
                throw new InvalidDataException("橙月官方返回的卫月发行号无效。请稍后重试。");
            return name;
        }

        // The launcher updates itself before login and can lose --roamingPath on restart.
        // Check it separately from the versioned framework files.
        private static SoilTarget ValidateSoilDistribution(string releaseText, byte[] fileList, string launcherFeed)
        {
            var name = SoilReleaseName(releaseText);
            var feed = new JavaScriptSerializer { MaxJsonLength = 1048576 }.Deserialize<SoilFeed>(launcherFeed);
            var full = feed?.Assets?.Where(x => x?.Type == "Full").ToList();
            var expected = Version.Parse(SoilLauncherVersion);
            if (full == null || !full.Any(x => x.Version == SoilLauncherVersion) ||
                full.Any(x => !Version.TryParse(x.Version, out var v) || v > expected ||
                    (v == expected && !string.Equals(x.SHA256, SoilFullHash, StringComparison.OrdinalIgnoreCase))))
                throw new InvalidDataException("橙月启动器与已验证的 " + SoilLauncherVersion + " 不符。请在消息中心检查新版帮手，暂无适配时可用「蓝月登录」。");
            string digest;
            using (var hash = SHA256.Create())
                digest = BitConverter.ToString(hash.ComputeHash(fileList)).Replace("-", "");
            var builds = CnClientRelease.Current.SoilBuilds;
            var known = builds.FirstOrDefault(b => b.Release == name);
            if (known != null && !string.Equals(known.HashListSha256, digest, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("橙月卫月 " + name + " 的官方文件清单与已验证的版本不一致。已保留本机文件，请稍后重试。");
            // A new label can reuse an identical distribution. Downloads, extracted
            // files and the two loaded DLLs still have to match the same pinned build.
            var match = known ?? builds.FirstOrDefault(b => string.Equals(b.HashListSha256, digest, StringComparison.OrdinalIgnoreCase));
            if (match == null)
                throw new InvalidDataException("官方橙月卫月 " + name + " 的文件尚未通过帮手适配验证。请在消息中心检查新版帮手。若已是最新版，请暂用「蓝月登录」等待适配。无需重装卫月。");
            return new SoilTarget(name, match);
        }

        private static async Task<SoilTarget> CheckSoilDistribution(IProgress<string> progress, CancellationToken cancellation = default)
        {
            progress?.Report("正在核对橙月官方启动器和卫月版本…");
            try
            {
                using (var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
                    { Timeout = TimeSpan.FromSeconds(12), MaxResponseContentBufferSize = 1048576 })
                using (cancellation.Register(http.CancelPendingRequests))
                {
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("Moniqi-PracticeConsole/1.0");
                    cancellation.ThrowIfCancellationRequested();
                    var name = SoilReleaseName(await http.GetStringAsync(SoilDistribution + "RELEASE").ConfigureAwait(false));
                    cancellation.ThrowIfCancellationRequested();
                    var fileList = http.GetByteArrayAsync(SoilDistribution + name + "/hashes.json");
                    var launcherFeed = http.GetStringAsync(SoilLauncherDistribution + "releases.win.json");
                    await Task.WhenAll(fileList, launcherFeed).ConfigureAwait(false);
                    cancellation.ThrowIfCancellationRequested();
                    return ValidateSoilDistribution(name, await fileList, await launcherFeed);
                }
            }
            catch (Exception ex) when (!cancellation.IsCancellationRequested && (ex is HttpRequestException ||
                ex is OperationCanceledException || ex is ArgumentException || ex is InvalidOperationException))
            {
                throw new IOException("无法核对橙月官方版本。请检查网络后重试，或选择「蓝月登录」。", ex);
            }
        }

        private static bool IsWeGame(string root)
        {
            var marker = Path.Combine(root, "rail_files", "rail_game_identify.json");
            if (!File.Exists(marker)) return false;
            var info = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(marker));
            if (info == null || !info.TryGetValue("game_id", out var id) || !Equals(id, 2000340) ||
                !File.Exists(Path.Combine(root, "sdo", "sdologin", "sdologin.exe")))
                throw new InvalidDataException("所选 WeGame 目录缺少有效的国服游戏标识或 sdologin.exe，请先验证游戏文件。");
            return true;
        }

        private static void EnsureSoilConfig(string root, string game) => ConfigureSoil(root, game, true);

        private static bool ConfigureSoil(string root, string game, bool write)
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(game));
            if (!string.Equals(Path.GetFileName(directory), "game", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("请选择国服 game 文件夹里的 ffxiv_dx11.exe。");
            var gameRoot = Path.GetDirectoryName(directory);
            var pathKey = IsWeGame(gameRoot) ? "WeGamePath" : "GamePath";
            if (write) Directory.CreateDirectory(root);
            var config = Path.Combine(root, "launcherConfig.json");
            var existing = File.Exists(config);
            return DalamudRepository.Edit(config, write, document => {
                bool changed = false;
                XElement Section(string name)
                {
                    var section = document.Element(name);
                    if (section == null)
                    {
                        section = new XElement(name, new XAttribute("type", "object"));
                        document.Add(section);
                        changed = true;
                    }
                    if ((string)section.Attribute("type") != "object") throw new InvalidDataException("橙月启动器配置无效，请检查 launcherConfig.json。");
                    return section;
                }
                void Set(XElement parent, string name, string type, string value)
                {
                    var old = parent.Element(name);
                    if ((string)old?.Attribute("type") == type && (string)old == value) return;
                    var item = new XElement(name, new XAttribute("type", type), value);
                    if (old == null) parent.Add(item);
                    else old.ReplaceWith(item);
                    changed = true;
                }
                if (existing && ((string)document.Element("SchemaVersion") != "4" ||
                    (string)document.Element("SchemaVersion")?.Attribute("type") != "number"))
                    throw new InvalidDataException("橙月启动器配置版本不匹配，已保留原文件。请更新塔塔露帮手。");
                Set(document, "SchemaVersion", "number", "4");
                var gameSettings = Section("Game");
                Set(gameSettings, pathKey, "string", gameRoot);
                if (string.IsNullOrWhiteSpace((string)gameSettings.Element("PatchPath")))
                    Set(gameSettings, "PatchPath", "string", Path.GetFullPath(Path.Combine(root, "patches")));
                Set(Section("Dalamud"), "Enabled", "boolean", "true");
                return changed;
            });
        }

        private static ProcessStartInfo SoilStartInfo(string root, ReleaseInfo selected, string game)
        {
            if (!SupportsSoil(selected)) throw new InvalidDataException("此练习包尚未适配橙月。");
            if (!FindSoilLauncher(root, out var launcher)) throw new IOException("橙月启动器已变化，请重新检查更新。");
            EnsureSoilConfig(root, game);
            DalamudRepository.Configure(root, selected, true);
            var start = new ProcessStartInfo(launcher) {
                UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(launcher),
                Arguments = "--roamingPath \"" + Path.GetFullPath(root) + "\""
            };
            start.EnvironmentVariables.Remove("XL_NOAUTOUPDATE");
            start.EnvironmentVariables.Remove("DALAMUD_RUNTIME");
            var version = RequiredRuntimeVersion(selected);
            var support = SoilSupportRoot(root);
            var runtime = PortableRuntimeReady(support, version) ? Path.GetFullPath(Path.Combine(support, "runtime")) : SystemDesktopRuntime10Root(version);
            if (string.IsNullOrEmpty(runtime)) throw new IOException("橙月缺少 x64 .NET 10 桌面运行时。");
            start.EnvironmentVariables["DOTNET_ROOT"] = start.EnvironmentVariables["DOTNET_ROOT_X64"] = runtime;
            return start;
        }
    }
}
