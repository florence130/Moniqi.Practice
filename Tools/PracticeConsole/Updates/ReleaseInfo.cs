using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Reflection;
using AnoMech.Cn;

namespace Moniqi.Desktop
{
    internal sealed class ReleaseInfo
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
                    ReleaseValidation.ValidateBundle(release, contract);
                    return release;
                }
            }
        }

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
            result.originalBlueHash = pluginHash;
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
        public Dictionary<string, string> consoleFiles { get; set; }
        // Soil receipts use the active plugin as their primary package. Keep the Blue
        // archive identity when selecting a channel, including for pre-index bundles.
        private string originalBlueHash;
        internal string BlueArchiveHash => !IsSoilPackage ? pluginHash : originalBlueHash ??
            (consoleFiles != null && consoleFiles.TryGetValue("tataruhelper.zip", out var hash) ? hash : null);
        public string consoleHash { get; set; }
        public string consoleZipHash { get; set; }
        public string consoleZipUrl { get; set; }
        internal string Repository => string.IsNullOrWhiteSpace(pluginRepository) ? DalamudRepository.PublisherIndex : pluginRepository;
        internal string FeedPackageUrl => string.IsNullOrWhiteSpace(updateBaseUrl) || string.IsNullOrWhiteSpace(pluginHash)
            ? null : new Uri(Https(updateBaseUrl.TrimEnd('/') + "/"), "packages/" + pluginHash.ToLowerInvariant() + "/" + ArchiveName).AbsoluteUri;
        internal string FeedConsoleZipUrl => string.IsNullOrWhiteSpace(updateBaseUrl) || string.IsNullOrWhiteSpace(consoleZipHash)
            ? null : new Uri(Https(updateBaseUrl.TrimEnd('/') + "/"), "packages/" + consoleZipHash.ToLowerInvariant() + "/Moniqi-Practice-Windows.zip").AbsoluteUri;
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
        internal bool FrameworkMatches(string text) => MatchesFrameworkMetadata(text, null);
        internal bool BundledFrameworkMatches() => MatchesFrameworkMetadata(frameworkMetadata, frameworkVersion);

        private bool MatchesFrameworkMetadata(string text, string requiredLabel)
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
            return meta.TryGetValue("AssemblyVersion", out var v) && v is string label &&
                (requiredLabel == null || label == requiredLabel) &&
                Regex.IsMatch(label, @"\A[0-9]+(\.[0-9]+){3}(-[0-9]+-g[0-9a-fA-F]{7,40})?\z") &&
                Version.TryParse(label.Split('-')[0], out _) &&
                meta.TryGetValue("SupportedGameVer", out var game) && Equals(game, frameworkGameVersion ?? gameVersion) &&
                string.Equals(address as string,
                    "https://aonyx.ffxiv.wang/File/Get/latest." + frameworkArchive + ".7z", StringComparison.OrdinalIgnoreCase);
        }
        internal void Validate() => ReleaseValidation.Validate(this);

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
}
