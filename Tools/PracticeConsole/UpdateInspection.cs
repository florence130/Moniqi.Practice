using System;

namespace Moniqi.Desktop
{
    internal sealed class FullDownloadRequiredException : InvalidOperationException
    {
        internal ReleaseInfo Release { get; }

        internal FullDownloadRequiredException(ReleaseInfo release)
            : base(UpdateInspection.DownloadMessage(release)) { Release = release; }
    }

    internal sealed class UpdateInspection
    {
        internal const string CurrentMessage = "当前已经更新到了最新版本";
        internal string Status { get; }
        internal ReleaseInfo Offer { get; private set; }
        internal ReleaseInfo ManualDownload { get; private set; }
        internal bool Plugin { get; private set; }
        internal bool Console { get; private set; }
        internal bool BundledPlugin { get; set; }
        internal string Notice { get; set; } = "";
        internal bool NeedsSetup { get; private set; } = true;

        internal UpdateInspection(string status) { Status = status; }

        internal static UpdateInspection Ready(string status) => new UpdateInspection(status) { NeedsSetup = false };

        internal static Version Number(string value)
        {
            if (!Version.TryParse(value, out var parsed)) return new Version(0, 0, 0, 0);
            return new Version(parsed.Major, parsed.Minor, Math.Max(0, parsed.Build), Math.Max(0, parsed.Revision));
        }

        internal static string Display(string value)
        {
            var version = Number(value);
            return version.ToString(version.Revision == 0 ? 3 : 4);
        }

        // Older feeds authorize one exact source. A patch range is explicitly bounded
        // by the oldest compatible updater and the most recent published predecessor.
        internal static bool SupportsUpdateFrom(string running, ReleaseInfo selected)
        {
            if (string.IsNullOrEmpty(selected?.previousConsoleVersion)) return false;
            var source = Number(running);
            return source >= Number(selected.previousConsoleVersion) &&
                source <= Number(selected.latestSourceConsoleVersion ?? selected.previousConsoleVersion);
        }

        // A newly extracted desktop can still install its own plugin into an older or empty profile.
        internal static bool RequiresFullDownload(string running, ReleaseInfo selected) =>
            selected != null && Number(selected.version) > Number(running) &&
            !SupportsUpdateFrom(running, selected);

        internal static string DownloadMessage(ReleaseInfo selected) =>
            (string.IsNullOrEmpty(selected.previousConsoleVersion)
                ? "此版本没有可用的自动升级路径。"
                : selected.latestSourceConsoleVersion != null && selected.latestSourceConsoleVersion != selected.previousConsoleVersion
                ? "当前控制台不在 v" + Display(selected.previousConsoleVersion) + " 至 v" + Display(selected.latestSourceConsoleVersion) + " 的自动升级范围内。"
                : "仅 v" + Display(selected.previousConsoleVersion) + " 可直接更新到 v" + Display(selected.version) + "。") +
            "请下载最新版 Windows 完整包，解压到新目录后运行 MoniqiConsole.exe。";

        internal static UpdateInspection Download(ReleaseInfo selected) =>
            new UpdateInspection(DownloadMessage(selected)) { ManualDownload = selected, NeedsSetup = false };

        internal static void RequireSupportedUpdate(ReleaseInfo selected)
        {
            var running = typeof(UpdateInspection).Assembly.GetName().Version;
            if (selected != null && Number(selected.version) < running)
                throw new System.IO.InvalidDataException("不能安装较旧的帮手。请重新检查更新。");
            if (RequiresFullDownload(running.ToString(), selected))
                throw new FullDownloadRequiredException(selected);
        }

        internal static UpdateInspection Compare(string status, ReleaseInfo bundled, ReleaseInfo installed,
            ReleaseInfo selected, bool needsPlugin, bool needsConsole, bool needsSetup)
        {
            var result = new UpdateInspection(status) { NeedsSetup = needsSetup || selected.PracticeAvailability.Length > 0 };
            if (selected.PracticeAvailability.Length > 0) return result;

            var target = Number(selected.version);
            if (target < Number(bundled.version) || target < Number(installed?.version)) return result;
            if (RequiresFullDownload(bundled.version, selected)) return Download(selected);
            // Repairing the current build or installing the bundled plugin for the first time is not a release alert.
            bool NewerThan(ReleaseInfo local) => target > Number(local.version) ||
                (target == Number(local.version) && selected.revision > local.revision);
            result.Plugin = needsPlugin && (installed == null ? target > Number(bundled.version) :
                NewerThan(installed) && !string.Equals(installed.pluginHash, selected.pluginHash, StringComparison.OrdinalIgnoreCase));
            result.Console = needsConsole && NewerThan(bundled);
            if (result.Plugin || result.Console) result.Offer = selected;
            return result;
        }

        internal static bool SameOffer(ReleaseInfo expected, ReleaseInfo selected) =>
            expected != null && selected != null && expected.version == selected.version && expected.revision == selected.revision &&
            expected.previousConsoleVersion == selected.previousConsoleVersion &&
            expected.latestSourceConsoleVersion == selected.latestSourceConsoleVersion &&
            expected.gameHash == selected.gameHash && expected.gameVersion == selected.gameVersion &&
            expected.soilRelease == selected.soilRelease &&
            expected.frameworkArchive == selected.frameworkArchive && expected.frameworkHashList == selected.frameworkHashList &&
            expected.pluginHash == selected.pluginHash && expected.consoleZipHash == selected.consoleZipHash &&
            expected.consoleHash == selected.consoleHash && selected.PracticeAvailability.Length == 0 &&
            DesktopPayload.SameFiles(expected.consoleFiles, selected.consoleFiles);
    }
}
