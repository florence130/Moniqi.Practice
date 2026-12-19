using System;

namespace Moniqi.Desktop
{
    internal sealed class UpdateInspection
    {
        internal string Status { get; }
        internal ReleaseInfo Offer { get; private set; }
        internal bool Plugin { get; private set; }
        internal bool Console { get; private set; }
        internal bool NeedsSetup { get; private set; } = true;

        internal UpdateInspection(string status) { Status = status; }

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

        internal static UpdateInspection Compare(string status, ReleaseInfo bundled, ReleaseInfo installed,
            ReleaseInfo selected, bool needsPlugin, bool needsConsole, bool needsSetup)
        {
            var result = new UpdateInspection(status) { NeedsSetup = needsSetup || selected.PracticeAvailability.Length > 0 };
            if (selected.PracticeAvailability.Length > 0) return result;

            var target = Number(selected.version);
            if (target < Number(bundled.version) || target < Number(installed?.version)) return result;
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
            expected.gameHash == selected.gameHash && expected.gameVersion == selected.gameVersion &&
            expected.frameworkArchive == selected.frameworkArchive && expected.frameworkHashList == selected.frameworkHashList &&
            expected.pluginHash == selected.pluginHash && expected.consoleZipHash == selected.consoleZipHash &&
            expected.consoleHash == selected.consoleHash && selected.PracticeAvailability.Length == 0;
    }
}
