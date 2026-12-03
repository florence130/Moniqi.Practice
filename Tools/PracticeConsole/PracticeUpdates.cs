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
        public sealed class AppearancePackage
        {
            public string version { get; set; }
            public string sha256 { get; set; }
        }
        public Dictionary<string, AppearancePackage> appearance { get; set; }
        internal Dictionary<string, AppearancePackage> AppearanceComponents() => appearance ?? LegacyAppearance;
        private static readonly Dictionary<string, AppearancePackage> LegacyAppearance = new Dictionary<string, AppearancePackage>
        {
            { "Penumbra", new AppearancePackage { version = "1.7.2.4", sha256 = "C1C9061213BF14D18DC9C22DA03ECFC64364F7443951ACA3067FFDFE8109CBCC" } },
            { "Glamourer", new AppearancePackage { version = "1.7.1.6", sha256 = "6B32A97DDD46CD189C2E10D9ABACBC00C8E622A0BBCA4A3B2E6A222D209ED3C7" } }
        };
        public long revision { get; set; }
        public string gameVersion { get; set; }
        public string gameHash { get; set; }
        public string pluginGameVersion { get; set; }
        internal string ManifestGameVersion => pluginGameVersion ?? gameVersion;
        internal bool AcceptsGame(string label, string imageHash) =>
            (gameVersion == label || ManifestGameVersion == "any") &&
            string.Equals(gameHash, imageHash, StringComparison.OrdinalIgnoreCase);
        public string keepaliveReferenceHash { get; set; }
        internal string PracticeAvailability => keepaliveReferenceHash != null && !string.Equals(keepaliveReferenceHash, gameHash, StringComparison.OrdinalIgnoreCase)
            ? " Moniqi 尚未适配此客户端，练习暂不可用。" : "";
        public string frameworkGameVersion { get; set; }
        public string frameworkVersion { get; set; }
        public string frameworkArchive { get; set; }
        public string frameworkHashList { get; set; }
        public string frameworkDll { get; set; }
        public string structsDll { get; set; }
        public string frameworkMetadata { get; set; }
        public string updateBaseUrl { get; set; }
        public string pluginRepository { get; set; }
        internal string Repository => string.IsNullOrWhiteSpace(pluginRepository) ? DalamudRepository.PublisherIndex : pluginRepository;
        static readonly string[] PackageFiles = { "Moniqi.Practice.dll", "Moniqi.Practice.json", "Moniqi.Practice.deps.json", "AnoMech.Relay.dll", "NAudio.Core.dll", "NAudio.WinMM.dll", "NVorbis.dll", "LICENSE.AnoMech.md", "NOTICE.txt" };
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
            return meta != null && meta.TryGetValue("AssemblyVersion", out var v) && Equals(v, frameworkVersion) &&
                meta.TryGetValue("SupportedGameVer", out var game) && Equals(game, frameworkGameVersion ?? gameVersion) &&
                meta.TryGetValue("downloadUrl", out var address) && string.Equals(address as string,
                    "https://aonyx.ffxiv.wang/File/Get/latest." + frameworkArchive + ".7z", StringComparison.OrdinalIgnoreCase);
        }
        internal void Validate()
        {
            if (revision <= 0 || !IsGameVersion(gameVersion) || (ManifestGameVersion != "any" && ManifestGameVersion != gameVersion) || !IsGameVersion(frameworkGameVersion ?? gameVersion) || !Version.TryParse(version, out var numeric) || version != numeric.ToString() ||
                !Regex.IsMatch(frameworkVersion ?? "", @"\A[0-9]+(\.[0-9]+){3}(-[0-9]+-g[0-9a-fA-F]{7,40})?\z") ||
                files == null || files.Count != PackageFiles.Length || !PackageFiles.All(files.ContainsKey) ||
                !files.Values.Concat(new[]{pluginHash,gameHash,frameworkArchive,frameworkHashList,frameworkDll,structsDll}).All(s => Regex.IsMatch(s ?? "", @"\A[0-9a-fA-F]{64}\z")) ||
                string.IsNullOrWhiteSpace(frameworkMetadata) || !FrameworkMatches(frameworkMetadata))
                throw new InvalidDataException("发布清单不完整，或其中的组件版本不一致。");
            if (keepaliveReferenceHash != null && !Regex.IsMatch(keepaliveReferenceHash, @"\A[0-9a-fA-F]{64}\z"))
                throw new InvalidDataException("心跳配置的游戏校验值无效。");
            if (appearance != null && (appearance.Count != LegacyAppearance.Count || appearance.Any(p =>
                !LegacyAppearance.ContainsKey(p.Key) || p.Value == null || !Version.TryParse(p.Value.version, out var v) ||
                v.Revision < 0 || p.Value.version != v.ToString() || !Regex.IsMatch(p.Value.sha256 ?? "", @"\A[0-9a-fA-F]{64}\z"))))
                throw new InvalidDataException("职业装依赖的版本或校验值无效。");
            Https(Repository);
            if (!string.IsNullOrWhiteSpace(pluginUrl)) Https(pluginUrl);
            if (!string.IsNullOrWhiteSpace(updateBaseUrl)) Https(updateBaseUrl);
        }
        private sealed class FeedEntry
        {
            public ReleaseInfo currentConsoleRelease { get; set; }
        }
        internal static ReleaseInfo ParseOffer(string text)
        {
            var current = new JavaScriptSerializer { MaxJsonLength = 65536 }.Deserialize<FeedEntry>(text)?.currentConsoleRelease;
            if (current == null) return Parse(text);
            current.Validate();
            return current;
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
        static async Task<ReleaseInfo> RemoteRelease(Uri address)
        {
            using (var handler = new HttpClientHandler { AllowAutoRedirect = false })
            using (var http = new HttpClient(handler) { MaxResponseContentBufferSize = 65536, Timeout = TimeSpan.FromSeconds(12) })
            using (var response = await http.GetAsync(address).ConfigureAwait(false))
            {
                if (response.StatusCode == HttpStatusCode.NotFound) return null;
                response.EnsureSuccessStatusCode();
                return ReleaseInfo.ParseOffer(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
            }
        }
        private async Task<(ReleaseInfo selected, string packageDir, string packageUrl)> ResolveRelease(string version, string imageHash, string updateSource)
        {
            var installed = ReadInstalledRelease(profile);
            var selected = release.gameVersion == version ? release : null;
            if (installed?.gameVersion == version && (selected == null || installed.revision > selected.revision)) selected = installed;
            string packageDir = bundle;
            string packageUrl = null;
            var source = string.IsNullOrWhiteSpace(updateSource) ? release.updateBaseUrl : updateSource.Trim();
            var local = Path.GetFullPath(Path.Combine(bundle, "..", "practice-updates"));
            ReleaseInfo offered;
            Uri feed = null;
            if (string.IsNullOrWhiteSpace(source))
            {
                var path = Path.Combine(local, version + ".json");
                offered = File.Exists(path) ? ReleaseInfo.ParseOffer(File.ReadAllText(path)) : null;
            }
            else
            {
                feed = ReleaseInfo.Https(source.TrimEnd('/') + "/");
                if (feed.Query.Length != 0) throw new InvalidDataException("更新源应填写发布目录地址。");
                offered = await RemoteRelease(new Uri(feed, version + ".json")).ConfigureAwait(false);
            }
            if (offered != null)
            {
                if (offered.gameVersion != version) throw new InvalidDataException("发布清单的游戏版本不匹配。");
                if (selected == null || offered.revision >= selected.revision)
                {
                    if (selected?.revision == offered.revision && !string.Equals(selected.pluginHash, offered.pluginHash,StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("同一发布编号对应了不同的插件包。");
                    selected = offered;
                    var relative = "packages/" + offered.pluginHash.ToLowerInvariant() + "/";
                    if (feed == null) packageDir = Path.Combine(local, relative.Replace('/',Path.DirectorySeparatorChar));
                    else packageUrl = string.IsNullOrWhiteSpace(offered.pluginUrl)
                        ? new Uri(feed, relative + "Moniqi.Practice.zip").AbsoluteUri : offered.pluginUrl;
                }
            }
            // Keep the newest usable revision, including when only the client's date label changed.
            if (selected == null || selected.AcceptsGame(version, imageHash))
            {
                foreach (var localRelease in new[] { installed, release })
                {
                    if (localRelease == null || !localRelease.AcceptsGame(version, imageHash) ||
                        (selected != null && selected.revision >= localRelease.revision)) continue;
                    selected = localRelease;
                    packageDir = bundle;
                    packageUrl = null;
                }
            }
            return (selected, packageDir, packageUrl);
        }

        internal async Task<string> CheckAvailable(string game, string updateSource, bool looks)
        {
            var version = ReadGameVersion(game);
            var imageHash = Hash(game);
            var offer = await ResolveRelease(version, imageHash, updateSource).ConfigureAwait(false);
            var selected = offer.selected;
            if (selected == null) return "当前更新源没有适配游戏 " + version + " 的练习包。";
            if (!selected.AcceptsGame(version, imageHash)) return "游戏文件与版本 " + version + " 的发布清单不匹配。";
            var updates = new List<string>();
            var verifier = new EnvironmentInstaller(profile, cache, offer.packageDir, selected);
            var plugin = Path.Combine(profile, "installedPlugins", "Moniqi.Practice", selected.version);
            var installed = ReadInstalledRelease(profile);
            if (!verifier.PracticeFilesReady(plugin, installed))
                updates.Add("Moniqi.Practice " + selected.version);
            else if (!DalamudRepository.Configure(profile, selected.version, selected.Repository, false))
                updates.Add("卫月的 Moniqi 插件仓库");
            if (!FrameworkReady(FrameworkFolder(profile, selected), selected)) updates.Add("卫月 " + selected.frameworkVersion);
            if (!LauncherReady(LauncherPath)) updates.Add("练习启动器");
            if (looks)
                foreach (var dependency in selected.AppearanceComponents())
                {
                    var currentVersion = InstalledDependency(dependency.Key, out _);
                    if (currentVersion == null || currentVersion < Version.Parse(dependency.Value.version))
                        updates.Add(dependency.Key + " " + dependency.Value.version);
                }
            // Publishing can also activate a framework that is already present on disk.
            if (updates.Count == 0 && installed != null && (installed.gameVersion != selected.gameVersion ||
                installed.frameworkVersion != selected.frameworkVersion || !string.Equals(installed.frameworkDll, selected.frameworkDll, StringComparison.OrdinalIgnoreCase)))
                updates.Add("练习启动配置");
            return (updates.Count == 0 ? "游戏 " + version + " 的练习组件与发布清单一致。"
                : "可安装或更新：" + string.Join("、", updates) + "。点击「一键检查并更新」安装。") + selected.PracticeAvailability;
        }

        internal async Task<bool> CheckAndUpdate(string game, string updateSource, string zipOverride, bool looks, IProgress<string> progress)
        {
            var version = ReadGameVersion(game);
            progress.Report("正在检查游戏 " + version + " 对应的练习版本…");
            var (selected, packageDir, packageUrl) = await ResolveRelease(version, Hash(game), updateSource).ConfigureAwait(false);
            if (selected == null)
            {
                if (looks)
                {
                    Directory.CreateDirectory(cache);
                    using (var gate = new FileStream(Path.Combine(cache,"installation.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None))
                        await InstallAppearance(progress).ConfigureAwait(false);
                }
                return false;
            }
            if (!Directory.Exists(packageDir) && Matches(Path.Combine(bundle,"Moniqi.Practice.zip"), selected.pluginHash)) packageDir = bundle;
            var installer = new EnvironmentInstaller(profile, cache, packageDir, selected);
            await installer.Install(game, packageUrl ?? zipOverride, looks, progress).ConfigureAwait(false);
            return true;
        }
    }
}
