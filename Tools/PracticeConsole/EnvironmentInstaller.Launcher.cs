using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Xml;
using System.Xml.Linq;

namespace Moniqi.Desktop
{
    internal sealed partial class EnvironmentInstaller
    {
        // The CN portable URL tracks the newest release. Only the full package has a versioned URL.
        private const string LauncherFullUrl = "https://s3.ffxiv.wang/xivlauncher-cn/XIVLauncherCN-6.8.0-2-full.nupkg";
        private const string LauncherFullHash = "E37C313B75DFE59E88609A3A179AF12DA464CC48B25FDB98C6E481810425EC0C";
        private const string BlueLauncherVersion = "6.8.0-2";
        private const string BluePublisher = "ottercorp/FFXIVQuickLauncher";
        // Existing 6.8.1-4 installations predate the portable update receipt.
        private const string BlueInPlaceVersion = "6.8.1-4";
        private const string BlueInPlaceHash = "AE1B8E4E7D46874758170C42E9BAA37F30FD6E6C7756D3033ABD53A6C376409B";
        // The official portable 7z has the same 172 installed files as the full
        // package, but no packages/ directory. Derived from the verified full package.
        private const string BlueInPlacePayload = "7D43AACAB6627517B1BA4EA83A1DBA04D25C824FE5DFE81D627283DC53E8DF9B";
        private const string LauncherNumber = @"[0-9]{1,6}\.[0-9]{1,6}\.[0-9]{1,6}(-[0-9]{1,6})?";
        private sealed class LauncherRelease
        {
            internal readonly string VersionName, Digest, Payload;
            internal readonly bool Pinned;
            internal string FileName => "XIVLauncherCN-" + VersionName + "-full.nupkg";
            internal static Version Number(string value)
            {
                if (!Regex.IsMatch(value ?? "", @"\A" + LauncherNumber + @"\z"))
                    throw new InvalidDataException("官方启动器版本号无效。");
                return Version.Parse(value.Replace('-', '.') + (value.Contains("-") ? "" : ".0"));
            }
            // The preview suffix is valid only for an existing portable installation.
            internal static Version PortableNumber(string value) =>
                Number(Regex.Replace(value ?? "", @"-preview\.[0-9]{1,6}\z", ""));
            internal LauncherRelease(bool soil, string version, string digest, bool portable = false, string payload = null)
            {
                var baseline = soil ? SoilLauncherVersion : BlueLauncherVersion;
                VersionName = version;
                Digest = digest?.ToUpperInvariant();
                Payload = payload;
                _ = portable ? PortableNumber(version) : Number(version);
                Pinned = version == baseline && Digest == (soil ? SoilFullHash : LauncherFullHash);
                if (payload != null && !Regex.IsMatch(payload, @"\A[0-9A-F]{64}\z") ||
                    !Regex.IsMatch(Digest ?? "", @"\A[0-9A-F]{64}\z"))
                    throw new InvalidDataException("官方启动器版本或校验值异常，已保留本机文件。");
            }
        }

        private LauncherRelease officialLauncher;
        private LauncherRelease blueUpdate, verifiedBlueUpdate, blueDownload;
        private LauncherRelease[] publishedLaunchers = Array.Empty<LauncherRelease>();
        private LauncherRelease verifiedLocalLauncher;
        internal string PreviousLauncher { get; set; }
        internal string PreferredLauncher { get; set; }
        internal string ResolvedLauncher { get; private set; }
        private bool ManualLauncher => !string.IsNullOrWhiteSpace(PreferredLauncher);
        private string LauncherProblem => "所选" + (IsSoil ? "橙月" : "蓝月") +
            "启动器不存在或未通过渠道和文件校验。请确认已完成官方更新，重新选择 XIVLauncherCN.exe 或点击「恢复自动」。已保留原目录。";

        // A saved selection is only a candidate. Recheck it on every use, including
        // after a portable update or a move. Never run the root execution stub.
        internal static string ResolvePreferredFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !Regex.IsMatch(path, @"\A[A-Za-z]:[\\/]")) return null;
            try
            {
                path = Path.GetFullPath(path);
                if (!File.Exists(path)) return null;
                var directory = Path.GetDirectoryName(path);
                if (!SamePath(Path.GetFileName(path), "XIVLauncherCN.exe")) return null;
                if (!SamePath(Path.GetFileName(directory), "current"))
                    path = Path.Combine(directory, "current", "XIVLauncherCN.exe");
                if (!File.Exists(Path.ChangeExtension(path, "dll"))) return null;
                RequireOrdinaryPath(Path.GetDirectoryName(Path.GetDirectoryName(path)));
                RequireOrdinaryPath(Path.GetDirectoryName(path));
                RequireOrdinaryPath(path);
                RequireOrdinaryPath(Path.ChangeExtension(path, "dll"));
                return File.Exists(path) ? path : null;
            }
            catch (Exception ex) when (StorageError(ex) || ex is ArgumentException) { return null; }
        }

        private LauncherRelease BaselineLauncher => IsSoil
            ? new LauncherRelease(true, SoilLauncherVersion, SoilFullHash)
            : new LauncherRelease(false, BlueLauncherVersion, LauncherFullHash);
        private LauncherRelease Launcher => officialLauncher ??= BaselineLauncher;
        private string LauncherRoot => Path.Combine(RuntimeProfile, "moniqi-launcher", IsSoil ? "soil" : "pinned");
        private string ManagedLauncher => Path.Combine(LauncherRoot, Launcher.VersionName, "current", "XIVLauncherCN.exe");

        // Retain only publisher identities and digests, never a command or executable path.
        private byte[] LauncherPurpose(bool portable) => Encoding.UTF8.GetBytes(
            (portable ? "Moniqi.PortableUpdate.v1." : "Moniqi.LauncherRelease.v1.") + channel);
        private string LauncherReceipt => Path.Combine(LauncherRoot, "publisher.dat");
        private string PortableReceipt => Path.Combine(LauncherRoot, "portable-update.dat");
        private LauncherRelease ReadLauncherReceipt() => ReadPublisherReceipt(false);
        private LauncherRelease ReadPublisherReceipt(bool portable)
        {
            try
            {
                var file = portable ? PortableReceipt : LauncherReceipt;
                if (!File.Exists(file) || new FileInfo(file).Length > 4096) return null;
                RequireOrdinaryPath(file);
                var data = ProtectedData.Unprotect(File.ReadAllBytes(file), LauncherPurpose(portable), DataProtectionScope.CurrentUser);
                var fields = Encoding.UTF8.GetString(data).Split('\n');
                if (fields.Length == 2) return new LauncherRelease(IsSoil, fields[0], fields[1], portable);
                return fields.Length == 3 ? new LauncherRelease(IsSoil, fields[0], fields[1], portable, fields[2]) : null;
            }
            catch (Exception ex) when (StorageError(ex) || ex is CryptographicException) { return null; }
        }

        private void RememberVerifiedLauncher()
        {
            var local = verifiedLocalLauncher ?? Launcher;
            // A full-package install can leave only .betaId in the launcher's packages folder.
            // Retain its verification input after login, never during read-only inspection.
            if (IsLiveConsoleBundle && !local.Pinned && verifiedBlueUpdate == null &&
                !File.Exists(Path.Combine(cache, local.Digest + ".package")))
                TryCleanup(() => KeepLauncherPackage(PreviousPackage(local.Digest), cache, local.Digest));
            // Only a matching stable publication can select a future download.
            if (verifiedBlueUpdate == null || verifiedBlueUpdate.VersionName == local.VersionName &&
                verifiedBlueUpdate.Digest == local.Digest)
                RememberLauncherReceipt(local, false);
            if (verifiedBlueUpdate != null) RememberLauncherReceipt(verifiedBlueUpdate, true);
        }

        private static void KeepLauncherPackage(string previous, string downloads, string digest)
        {
            if (previous == null || !Regex.IsMatch(digest ?? "", @"\A[A-Fa-f0-9]{64}\z")) return;
            RequireOrdinaryPath(downloads);
            RequireOrdinaryPath(previous);
            var destination = Path.Combine(downloads, digest + ".package");
            if (File.Exists(destination)) return;
            var partial = destination + "." + Guid.NewGuid().ToString("N") + ".part";
            try
            {
                File.Copy(previous, partial);
                if (Matches(partial, digest)) File.Move(partial, destination);
            }
            finally { if (File.Exists(partial)) File.Delete(partial); }
        }

        private void RememberLauncherReceipt(LauncherRelease verified, bool portable)
        {
            if (verified.Pinned || portable && verified.VersionName == BlueInPlaceVersion && verified.Digest == BlueInPlaceHash) return;
            try
            {
                var old = ReadPublisherReceipt(portable);
                if (old != null && (LauncherRelease.PortableNumber(old.VersionName) > LauncherRelease.PortableNumber(verified.VersionName) ||
                    old.VersionName == verified.VersionName && old.Digest == verified.Digest && old.Payload == verified.Payload)) return;
                var record = verified.VersionName + "\n" + verified.Digest;
                if (verified.Payload != null) record += "\n" + verified.Payload;
                var data = ProtectedData.Protect(Encoding.UTF8.GetBytes(record),
                    LauncherPurpose(portable), DataProtectionScope.CurrentUser);
                RequireOrdinaryPath(Path.GetDirectoryName(LauncherRoot));
                RequireOrdinaryPath(LauncherRoot);
                Directory.CreateDirectory(LauncherRoot);
                var file = portable ? PortableReceipt : LauncherReceipt;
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

        private static IEnumerable<string> RunningLaunchers()
        {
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
        }

        private IEnumerable<string> LauncherCandidates()
        {
            if (ManualLauncher)
            {
                if (ResolvePreferredFile(PreferredLauncher) is string preferred) yield return preferred;
                yield break;
            }
            // A saved path into a former console folder must not win over its migrated copy.
            bool OldManagedCopy(string path) =>
                path.IndexOf("\\" + ManagedName(channel) + "\\moniqi-launcher\\", StringComparison.OrdinalIgnoreCase) >= 0 &&
                !path.StartsWith(Path.Combine(RuntimeProfile, "moniqi-launcher") + "\\", StringComparison.OrdinalIgnoreCase);
            if (PreviousLauncher?.IndexOf("\\moniqi-launcher\\", StringComparison.OrdinalIgnoreCase) >= 0)
                yield return ManagedLauncher;
            if (!string.IsNullOrWhiteSpace(PreviousLauncher) && !OldManagedCopy(PreviousLauncher) &&
                Regex.IsMatch(PreviousLauncher, @"\A[A-Za-z]:\\.*\\current\\XIVLauncherCN\.exe\z", RegexOptions.IgnoreCase))
                yield return PreviousLauncher;
            if (IsLiveConsoleBundle)
            {
                yield return InstalledSoilLauncher;
                foreach (var file in RunningLaunchers())
                    if (!OldManagedCopy(file)) yield return file;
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
            if (!Launcher.Pinned)
                yield return Path.Combine(LauncherRoot, BaselineLauncher.VersionName, "current", "XIVLauncherCN.exe");
            foreach (var folder in ManagedLauncherDirectories())
                yield return Path.Combine(folder, "current", "XIVLauncherCN.exe");
        }

        private string LocalLauncherPackage(string executable, LauncherRelease target = null)
        {
            target ??= Launcher;
            var root = Path.GetDirectoryName(Path.GetDirectoryName(executable));
            var local = new[] { Path.Combine(root, "packages", target.FileName), Path.Combine(bundle, target.FileName),
                Path.Combine(cache, target.Digest + ".package") }.FirstOrDefault(file => Matches(file, target.Digest));
            return local ?? PreviousPackage(target.Digest);
        }

        // sq.version is a lookup hint only. The portable updater keeps the original
        // directory name across multiple updates and may leave old packages behind.
        private static string LauncherManifestVersion(string root)
        {
            var current = Path.Combine(root, "current");
            var manifest = Path.Combine(current, "sq.version");
            var marker = Path.Combine(root, ".portable");
            // Installed editions need not have a .portable marker. This manifest
            // only identifies the payload to verify, never a trusted executable.
            if (!File.Exists(manifest)) return null;
            try
            {
                foreach (var entry in new[] { root, marker, current, manifest }) RequireOrdinaryPath(entry);
                using (var stream = File.OpenRead(manifest))
                using (var reader = XmlReader.Create(stream, new XmlReaderSettings {
                    DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 65536 }))
                {
                    var package = XElement.Load(reader);
                    var ns = package.Name.Namespace;
                    var metadata = package.Element(ns + "metadata");
                    if (package.Name.LocalName != "package" || (string)metadata?.Element(ns + "id") != "XIVLauncherCN" ||
                        (string)metadata.Element(ns + "mainExe") != "XIVLauncherCN.exe") return null;
                    var version = (string)metadata.Element(ns + "version");
                    return Regex.IsMatch(version ?? "", @"\A" + LauncherNumber + @"(-preview\.[0-9]{1,6})?\z") ? version : null;
                }
            }
            catch (Exception ex) when (StorageError(ex) || ex is XmlException) { return null; }
        }

        private IEnumerable<string> ManagedLauncherDirectories()
        {
            if (!Directory.Exists(LauncherRoot)) yield break;
            RequireOrdinaryPath(LauncherRoot);
            foreach (var root in Directory.EnumerateDirectories(LauncherRoot))
                if (Regex.IsMatch(Path.GetFileName(root), @"\A" + LauncherNumber + @"\z")) yield return root;
        }

        private IEnumerable<string> BluePortableExecutables()
        {
            if (ManualLauncher)
            {
                if (ResolvePreferredFile(PreferredLauncher) is string preferred) yield return preferred;
                yield break;
            }
            yield return Path.Combine(BlueRecoveryRoot, "current", "XIVLauncherCN.exe");
            foreach (var path in LauncherCandidates()) yield return path;
            yield return Path.Combine(profile, "moniqi-launcher", BlueLauncherVersion, "current", "XIVLauncherCN.exe");
        }

        private IEnumerable<(string exe, string version, string archive)> BluePortableUpdates()
        {
            if (IsSoil) yield break;
            foreach (var exe in BluePortableExecutables().Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (!File.Exists(exe)) continue;
                var root = Path.GetDirectoryName(Path.GetDirectoryName(exe));
                var version = LauncherManifestVersion(root);
                if (version == null) continue;
                var archive = Path.Combine(root, "packages", "XIVLauncherCN-" + version + "-full.nupkg");
                yield return (exe, version, archive);
            }
        }

        // A release label can be reused. Keep each independently authenticated
        // digest eligible, and prefer the matching offline payload receipt.
        private IEnumerable<LauncherRelease> KnownLaunchers(bool portable)
        {
            var releases = new[] { Launcher, blueDownload, OfflineLauncher(), BaselineLauncher }.Concat(publishedLaunchers);
            if (portable)
                releases = new[] { blueUpdate, ReadPublisherReceipt(true),
                    new LauncherRelease(false, BlueInPlaceVersion, BlueInPlaceHash, true, BlueInPlacePayload) }.Concat(releases);
            return releases.Where(x => x != null).GroupBy(x => new { x.VersionName, x.Digest })
                .Select(g => g.OrderByDescending(x => x.Payload != null).First());
        }

        private LauncherRelease KnownBlueUpdate(string version) =>
            KnownLaunchers(true).FirstOrDefault(x => x.VersionName == version);

        private string FindBlueSelfUpdate()
        {
            verifiedBlueUpdate = null;
            if (IsSoil) return null;
            var known = KnownLaunchers(true).ToLookup(x => x.VersionName);
            foreach (var item in BluePortableUpdates().OrderByDescending(x => LauncherRelease.PortableNumber(x.version)))
            foreach (var release in known[item.version])
            {
                try
                {
                    RequireOrdinaryPath(Path.GetDirectoryName(item.archive));
                    RequireOrdinaryPath(item.archive);
                    var packaged = File.Exists(item.archive);
                    if (!packaged && release.Payload != null)
                    {
                        if (!MatchesPortablePayload(item.exe, release.Payload)) continue;
                        verifiedBlueUpdate = release;
                    }
                    else
                    {
                        // A present but changed package must never fall back to a receipt.
                        if (packaged && !Matches(item.archive, release.Digest)) continue;
                        var archive = packaged ? item.archive : LocalLauncherPackage(item.exe, release);
                        var files = new List<string>();
                        if (!MatchesFullPackage(item.exe, archive, files)) continue;
                        verifiedBlueUpdate = new LauncherRelease(false, item.version, release.Digest, true, PayloadDigest(files));
                    }
                    return item.exe;
                }
                catch (Exception ex) when (StorageError(ex)) { /* A portable candidate may be updating. */ }
            }
            return null;
        }

        private string FindLauncher()
        {
            ResolvedLauncher = null;
            verifiedLocalLauncher = null;
            var updated = FindBlueSelfUpdate();
            if (updated != null) return ResolvedLauncher = updated;
            var candidates = LauncherCandidates().Distinct(StringComparer.OrdinalIgnoreCase).Where(File.Exists).ToArray();
            if (candidates.Length == 0) return null;
            // A publisher offer only determines a missing installation. It never
            // invalidates an intact earlier build or authorizes a receipt for it.
            var releases = KnownLaunchers(false)
                .OrderByDescending(x => LauncherRelease.Number(x.VersionName));
            foreach (var target in releases)
            foreach (var path in candidates)
            {
                try
                {
                    // Do not let a cached package override a failed verification
                    // of the updater's package in the selected directory.
                    var root = Path.GetDirectoryName(Path.GetDirectoryName(path));
                    var adjacent = Path.Combine(root, "packages", target.FileName);
                    if (File.Exists(adjacent) && !Matches(adjacent, target.Digest)) continue;
                    if (target.Pinned)
                    {
                        if (!(IsSoil ? SoilLauncherReady(path) : LauncherReady(path))) continue;
                        verifiedLocalLauncher = target;
                    }
                    else
                    {
                        var archive = LocalLauncherPackage(path, target);
                        if (archive == null)
                        {
                            if (target.Payload == null || !MatchesPortablePayload(path, target.Payload)) continue;
                            verifiedLocalLauncher = target;
                        }
                        else
                        {
                            var files = new List<string>();
                            if (!MatchesFullPackage(path, archive, files)) continue;
                            verifiedLocalLauncher = new LauncherRelease(IsSoil, target.VersionName, target.Digest, payload: PayloadDigest(files));
                        }
                    }
                    return ResolvedLauncher = path;
                }
                catch (Exception ex) when (StorageError(ex)) { /* The next candidate still needs its own validation. */ }
            }
            return null;
        }

        private string BlueRecoveryRoot => Path.Combine(LauncherRoot, "recovered-" + BlueInPlaceVersion);
        private const string BlueRecoveryFile = "XIVLauncherCN-" + BlueInPlaceVersion + "-full.nupkg";

        // Older desktops archived the upgraded tree just before restoring 6.8.0-2.
        // Recover only the official package, never files or paths from the outer ZIP.
        private byte[] BlueRecoveryPackage(string launcher)
        {
            if (ManualLauncher || IsSoil || !Launcher.Pinned || !SamePath(launcher, ManagedLauncher) || Directory.Exists(BlueRecoveryRoot)) return null;
            var package = ReadBlueRecoveryPackage(cache);
            if (package != null || !IsLiveConsoleBundle) return package;
            var previous = PreviousDownloads(DataPath, ManagedDataPath, ManagedName(channel));
            return previous == null ? null : ReadBlueRecoveryPackage(previous);
        }

        private static byte[] ReadBlueRecoveryPackage(string downloads)
        {
            var folder = Path.Combine(downloads, "rollback");
            if (!Directory.Exists(folder)) return null;
            try
            {
                RequireOrdinaryPath(folder);
                var backups = new DirectoryInfo(folder).GetFiles("blue-launcher-*.zip")
                    .Where(f => Regex.IsMatch(f.Name, @"\Ablue-launcher-[a-f0-9]{32}\.zip\z") &&
                        !f.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    .OrderByDescending(f => f.LastWriteTimeUtc).Take(2);
                foreach (var backup in backups)
                {
                    try
                    {
                        using (var zip = ZipFile.OpenRead(backup.FullName))
                        {
                            var entry = zip.Entries.FirstOrDefault(e => e.FullName.Replace('\\', '/') == "packages/" + BlueRecoveryFile);
                            const int size = 24123828; // Publisher size for the pinned recovery package.
                            if (entry?.Length != size) continue;
                            using (var reader = new BinaryReader(entry.Open()))
                            using (var hash = SHA256.Create())
                            {
                                var bytes = reader.ReadBytes(size + 1);
                                if (bytes.Length == size && BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "") == BlueInPlaceHash)
                                    return bytes;
                            }
                        }
                    }
                    catch (Exception ex) when (StorageError(ex)) { /* Try the other retained backup. */ }
                }
            }
            catch (Exception ex) when (StorageError(ex)) { /* Backups are optional. */ }
            return null;
        }

        private void TryRecoverBlueLauncher(IProgress<string> progress, bool installationLocked)
        {
            if (ManualLauncher || IsSoil || !Launcher.Pinned || verifiedBlueUpdate != null || Directory.Exists(BlueRecoveryRoot)) return;
            try
            {
                var package = BlueRecoveryPackage(FindLauncher());
                if (package == null) return;
                using (var gate = installationLocked ? null : new FileStream(Path.Combine(cache, "installation.lock"),
                    FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
                {
                    if (Directory.Exists(BlueRecoveryRoot) || !SamePath(FindLauncher(), ManagedLauncher)) return;
                    RecoverBlueLauncher(package, progress);
                    FindLauncher();
                }
            }
            catch (Exception ex) when (StorageError(ex))
            {
                progress?.Report("暂时无法恢复蓝月备份，已保留可用的启动器。请检查存储空间和目录权限。");
            }
        }

        private void RecoverBlueLauncher(byte[] package, IProgress<string> progress)
        {
            progress?.Report("正在从本机备份恢复蓝月 " + BlueInPlaceVersion + "，无需重新下载…");
            Stage(BlueRecoveryRoot, temp => {
                var packages = Directory.CreateDirectory(Path.Combine(temp, "packages"));
                var archive = Path.Combine(packages.FullName, BlueRecoveryFile);
                File.WriteAllBytes(archive, package);
                ExtractLauncherFullPackage(archive, temp);
                if (!MatchesPortablePayload(Path.Combine(temp, "current", "XIVLauncherCN.exe"), BlueInPlacePayload))
                    throw new IOException("蓝月备份校验失败，已保留原目录。");
                if (Directory.Exists(BlueRecoveryRoot) || !LauncherReady(ManagedLauncher))
                    throw new IOException("蓝月启动器已变化，已保留原目录。请重新点击「蓝月登录」。");
            });
        }

        // A stale or unavailable feed must not install the baseline over a newer managed release.
        // A directory name alone never authorizes execution.
        private void RejectLauncherRollback()
        {
            var label = NewerManagedLauncher();
            if (label != null)
                throw new IOException("本机已有更高版本的启动器 " + label + "，请待官方更新源同步后重试。已保留本机版本。");
        }

        private string NewerManagedLauncher()
        {
            if (ManualLauncher) return null;
            var selected = LauncherRelease.Number(Launcher.VersionName);
            foreach (var folder in ManagedLauncherDirectories())
            {
                var label = Path.GetFileName(folder);
                if (LauncherRelease.Number(label) <= selected ||
                    !File.Exists(Path.Combine(folder, "current", "XIVLauncherCN.exe"))) continue;
                return label;
            }
            return null;
        }

        private void CheckLauncherReplacement()
        {
            var target = Path.GetDirectoryName(Path.GetDirectoryName(ManagedLauncher));
            var adjacent = Path.Combine(target, "packages", Launcher.FileName);
            if (File.Exists(adjacent) && !Matches(adjacent, Launcher.Digest))
                throw new IOException((IsSoil ? "橙月" : "蓝月") + "启动器的本机更新包与官方清单不符，已保留原目录。请先让启动器完成更新或修复。");
            if (!IsSoil)
            {
                foreach (var root in ManagedLauncherDirectories())
                {
                    // The current stable target may have changed since this tree
                    // self-updated. Do not reinstall an older build alongside it.
                    var actual = LauncherManifestVersion(root);
                    var packages = Path.Combine(root, "packages");
                    if (!SamePath(root, target) && actual == Launcher.VersionName && File.Exists(Path.Combine(packages, Launcher.FileName)) &&
                        !Matches(Path.Combine(packages, Launcher.FileName), Launcher.Digest))
                        throw new IOException("蓝月启动器的本机更新包与官方清单不符，已保留原目录。请先让蓝月完成更新或修复。");
                    if (actual != null && LauncherRelease.PortableNumber(actual) > LauncherRelease.Number(Launcher.VersionName))
                    {
                        var version = "蓝月启动器 " + actual;
                        if (!File.Exists(Path.Combine(packages, "XIVLauncherCN-" + actual + "-full.nupkg")) || KnownBlueUpdate(actual) != null)
                            throw new IOException(version + " 的本机文件或更新包不完整，已保留原目录。请先让蓝月完成更新或修复，再检查更新。");
                        throw new IOException("暂时无法核对" + version + " 的官方发布记录，已保留原目录。请联网后重试。");
                    }
                    if (actual != null) continue;
                    RequireOrdinaryPath(root);
                    RequireOrdinaryPath(packages);
                    if (File.Exists(Path.Combine(root, "current", "XIVLauncherCN.exe")) &&
                            (File.Exists(Path.Combine(root, "current", "sq.version")) || File.Exists(Path.Combine(root, ".portable"))) ||
                        SamePath(root, target) && Directory.Exists(packages) &&
                            Directory.EnumerateFiles(packages, "XIVLauncherCN-*-full.nupkg").Any())
                        throw new IOException("无法读取蓝月启动器的版本信息，已保留原目录。请等蓝月更新完成后重试。");
                }
            }
            if (IsLiveConsoleBundle && RunningLaunchers().Any(path => SamePath(path, ManagedLauncher)))
                throw new IOException((IsSoil ? "橙月" : "蓝月") + "启动器正在运行，暂时无法替换。请从系统托盘完全退出该启动器，再点击「一键检查更新」。已保留原目录。");
        }

        private Task<string> FetchLauncherPackage(LauncherRelease target, IProgress<string> progress)
        {
            var url = (IsSoil ? SoilLauncherDistribution : BlueDistribution) + target.FileName;
            var fallback = IsSoil ? null :
                "https://github.com/" + BluePublisher + "/releases/download/" + target.VersionName + "/" + target.FileName;
            return Fetch((IsSoil ? "橙月" : "蓝月") + "启动器 " + target.VersionName, url, target.Digest, progress, fallback);
        }

        // Some publisher updates immediately remove their .nupkg. A local manifest
        // can select a publisher record to compare, never an executable to trust.
        private LauncherRelease LauncherToVerify()
        {
            var offers = publishedLaunchers.Concat(new[] { blueUpdate, distributionOffline ? null : officialLauncher })
                .Where(x => x != null && !x.Pinned).ToLookup(x => x.VersionName);
            foreach (var exe in LauncherCandidates().Distinct(StringComparer.OrdinalIgnoreCase).Where(File.Exists))
            {
                var root = Path.GetDirectoryName(Path.GetDirectoryName(exe));
                var version = LauncherManifestVersion(root);
                if (version == null) continue;
                var target = offers[version].FirstOrDefault();
                if (target == null || File.Exists(Path.Combine(root, "packages", target.FileName)) ||
                    LocalLauncherPackage(exe, target) != null) continue;
                return target;
            }
            return null;
        }

        private async Task<bool> VerifyExistingLauncher(IProgress<string> progress)
        {
            var target = LauncherToVerify();
            if (target == null) return false;
            await FetchLauncherPackage(target, progress).ConfigureAwait(false);
            return FindLauncher() != null;
        }

        private async Task EnsureLauncher(IProgress<string> progress)
        {
            if (FindLauncher() != null)
            {
                TryRecoverBlueLauncher(progress, installationLocked: true);
                return;
            }
            if (await VerifyExistingLauncher(progress).ConfigureAwait(false)) return;
            if (ManualLauncher) throw new IOException(LauncherProblem);
            if (!IsSoil && blueDownload != null) officialLauncher = blueDownload;
            RejectLauncherRollback();
            CheckLauncherReplacement();
            var target = Launcher;
            var full = true;
            var archive = LocalLauncherPackage(ManagedLauncher);
            if (archive == null && target.Pinned)
                (archive, full) = IsSoil ? await ResolveSoilLauncher(progress).ConfigureAwait(false)
                    : await ResolveLauncherArchive(progress).ConfigureAwait(false);
            else if (archive == null)
            {
                archive = await FetchLauncherPackage(target, progress).ConfigureAwait(false);
                if (FindLauncher() != null) return;
            }
            var owner = RuntimeProfile == profile ? this : new EnvironmentInstaller(RuntimeProfile, cache, bundle, release, channel);
            var verifiedFiles = new List<string>();
            progress.Report("正在校验并安装启动器 " + target.VersionName + "…");
            owner.Stage(Path.GetDirectoryName(Path.GetDirectoryName(ManagedLauncher)), temp => {
                if (full) ExtractLauncherFullPackage(archive, temp);
                else if (IsSoil) ExtractZipSafely(archive, temp, overwrite: false);
                else ExtractVerifiedArchive(archive, temp);
                var exe = Path.Combine(temp, "current", "XIVLauncherCN.exe");
                if (!(target.Pinned ? (IsSoil ? SoilLauncherReady(exe) : LauncherReady(exe)) : MatchesFullPackage(exe, archive, verifiedFiles)))
                    throw new IOException("启动器校验失败。");
                // The publisher may have updated the tree during download or extraction.
                RejectLauncherRollback();
                CheckLauncherReplacement();
            });
            ResolvedLauncher = ManagedLauncher;
            verifiedLocalLauncher = target.Pinned ? target :
                new LauncherRelease(IsSoil, target.VersionName, target.Digest, payload: PayloadDigest(verifiedFiles));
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
        private static bool MatchesFullPackage(string path, string archive, List<string> verifiedFiles = null)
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
                    string digest;
                    using (var stream = entry.Open()) digest = BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "");
                    if (!Matches(local, digest)) return false;
                    verifiedFiles?.Add(name + "|" + digest);
                    required.Remove(name);
                }
            }
            return required.Count == 0;
        }

        // Derive the saved fingerprint only from authenticated archive entries. If
        // the updater prunes its package, rehash the complete installed payload.
        private static string PayloadDigest(List<string> files)
        {
            files.Sort(StringComparer.Ordinal);
            using (var hash = SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(string.Join("\n", files)))).Replace("-", "");
        }

        private static bool MatchesPortablePayload(string exe, string expected)
        {
            var current = Path.GetDirectoryName(exe);
            var root = Path.GetDirectoryName(current);
            var files = new List<string>();
            void Add(string file)
            {
                RequireOrdinaryPath(file);
                files.Add(file.Substring(root.Length + 1).Replace('\\', '/') + "|" + Hash(file));
            }
            void AddDirectory(string directory)
            {
                RequireOrdinaryPath(directory);
                foreach (var file in Directory.EnumerateFiles(directory)) Add(file);
                foreach (var child in Directory.EnumerateDirectories(directory)) AddDirectory(child);
            }
            AddDirectory(current);
            Add(Path.Combine(root, "Update.exe"));
            var stub = Path.Combine(root, "XIVLauncherCN.exe");
            if (File.Exists(stub)) Add(stub);
            return PayloadDigest(files) == expected;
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
