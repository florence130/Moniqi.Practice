using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Moniqi.Distribution;
using AnoMech.Cn;

namespace Moniqi.Desktop
{
    internal static class ReleaseValidation
    {
        private const string InvalidDescription = "发布清单不完整，或其中的组件版本不一致。";
        private const string MixedChannels = "橙月插件清单不完整，或与蓝月插件混用。";

        internal static void ValidateBundle(ReleaseInfo release, CnClientRelease contract)
        {
            if (release.IsLegacy || release.IsSoilPackage || release.soilPlugin == null ||
                release.gameVersion != contract.GameVersion || !Same(release.gameHash, contract.ExecutableSha256) ||
                !Same(release.keepaliveReferenceHash, contract.KeepaliveReference.ExecutableSha256) ||
                release.soilRelease != contract.Soil?.Release || !MatchesBundledBlue(release, contract))
                throw new InvalidDataException("随包发布清单与游戏适配信息不一致。");
        }

        private static bool MatchesBundledBlue(ReleaseInfo release, CnClientRelease contract)
        {
            if (Same(release.frameworkDll, contract.DalamudSha256) && Same(release.structsDll, contract.FfcsSha256) &&
                Same(release.frameworkHashList, contract.HashListSha256) && release.frameworkVersion == contract.DalamudVersion)
                return true;
#if DEVELOPMENT_BUILD
            return contract.PreviousBlue?.Any(pair => release.frameworkVersion == pair.DalamudVersion &&
                Same(release.frameworkArchive, pair.ArchiveSha256) && Same(release.frameworkHashList, pair.HashListSha256) &&
                Same(release.frameworkDll, pair.DalamudSha256) && Same(release.structsDll, pair.FfcsSha256)) == true;
#else
            return false;
#endif
        }

        private static bool Same(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

        internal static void Validate(ReleaseInfo release)
        {
            var version = CheckVersions(release);
            CheckFiles(release, version.Major == 0);
            CheckDesktopRange(release, version);
            CheckOptionalHash(release.keepaliveReferenceHash, "心跳配置的游戏校验值无效。");
            CheckSoil(release);
            CheckRoomBuilds(release);
            DesktopPayload.Validate(release);
            CheckOptionalHash(release.consoleHash, "控制台校验值无效。");
            CheckOptionalHash(release.consoleZipHash, "控制台发布包校验值无效。");
            ReleaseInfo.Https(release.Repository);
            CheckOptionalUrl(release.pluginUrl);
            CheckOptionalUrl(release.consoleZipUrl);
            CheckOptionalUrl(release.updateBaseUrl);
        }

        private static Version CheckVersions(ReleaseInfo release)
        {
            if (release.revision <= 0 || !ReleaseInfo.IsGameVersion(release.gameVersion) ||
                (release.ManifestGameVersion != "any" && release.ManifestGameVersion != release.gameVersion) ||
                !ReleaseInfo.IsGameVersion(release.frameworkGameVersion ?? release.gameVersion) ||
                !Version.TryParse(release.version, out var version) || release.version != version.ToString() ||
                !Regex.IsMatch(release.frameworkVersion ?? "", @"\A[0-9]+(\.[0-9]+){3}(-[0-9]+-g[0-9a-fA-F]{7,40})?\z"))
                throw new InvalidDataException(InvalidDescription);
            return version;
        }

        private static void CheckFiles(ReleaseInfo release, bool legacy)
        {
            if (!ValidPackage(release.files, release.pluginHash, legacy) ||
                !new[] { release.gameHash, release.frameworkArchive, release.frameworkHashList,
                    release.frameworkDll, release.structsDll }.All(IsHash) ||
                string.IsNullOrWhiteSpace(release.frameworkMetadata) || !release.BundledFrameworkMatches())
                throw new InvalidDataException(InvalidDescription);
        }

        private static bool ValidPackage(Dictionary<string, string> files, string archiveHash, bool legacy)
        {
            string Name(string name) => legacy ? name.Replace("tataruhelper.", ReleaseInfo.LegacyName + ".") : name;
            return files != null && files.Count == PluginPackage.Files.Count &&
                PluginPackage.Files.All(name => files.ContainsKey(Name(name))) && files.Values.All(IsHash) && IsHash(archiveHash);
        }

        private static void CheckDesktopRange(ReleaseInfo release, Version version)
        {
            Version previous = null;
            if (release.previousConsoleVersion != null && (!Version.TryParse(release.previousConsoleVersion, out previous) ||
                previous.Revision < 0 || previous.ToString() != release.previousConsoleVersion || previous >= version))
                throw new InvalidDataException("发布清单中的上一版控制台版本无效。");
            if (release.latestSourceConsoleVersion == null) return;
            if (previous == null || previous < new Version(1, 0, 3, 2) ||
                !Version.TryParse(release.latestSourceConsoleVersion, out var latest) || latest.Revision < 0 ||
                latest.ToString() != release.latestSourceConsoleVersion || latest < previous || latest >= version ||
                previous.ToString(3) != version.ToString(3) || latest.ToString(3) != version.ToString(3))
                throw new InvalidDataException("发布清单中的控制台补丁升级范围无效。");
        }

        private static void CheckSoil(ReleaseInfo release)
        {
            var soil = release.soilPlugin;
            if ((release.soilRelease == null) != (soil == null) ||
                (release.soilRelease != null && !Regex.IsMatch(release.soilRelease, @"\A[0-9]{2}(-[0-9]{2}){3}\z")))
                throw new InvalidDataException("橙月卫月发行编号无效。");
            if (soil == null) return;
            if (release.IsLegacy || !Guid.TryParse(soil.pluginBuildId, out var id) || id == Guid.Empty ||
                !ValidPackage(soil.files, soil.pluginHash, false) || !ConsistentChannels(release, soil))
                throw new InvalidDataException(MixedChannels);
            ReleaseInfo.Https(soil.pluginRepository);
            CheckOptionalUrl(soil.pluginUrl);
        }

        private static bool ConsistentChannels(ReleaseInfo release, ReleaseInfo.SoilPackage soil)
        {
            if (release.IsSoilPackage)
                return release.pluginBuildId == soil.pluginBuildId && release.pluginRepository == soil.pluginRepository &&
                    release.pluginUrl == soil.pluginUrl && PluginPackage.Files.All(name => release.files[name] == soil.files[name]);
            const StringComparison comparison = StringComparison.OrdinalIgnoreCase;
            return !string.Equals(release.pluginBuildId, soil.pluginBuildId, comparison) &&
                !string.Equals(release.Repository, soil.pluginRepository, comparison) &&
                (string.IsNullOrWhiteSpace(release.pluginUrl) || !string.Equals(release.pluginUrl, soil.pluginUrl, comparison)) &&
                !string.Equals(release.files["tataruhelper.dll"], soil.files["tataruhelper.dll"], comparison);
        }

        private static void CheckRoomBuilds(ReleaseInfo release)
        {
            var pair = release.roomBuilds;
            if (pair == null) return;
            if (release.soilPlugin == null || pair.version != release.version || !Regex.IsMatch(pair.blue ?? "", @"\A[0-9A-F]{64}\z") ||
                pair.blue == pair.soil || pair.soil != release.soilPlugin.files["tataruhelper.dll"] ||
                !release.IsSoilPackage && pair.blue != release.files["tataruhelper.dll"])
                throw new InvalidDataException("双登录联机版本与插件文件不匹配，请重新检查更新。");
        }

        internal static bool IsHash(string value) => Regex.IsMatch(value ?? "", @"\A[0-9a-fA-F]{64}\z");

        private static void CheckOptionalHash(string value, string error)
        {
            if (value != null && !IsHash(value)) throw new InvalidDataException(error);
        }

        private static void CheckOptionalUrl(string value)
        {
            if (!string.IsNullOrWhiteSpace(value)) ReleaseInfo.Https(value);
        }
    }
}
