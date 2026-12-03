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
        public long revision { get; set; }
        public string gameVersion { get; set; }
        public string gameHash { get; set; }
        public string frameworkGameVersion { get; set; }
        public string frameworkVersion { get; set; }
        public string frameworkArchive { get; set; }
        public string frameworkHashList { get; set; }
        public string frameworkDll { get; set; }
        public string structsDll { get; set; }
        public string frameworkMetadata { get; set; }
        public string updateBaseUrl { get; set; }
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
            if (revision <= 0 || !IsGameVersion(gameVersion) || !IsGameVersion(frameworkGameVersion ?? gameVersion) || !Version.TryParse(version, out var numeric) || version != numeric.ToString() ||
                !Regex.IsMatch(frameworkVersion ?? "", @"\A[0-9]+(\.[0-9]+){3}(-[0-9]+-g[0-9a-fA-F]{7,40})?\z") ||
                files == null || files.Count != PackageFiles.Length || !PackageFiles.All(files.ContainsKey) ||
                !files.Values.Concat(new[]{pluginHash,gameHash,frameworkArchive,frameworkHashList,frameworkDll,structsDll}).All(s => Regex.IsMatch(s ?? "", @"\A[0-9a-fA-F]{64}\z")) ||
                string.IsNullOrWhiteSpace(frameworkMetadata) || !FrameworkMatches(frameworkMetadata))
                throw new InvalidDataException("发布清单不完整，或其中的组件版本不一致。");
            if (!string.IsNullOrWhiteSpace(pluginUrl)) Https(pluginUrl);
            if (!string.IsNullOrWhiteSpace(updateBaseUrl)) Https(updateBaseUrl);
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
        static ReleaseInfo ReadInstalledRelease(string root)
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
        internal static string GameVersionMismatch(string path, string root)
        {
            if (!File.Exists(path)) return null;
            var game = ReadGameVersion(path);
            var selected = ReadInstalledRelease(root) ?? ReleaseInfo.Read();
            return selected.gameVersion == game ? null : "游戏版本 " + game + "，当前练习包适配 " + selected.gameVersion + "。请在「安装与设置」检查更新。";
        }
        static async Task<ReleaseInfo> RemoteRelease(Uri address)
        {
            using (var handler = new HttpClientHandler { AllowAutoRedirect = false })
            using (var http = new HttpClient(handler) { MaxResponseContentBufferSize = 65536, Timeout = TimeSpan.FromSeconds(12) })
            using (var response = await http.GetAsync(address).ConfigureAwait(false))
            {
                if (response.StatusCode == HttpStatusCode.NotFound) return null;
                response.EnsureSuccessStatusCode();
                return ReleaseInfo.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
            }
        }
        internal async Task<bool> CheckAndUpdate(string game, string updateSource, string zipOverride, bool looks, IProgress<string> progress)
        {
            var version = ReadGameVersion(game);
            var installed = ReadInstalledRelease(profile);
            var selected = release.gameVersion == version ? release : null;
            if (installed?.gameVersion == version && (selected == null || installed.revision > selected.revision)) selected = installed;
            string packageDir = bundle;
            string packageUrl = null;
            var source = string.IsNullOrWhiteSpace(updateSource) ? release.updateBaseUrl : updateSource.Trim();
            var local = Path.GetFullPath(Path.Combine(bundle, "..", "practice-updates"));
            ReleaseInfo offered;
            Uri feed = null;
            progress.Report("正在检查游戏 " + version + " 对应的练习版本…");
            if (string.IsNullOrWhiteSpace(source))
            {
                var path = Path.Combine(local, version + ".json");
                offered = File.Exists(path) ? ReleaseInfo.Parse(File.ReadAllText(path)) : null;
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
                    else packageUrl = new Uri(feed, relative + "Moniqi.Practice.zip").AbsoluteUri;
                }
            }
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
