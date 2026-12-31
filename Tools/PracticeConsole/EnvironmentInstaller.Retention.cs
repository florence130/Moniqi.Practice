using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Moniqi.Desktop
{
    internal sealed partial class EnvironmentInstaller
    {
        // Maintenance must never turn a successful installation into an error.
        private static void TryCleanup(Action cleanup)
        {
            try { cleanup(); }
            catch (Exception error) when (StorageError(error) || error is System.Xml.XmlException) { }
        }

        private static void CheckOrdinaryTree(string directory)
        {
            RequireOrdinaryPath(directory);
            foreach (var entry in Directory.EnumerateFileSystemEntries(directory))
            {
                var attributes = File.GetAttributes(entry);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("练习组件含有目录或文件链接，已保留原目录。");
                if ((attributes & FileAttributes.Directory) != 0) CheckOrdinaryTree(entry);
            }
        }

        private static void DeleteOrdinaryTree(string directory)
        {
            CheckOrdinaryTree(directory);
            Directory.Delete(directory, true);
        }

        private static void PruneStaging(string root, string prefix) => PruneStagingWithSuffix(root, prefix, 32);

        private static void PruneStagingWithSuffix(string root, string prefix, int digits)
        {
            RequireOrdinaryPath(root);
            var pattern = @"\A" + Regex.Escape(prefix) + @"[a-f0-9]{" + digits + @"}\z";
            foreach (var item in new DirectoryInfo(root).GetDirectories(prefix + "*"))
                if (Regex.IsMatch(item.Name, pattern) && item.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-2) &&
                    !item.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    TryCleanup(() => DeleteOrdinaryTree(item.FullName));
        }

        // Explicit cleanup only. The last import and a valid release on each side
        // establish ownership. Never enumerate an official or arbitrary profile.
        internal static long CleanMigratedComponents(string localData, string managedRoot, PracticeChannel channel)
        {
            var name = ManagedName(channel);
            var marker = Path.Combine(localData, name + ".location");
            if (!File.Exists(marker)) return 0;
            using (var gate = new FileStream(marker + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                var previous = RecordedRoot(localData, name + ".previous");
                if (previous == null || SamePath(previous, managedRoot) || !SamePath(RecordedRoot(localData, name), managedRoot)) return 0;
                if (!SamePath(previous, localData)) CheckPrivateRoot(previous);
                if (!SamePath(managedRoot, localData)) CheckPrivateRoot(managedRoot);
                var source = Path.Combine(previous, name);
                var target = Path.Combine(managedRoot, name);
                foreach (var root in new[] { source, target })
                {
                    RequireOrdinaryPath(root);
                    RequireOrdinaryPath(Path.Combine(root, "moniqi-release.json"));
                    if (ReadChannelRelease(root, channel) == null) return 0;
                }
                long removed = 0;
                foreach (var component in new[] { "moniqi-framework", "moniqi-launcher", "runtime", "dalamudAssets", @"addon\Hooks" })
                {
                    TryCleanup(() => {
                        var old = Child(source, component);
                        var active = Child(target, component);
                        RequireOrdinaryPath(Path.GetDirectoryName(old));
                        RequireOrdinaryPath(Path.GetDirectoryName(active));
                        if (!Directory.Exists(old) || !Directory.Exists(active)) return;
                        CheckOrdinaryTree(old);
                        CheckOrdinaryTree(active);
                        var files = new DirectoryInfo(old).GetFiles("*", SearchOption.AllDirectories);
                        using (var hash = SHA256.Create())
                        {
                            foreach (var file in files)
                            {
                                var copy = Child(active, file.FullName.Substring(old.Length + 1));
                                if (!File.Exists(copy) || new FileInfo(copy).Length != file.Length ||
                                    (file.Attributes & FileAttributes.ReadOnly) != 0) return;
                                using (var first = file.Open(FileMode.Open, FileAccess.Read, FileShare.None))
                                using (var second = File.OpenRead(copy))
                                    if (!hash.ComputeHash(first).SequenceEqual(hash.ComputeHash(second))) return;
                            }
                        }
                        // A late writer can add files after verification. Delete only
                        // the compared files and let nonempty directories survive.
                        foreach (var file in files)
                        {
                            var length = file.Length;
                            if (File.GetLastWriteTimeUtc(file.FullName) != file.LastWriteTimeUtc) continue;
                            file.Delete();
                            removed += length;
                        }
                        foreach (var dir in Directory.GetDirectories(old, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length))
                            Directory.Delete(dir, false);
                        Directory.Delete(old, false);
                    });
                }
                return removed;
            }
        }

        private string BackupGroup(string destination)
        {
            var component = SamePath(destination, Path.Combine(profile, "runtime")) ? "runtime" :
                destination.StartsWith(Path.Combine(profile, "installedPlugins") + "\\", StringComparison.OrdinalIgnoreCase) ? "plugin" :
                destination.StartsWith(Path.Combine(profile, "moniqi-launcher") + "\\", StringComparison.OrdinalIgnoreCase) ? "launcher" : "framework";
            return (IsSoil ? "soil-" : "blue-") + component;
        }

        private static void PruneRollback(string folder, string group)
        {
            RequireOrdinaryPath(folder);
            var pattern = @"\A" + Regex.Escape(group) + @"-[a-f0-9]{32}\.zip\z";
            foreach (var archive in new DirectoryInfo(folder).GetFiles("*.zip")
                .Where(f => Regex.IsMatch(f.Name, pattern) && !f.Attributes.HasFlag(FileAttributes.ReparsePoint))
                .OrderByDescending(f => f.LastWriteTimeUtc).Skip(2))
                TryCleanup(archive.Delete);
        }

        // Only the console's hash-named downloads are candidates. Newer launchers
        // need their publisher package to authenticate the installed files offline.
        // Only retire package files tied to the desktop that this transaction replaced.
        // A full bundle must match both its content address and the exact previous EXE.
        private void RetireDesktopDownloads(IEnumerable<(string destination, string backup)> changed, ReleaseInfo selected)
        {
            if (!Directory.Exists(cache)) return;
            RequireOrdinaryPath(cache);
            foreach (var item in changed.Where(change => change.backup != null))
            {
                TryCleanup(() => {
                    var digest = Hash(item.backup);
                    if (selected.consoleFiles?.Values.Contains(digest, StringComparer.OrdinalIgnoreCase) == true) return;
                    var path = Child(cache, digest + ".package");
                    RequireOrdinaryPath(path);
                    if (Matches(path, digest)) File.Delete(path);
                    if (Path.GetFileName(item.destination) == "MoniqiConsole.exe")
                        RetireWindowsBundles(digest, selected.consoleZipHash);
                });
            }
        }

        private void RetireWindowsBundles(string previousExe, string currentBundle)
        {
            foreach (var file in new DirectoryInfo(cache).EnumerateFiles("*.package"))
            {
                var digest = Path.GetFileNameWithoutExtension(file.Name);
                if (!ReleaseValidation.IsHash(digest) || string.Equals(digest, currentBundle, StringComparison.OrdinalIgnoreCase) ||
                    file.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                TryCleanup(() => {
                    using (var input = file.OpenRead())
                    {
                        if (input.ReadByte() != 'P' || input.ReadByte() != 'K') return;
                        input.Position = 0;
                        using var zip = new ZipArchive(input, ZipArchiveMode.Read);
                        if (!DesktopPayload.IsComplete(zip.Entries.Select(entry => entry.FullName))) return;
                        var exe = zip.GetEntry("MoniqiConsole.exe");
                        if (exe == null || exe.Length > 128L * 1024 * 1024) return;
                        using (var stream = exe.Open()) if (StreamDigest(stream) != previousExe) return;
                    }
                    if (Matches(file.FullName, digest)) file.Delete();
                });
            }
        }

        private static void PruneDownloads(string folder)
        {
            RequireOrdinaryPath(folder);
            var files = new DirectoryInfo(folder).GetFiles()
                .Where(f => !f.Attributes.HasFlag(FileAttributes.ReparsePoint)).ToArray();
            var now = DateTime.UtcNow;
            foreach (var file in files.Where(f => f.LastWriteTimeUtc < now.AddDays(-2) &&
                Regex.IsMatch(f.Name, @"\A(?:[a-fA-F0-9]{64}\.package|(?:windowsdesktop|dotnet)-runtime-\d+\.\d+\.\d+-win-x64\.zip)\.[a-f0-9]{32}\.part\z")))
                TryCleanup(file.Delete);
            foreach (var file in files.Where(f => Regex.IsMatch(f.Name, @"\A[a-fA-F0-9]{64}\.package\z"))
                .OrderByDescending(f => f.LastWriteTimeUtc).Skip(12).Where(f => f.LastWriteTimeUtc < now.AddDays(-30)))
            {
                TryCleanup(() => {
                    using (var stream = file.Open(FileMode.Open, FileAccess.Read, FileShare.None))
                    {
                        if (stream.ReadByte() == 'P' && stream.ReadByte() == 'K')
                        {
                            stream.Position = 0;
                            using (var zip = new ZipArchive(stream, ZipArchiveMode.Read, true))
                                if (zip.Entries.Any(e => LauncherEntry(e) == "current/XIVLauncherCN.exe")) return;
                        }
                    }
                    file.Delete();
                });
            }
        }

        private bool IsManagedPluginCopy(string directory, string version)
        {
            RequireOrdinaryPath(directory);
            var entries = new DirectoryInfo(directory).GetFileSystemInfos();
            if (entries.Length != release.files.Count || entries.Any(file => !release.files.ContainsKey(file.Name) ||
                (file.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)) return false;
            bool owned = false;
            DalamudRepository.Edit(Path.Combine(directory, "tataruhelper.json"), false, root => {
                owned = (string)root.Element("InternalName") == "tataruhelper" &&
                    (string)root.Element("AssemblyVersion") == version &&
                    (string)root.Element("InstalledFromUrl") == release.Repository &&
                    Guid.TryParse((string)root.Element("WorkingPluginId"), out var id) && id != Guid.Empty;
                return false;
            });
            return owned;
        }

        private void PrunePreviousPlugins()
        {
            if (UsesNativeSoilProfile) return;
            var folder = IsSoil ? Path.Combine(profile, "moniqi-install") : Path.Combine(profile, "installedPlugins", "tataruhelper");
            if (!Directory.Exists(folder)) return;
            RequireOrdinaryPath(Path.GetDirectoryName(folder));
            RequireOrdinaryPath(folder);
            var pattern = IsSoil ? @"\Atataruhelper-(\d+\.\d+\.\d+\.\d+)-[a-f0-9]{32}\z" : @"\A(\d+\.\d+\.\d+\.\d+)\z";
            var current = Version.Parse(release.version);
            var previous = new DirectoryInfo(folder).GetDirectories()
                .Select(dir => new { Dir = dir, Label = Regex.Match(dir.Name, pattern).Groups[1].Value })
                .Where(p => Version.TryParse(p.Label, out var version) && version < current &&
                    !p.Dir.Attributes.HasFlag(FileAttributes.ReparsePoint) && IsManagedPluginCopy(p.Dir.FullName, p.Label))
                .OrderByDescending(p => Version.Parse(p.Label)).ThenByDescending(p => p.Dir.LastWriteTimeUtc);
            // One Blue hot-reload location, or two intact moved-aside Soil releases.
            foreach (var item in previous.Skip(IsSoil ? 2 : 1))
                TryCleanup(() => DeleteOrdinaryTree(item.Dir.FullName));
        }
    }
}
