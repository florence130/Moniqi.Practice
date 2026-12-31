using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Moniqi.Desktop
{
    internal sealed partial class EnvironmentInstaller
    {
        internal static bool ConsoleUpdateAvailable(string executablePath, ReleaseInfo selected)
        {
            var running = typeof(EnvironmentInstaller).Assembly.GetName().Version;
            if (UpdateInspection.Number(selected?.version) < running || UpdateInspection.RequiresFullDownload(running.ToString(), selected))
                return false;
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
                // 1.0.3.2 leaves loaded binaries beside the new EXE until the old process exits.
                foreach (var bak in Directory.GetFiles(directory, "*.old.bak"))
                {
                    var match = Regex.Match(Path.GetFileName(bak), @"\A(.+)\.[0-9]{18}\.old\.bak\z", RegexOptions.IgnoreCase);
                    if (!match.Success || !DesktopPayload.Contains(match.Groups[1].Value) ||
                        !File.Exists(Path.Combine(directory, match.Groups[1].Value))) continue;
                    try { File.Delete(bak); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
                foreach (var folder in Directory.GetDirectories(directory, ".moniqi-update-*"))
                {
                    if (!Regex.IsMatch(Path.GetFileName(folder), @"\A\.moniqi-update-[a-f0-9]{32}\z") ||
                        (File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0 ||
                        !File.Exists(Path.Combine(folder, ".committed"))) continue;
                    CleanupConsoleStage(folder);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static void CleanupConsoleStage(string folder)
        {
            // Leave the marker in place while an older process still has a backup mapped.
            try
            {
                foreach (var file in Directory.GetFiles(folder))
                {
                    var name = Path.GetFileName(file);
                    if (name == ".committed") continue;
                    if (name.EndsWith(".previous", StringComparison.Ordinal)) name = name.Substring(0, name.Length - ".previous".Length);
                    if (DesktopPayload.Contains(name)) File.Delete(file);
                }
                File.Delete(Path.Combine(folder, ".committed"));
                Directory.Delete(folder);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        internal Task ApplyConsoleUpdateToDirectory(string targetDirectory, ReleaseInfo selected, string localFeedRoot,
            IProgress<string> progress) => StageAndApplyConsoleUpdate(targetDirectory, selected, localFeedRoot, progress, null);

        private async Task StageAndApplyConsoleUpdate(string targetDirectory, ReleaseInfo selected, string localFeedRoot,
            IProgress<string> progress, Func<string, Task> installComponents)
        {
            UpdateInspection.RequireSupportedUpdate(selected);
            if (selected == null || string.IsNullOrWhiteSpace(selected.consoleHash) || string.IsNullOrWhiteSpace(selected.consoleZipHash))
                return;
            var running = typeof(EnvironmentInstaller).Assembly.GetName().Version;
            RequireOrdinaryPath(targetDirectory);
            Directory.CreateDirectory(targetDirectory);
            using var gate = new FileStream(Child(targetDirectory, ".moniqi-update.lock"), FileMode.CreateNew,
                FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
            if (installComponents != null && AssemblyName.GetAssemblyName(CurrentConsoleExecutablePath()).Version != running)
                throw new IOException("另一个控制台已经更新了程序，请重新打开帮手。");
            DesktopPayload.Validate(selected);
            var stageRoot = Child(targetDirectory, ".moniqi-update-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stageRoot);
            var changed = new Stack<(string destination, string backup)>();
            bool keepBackups = false, committed = false;
            try
            {
                await StageDesktopPayload(targetDirectory, stageRoot, selected, localFeedRoot, progress).ConfigureAwait(false);
                var stagedExe = Path.Combine(stageRoot, "MoniqiConsole.exe");
                if (!Matches(stagedExe, selected.consoleHash) ||
                    AssemblyName.GetAssemblyName(stagedExe).Version.ToString() != selected.version)
                    throw new InvalidDataException("新版控制台主程序校验失败。");
                if (!Matches(Path.Combine(stageRoot, "tataruhelper.zip"), selected.BlueArchiveHash) ||
                    (selected.soilPlugin != null && !Matches(Path.Combine(stageRoot, "tataruhelper-soil.zip"), selected.soilPlugin.pluginHash)))
                    throw new InvalidDataException("控制台发布包与练习插件清单不匹配。");

                var files = Directory.GetFiles(stageRoot)
                    .OrderBy(path => string.Equals(path, stagedExe, StringComparison.OrdinalIgnoreCase)).ToArray();
                foreach (var file in files) RequireOrdinaryPath(Child(targetDirectory, Path.GetFileName(file)));
                if (installComponents != null) await installComponents(stageRoot).ConfigureAwait(false);
                progress?.Report("正在替换控制台文件，完成后将自动重启…");
                foreach (var file in files)
                {
                    var dest = Child(targetDirectory, Path.GetFileName(file));
                    var backup = File.Exists(dest) ? file + ".previous" : null;
                    if (backup != null && Matches(dest, Hash(file))) continue;
                    await ReplaceDesktopFile(file, dest, backup).ConfigureAwait(false);
                    changed.Push((dest, backup));
                }
                File.WriteAllText(Path.Combine(stageRoot, ".committed"), "");
                committed = true;
            }
            catch
            {
                foreach (var pair in changed)
                {
                    try
                    {
                        await ReplaceDesktopFile(pair.backup, pair.destination, null, rollback: true).ConfigureAwait(false);
                    }
                    catch (IOException) { keepBackups = true; }
                    catch (UnauthorizedAccessException) { keepBackups = true; }
                }
                throw;
            }
            finally
            {
                if (committed) TryCleanup(() => RetireDesktopDownloads(changed, selected));
                if (!keepBackups) CleanupConsoleStage(stageRoot);
            }
        }

        // A scanner can briefly hold an extracted binary. Never turn an access denial,
        // a missing file or a competing writer into permission to overwrite a new path.
        private static async Task ReplaceDesktopFile(string source, string destination, string backup, bool rollback = false)
        {
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    if (source == null) File.Delete(destination);
                    else if (backup != null || rollback && File.Exists(destination)) File.Replace(source, destination, backup);
                    else File.Move(source, destination);
                    return;
                }
                catch (IOException ex) when (attempt < 4 && (ex.HResult & 0xffff) is 32 or 33)
                {
                    await Task.Delay(50 << attempt).ConfigureAwait(false);
                }
            }
        }
    }
}
