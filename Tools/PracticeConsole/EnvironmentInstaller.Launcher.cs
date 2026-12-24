using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Moniqi.Desktop
{
    internal sealed partial class EnvironmentInstaller
    {
        // The CN portable URL tracks the newest release. Only the full package has a versioned URL.
        private const string LauncherFullUrl = "https://s3.ffxiv.wang/xivlauncher-cn/XIVLauncherCN-6.8.0-2-full.nupkg";
        private const string LauncherFullHash = "E37C313B75DFE59E88609A3A179AF12DA464CC48B25FDB98C6E481810425EC0C";
        private const string BlueLauncherVersion = "6.8.0-2";
        private const string BluePublisher = "ottercorp/FFXIVQuickLauncher";
        private sealed class LauncherRelease
        {
            internal readonly string VersionName, Digest;
            internal readonly bool Pinned;
            internal string FileName => "XIVLauncherCN-" + VersionName + "-full.nupkg";
            internal static Version Number(string value)
            {
                if (!Regex.IsMatch(value ?? "", @"\A\d{1,6}\.\d{1,6}\.\d{1,6}(-\d{1,6})?\z"))
                    throw new InvalidDataException("官方启动器版本号无效。");
                return Version.Parse(value.Replace('-', '.') + (value.Contains("-") ? "" : ".0"));
            }
            internal LauncherRelease(bool soil, string version, string digest)
            {
                var baseline = soil ? SoilLauncherVersion : BlueLauncherVersion;
                VersionName = version;
                Digest = digest?.ToUpperInvariant();
                Pinned = version == baseline;
                if (!Regex.IsMatch(Digest ?? "", @"\A[0-9A-F]{64}\z") ||
                    (Pinned ? Digest != (soil ? SoilFullHash : LauncherFullHash) : Number(version) <= Number(baseline)))
                    throw new InvalidDataException("官方启动器版本或校验值异常，已保留本机文件。");
            }
        }

        private LauncherRelease officialLauncher;
        internal string PreviousLauncher { get; set; }
        private LauncherRelease Launcher => officialLauncher ??= (IsSoil
            ? new LauncherRelease(true, SoilLauncherVersion, SoilFullHash)
            : new LauncherRelease(false, BlueLauncherVersion, LauncherFullHash));
        private string LauncherRoot => Path.Combine(RuntimeProfile, "moniqi-launcher", IsSoil ? "soil" : "pinned");
        private string ManagedLauncher => Path.Combine(LauncherRoot, Launcher.VersionName, "current", "XIVLauncherCN.exe");

        // Retain the publisher's version and digest, never a command or executable path.
        // FindLauncher still checks the full archive and every extracted file on each use.
        private byte[] LauncherPurpose => Encoding.UTF8.GetBytes("Moniqi.LauncherRelease.v1." + channel);
        private string LauncherReceipt => Path.Combine(LauncherRoot, "publisher.dat");
        private LauncherRelease ReadLauncherReceipt()
        {
            try
            {
                var file = LauncherReceipt;
                if (!File.Exists(file) || new FileInfo(file).Length > 4096) return null;
                RequireOrdinaryPath(file);
                var data = ProtectedData.Unprotect(File.ReadAllBytes(file), LauncherPurpose, DataProtectionScope.CurrentUser);
                var fields = Encoding.UTF8.GetString(data).Split('\n');
                return fields.Length == 2 ? new LauncherRelease(IsSoil, fields[0], fields[1]) : null;
            }
            catch (Exception ex) when (StorageError(ex) || ex is CryptographicException) { return null; }
        }

        private void RememberVerifiedLauncher()
        {
            if (Launcher.Pinned) return;
            try
            {
                var old = ReadLauncherReceipt();
                if (old != null && (LauncherRelease.Number(old.VersionName) > LauncherRelease.Number(Launcher.VersionName) ||
                    old.VersionName == Launcher.VersionName && old.Digest == Launcher.Digest)) return;
                var data = ProtectedData.Protect(Encoding.UTF8.GetBytes(Launcher.VersionName + "\n" + Launcher.Digest),
                    LauncherPurpose, DataProtectionScope.CurrentUser);
                RequireOrdinaryPath(Path.GetDirectoryName(LauncherRoot));
                RequireOrdinaryPath(LauncherRoot);
                Directory.CreateDirectory(LauncherRoot);
                var file = LauncherReceipt;
                RequireOrdinaryPath(file);
                var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllBytes(temp, data);
                    if (File.Exists(file)) File.Replace(temp, file, null);
                    else File.Move(temp, file);
                }
                finally { if (File.Exists(temp)) File.Delete(temp); }
            }
            catch (Exception ex) when (StorageError(ex) || ex is CryptographicException) { }
        }

        private LauncherRelease OfflineLauncher()
        {
            var last = ReadLauncherReceipt();
            if (last != null) return last;
            // 3.1.2 shipped before desktops saved publisher receipts. Accept its full package
            // by the published SHA-256, never by a directory label or cache filename alone.
            const string soil312 = "13EFEE0ACBC4EFA8FDE2F81DE031213F596FF88EE0207AEBBC49D14C394A0641";
            if (IsSoil && (File.Exists(Path.Combine(LauncherRoot, "3.1.2", "current", "XIVLauncherCN.exe")) ||
                Matches(Path.Combine(cache, soil312 + ".package"), soil312)))
                return new LauncherRelease(true, "3.1.2", soil312);
            return null;
        }

        private IEnumerable<string> LauncherCandidates()
        {
            // A saved path into a former managed volume must not win over its migrated copy.
            if (PreviousLauncher?.IndexOf("\\moniqi-launcher\\", StringComparison.OrdinalIgnoreCase) >= 0)
                yield return ManagedLauncher;
            if (!string.IsNullOrWhiteSpace(PreviousLauncher) &&
                Regex.IsMatch(PreviousLauncher, @"\A[A-Za-z]:\\.*\\current\\XIVLauncherCN\.exe\z", RegexOptions.IgnoreCase))
                yield return PreviousLauncher;
            if (IsLiveConsoleBundle)
            {
                yield return InstalledSoilLauncher;
                foreach (var process in System.Diagnostics.Process.GetProcessesByName("XIVLauncherCN"))
                {
                    string file = null;
                    using (process)
                    {
                        try { file = process.MainModule?.FileName; }
                        catch (Exception ex) when (ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception) { }
                    }
                    if (file != null && string.Equals(Path.GetFileName(Path.GetDirectoryName(file)), "current",
                        StringComparison.OrdinalIgnoreCase)) yield return file;
                }
                foreach (var folder in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.LocalApplicationData,
                    Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.MyDocuments })
                {
                    var parent = Environment.GetFolderPath(folder);
                    if (string.IsNullOrWhiteSpace(parent)) continue;
                    foreach (var name in new[] { "XIVLauncherCN", "XIVLauncherCN-win-Portable", IsSoil ? "橙月" : "蓝月" })
                        yield return Path.Combine(parent, name, "current", "XIVLauncherCN.exe");
                }
                var downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
                foreach (var name in new[] { "XIVLauncherCN-win-Portable", "XIVLauncherCN", IsSoil ? "橙月" : "蓝月" })
                    yield return Path.Combine(downloads, name, "current", "XIVLauncherCN.exe");
            }
            yield return Path.Combine(bundle, "XIVLauncherCN-win-Portable", "current", "XIVLauncherCN.exe");
            yield return Path.Combine(bundle, "current", "XIVLauncherCN.exe");
            yield return Path.Combine(profile, "current", "XIVLauncherCN.exe");
            yield return Path.Combine(profile, "moniqi-launcher", Launcher.VersionName, "current", "XIVLauncherCN.exe");
            yield return ManagedLauncher;
        }

        private string LocalLauncherPackage(string executable)
        {
            var root = Path.GetDirectoryName(Path.GetDirectoryName(executable));
            var local = new[] { Path.Combine(root, "packages", Launcher.FileName), Path.Combine(bundle, Launcher.FileName),
                Path.Combine(cache, Launcher.Digest + ".package") }.FirstOrDefault(file => Matches(file, Launcher.Digest));
            if (local != null || !IsLiveConsoleBundle) return local;
            // After a drive change a non-pinned launcher still needs its publisher
            // package for validation. Reuse only the exact advertised digest.
            var previous = RecordedRoot(DataPath, ManagedName(channel) + ".previous");
            if (previous == null || SamePath(previous, ManagedDataPath)) return null;
            var priorPackage = Path.Combine(previous, "Cache", "downloads", Launcher.Digest + ".package");
            if (!File.Exists(priorPackage)) return null;
            try
            {
                if (!SamePath(previous, DataPath)) CheckPrivateRoot(previous);
                RequireOrdinaryPath(priorPackage);
                return Matches(priorPackage, Launcher.Digest) ? priorPackage : null;
            }
            catch (Exception error) when (StorageError(error)) { return null; }
        }

        private string FindLauncher()
        {
            foreach (var path in LauncherCandidates().Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!File.Exists(path)) continue;
                if (Launcher.Pinned ? (IsSoil ? SoilLauncherReady(path) : LauncherReady(path))
                    : MatchesFullPackage(path, LocalLauncherPackage(path))) return path;
            }
            return null;
        }

        // A stale or unavailable feed must not install the baseline over a newer managed release.
        // A directory name alone never authorizes execution.
        private void RejectLauncherRollback()
        {
            var parent = LauncherRoot;
            if (!Directory.Exists(parent)) return;
            foreach (var folder in Directory.EnumerateDirectories(parent))
            {
                var label = Path.GetFileName(folder);
                if (!Regex.IsMatch(label, @"\A\d{1,6}\.\d{1,6}\.\d{1,6}(-\d{1,6})?\z") ||
                    LauncherRelease.Number(label) <= LauncherRelease.Number(Launcher.VersionName)) continue;
                if (File.Exists(Path.Combine(folder, "current", "XIVLauncherCN.exe")))
                    throw new IOException("本机已有更高版本的启动器 " + label + "，请待官方更新源同步后重试。已保留本机版本。");
            }
        }

        private async Task EnsureLauncher(IProgress<string> progress)
        {
            RejectLauncherRollback();
            if (FindLauncher() != null) return;
            var target = Launcher;
            var full = true;
            var archive = LocalLauncherPackage(ManagedLauncher);
            if (archive == null && target.Pinned)
                (archive, full) = IsSoil ? await ResolveSoilLauncher(progress).ConfigureAwait(false)
                    : await ResolveLauncherArchive(progress).ConfigureAwait(false);
            else if (archive == null)
            {
                var url = IsSoil ? SoilLauncherDistribution + target.FileName :
                    "https://github.com/" + BluePublisher + "/releases/download/" + target.VersionName + "/" + target.FileName;
                archive = await Fetch((IsSoil ? "橙月" : "蓝月") + "启动器 " + target.VersionName, url, target.Digest, progress).ConfigureAwait(false);
                if (FindLauncher() != null) return;
            }
            var owner = RuntimeProfile == profile ? this : new EnvironmentInstaller(RuntimeProfile, cache, bundle, release, channel);
            progress.Report("正在校验并安装启动器 " + target.VersionName + "…");
            owner.Stage(Path.GetDirectoryName(Path.GetDirectoryName(ManagedLauncher)), temp => {
                if (full) ExtractLauncherFullPackage(archive, temp);
                else if (IsSoil) ExtractZipSafely(archive, temp, overwrite: false);
                else ExtractVerifiedArchive(archive, temp);
                var exe = Path.Combine(temp, "current", "XIVLauncherCN.exe");
                if (!(target.Pinned ? (IsSoil ? SoilLauncherReady(exe) : LauncherReady(exe)) : MatchesFullPackage(exe, archive)))
                    throw new IOException("启动器校验失败。");
            });
        }

        private async Task<(string archive, bool isFullPackage)> ResolveLauncherArchive(IProgress<string> progress)
        {
            const string fileName = "XIVLauncherCN-win-Portable.7z";
            var local = Path.Combine(bundle, fileName);
            if (Matches(local, LauncherPackageHash)) return (local, false);
            var portable = Path.Combine(cache, LauncherPackageHash + ".package");
            if (Matches(portable, LauncherPackageHash)) return (portable, false);

            try
            {
                var full = await Fetch("国服启动器（国内）", LauncherFullUrl, LauncherFullHash, progress).ConfigureAwait(false);
                return (full, true);
            }
            catch (ComponentDownload.RouteFailure domestic)
            {
                progress?.Report("国服启动器国内线路不可用，正在切换至 GitHub 和备用线路…");
                try
                {
                    var archive = await Fetch("国服启动器（备用）", "https://github.com/ottercorp/FFXIVQuickLauncher/releases/download/6.8.0-2/" + fileName,
                        LauncherPackageHash, progress, "https://api.github.com/repos/ottercorp/FFXIVQuickLauncher/releases/assets/422339098").ConfigureAwait(false);
                    return (archive, false);
                }
                catch (ComponentDownload.RouteFailure fallback)
                {
                    throw new IOException(domestic.Message + " " + fallback.Message, fallback);
                }
            }
        }

        private static string LauncherEntry(ZipArchiveEntry entry)
        {
            const string prefix = "lib/app/";
            var path = entry.FullName.Replace('\\', '/');
            if (!path.StartsWith(prefix, StringComparison.Ordinal) || path.EndsWith("/", StringComparison.Ordinal)) return null;
            var relative = path.Substring(prefix.Length);
            return relative == "Squirrel.exe" ? "Update.exe" :
                relative == "XIVLauncherCN_ExecutionStub.exe" ? "XIVLauncherCN.exe" : "current/" + relative;
        }

        // The publisher's full package is authenticated before comparing local files.
        private static bool MatchesFullPackage(string path, string archive)
        {
            if (archive == null) return false;
            var root = Path.GetDirectoryName(Path.GetDirectoryName(path));
            var required = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                { "current/XIVLauncherCN.exe", "current/XIVLauncherCN.dll", "Update.exe" };
            using (var zip = ZipFile.OpenRead(archive))
            using (var hash = SHA256.Create())
            {
                foreach (var entry in zip.Entries)
                {
                    var name = LauncherEntry(entry);
                    if (name == null) continue;
                    var local = Child(root, name);
                    if (!File.Exists(local) || new FileInfo(local).Length != entry.Length) return false;
                    using (var stream = entry.Open())
                        if (!Matches(local, BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", ""))) return false;
                    required.Remove(name);
                }
            }
            return required.Count == 0;
        }

        // Reproduce the portable tree. Never run the package installer or its update hooks.
        private static void ExtractLauncherFullPackage(string archive, string root)
        {
            using (var zip = ZipFile.OpenRead(archive))
            {
                foreach (var entry in zip.Entries)
                {
                    var name = LauncherEntry(entry);
                    if (name == null) continue;
                    var target = Child(root, name);
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    entry.ExtractToFile(target);
                }
            }
            File.WriteAllBytes(Child(root, ".portable"), Array.Empty<byte>());
        }
    }
}
