using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Moniqi.Desktop
{
    // A feed may supply hashes, never destination paths or executable names.
    internal static class DesktopPayload
    {
        private static readonly HashSet<string> ConsoleFiles = new(StringComparer.OrdinalIgnoreCase)
        {
            "MoniqiConsole.exe", "MoniqiConsole.exe.config", "首次使用.txt", "THIRD-PARTY-NOTICES.txt",
            "tataruhelper.zip", "tataruhelper-soil.zip", "Microsoft.Bcl.AsyncInterfaces.dll", "SharpCompress.dll",
            "System.Buffers.dll", "System.Memory.dll", "System.Numerics.Vectors.dll",
            "System.Runtime.CompilerServices.Unsafe.dll", "System.Text.Encoding.CodePages.dll", "System.Threading.Tasks.Extensions.dll"
        };

        internal static bool IsComplete(IEnumerable<string> entries)
        {
            var names = entries.ToArray();
            return names.Length == ConsoleFiles.Count && ConsoleFiles.SetEquals(names);
        }

        internal static bool Contains(string name) => ConsoleFiles.Contains(name);
        internal static string PackageName(string name) => name == "tataruhelper.zip" || name == "tataruhelper-soil.zip"
            ? name : "Moniqi-Desktop-File.bin";

        internal static void Validate(ReleaseInfo release)
        {
            var files = release.consoleFiles;
            if (files == null) return; // Full-bundle feeds remain supported.
            if (files.Count != ConsoleFiles.Count || !ConsoleFiles.All(files.ContainsKey) ||
                !files.Values.All(ReleaseValidation.IsHash) || !ReleaseValidation.IsHash(release.consoleZipHash) ||
                !Matches(files, "MoniqiConsole.exe", release.consoleHash) ||
                !Matches(files, "tataruhelper.zip", release.BlueArchiveHash) ||
                !Matches(files, "tataruhelper-soil.zip", release.soilPlugin?.pluginHash))
                throw new InvalidDataException("控制台文件清单不完整，或与主程序、双渠道插件校验值不一致。");
        }

        private static bool Matches(Dictionary<string, string> files, string name, string digest) =>
            files.TryGetValue(name, out var found) && string.Equals(found, digest, StringComparison.OrdinalIgnoreCase);

        internal static bool SameFiles(Dictionary<string, string> left, Dictionary<string, string> right) =>
            ReferenceEquals(left, right) || left != null && right != null && left.Count == right.Count &&
            left.All(item => Matches(right, item.Key, item.Value));
    }
}
