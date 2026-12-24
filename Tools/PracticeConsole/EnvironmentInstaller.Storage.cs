using System;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.RegularExpressions;

namespace Moniqi.Desktop
{
    internal sealed partial class EnvironmentInstaller
    {
        // Keep preferences and per-channel locations in the Windows user profile. A
        // versioned extraction directory is not a stable home for the launcher.
        private static readonly Lazy<string> ManagedRoot = new Lazy<string>(() =>
            OpenManagedRoot(AppDomain.CurrentDomain.BaseDirectory, DataPath));
        internal static string ManagedDataPath => ManagedRoot.Value;
        private static bool SamePath(string a, string b) => string.Equals(a?.TrimEnd('\\', '/'), b?.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
        private static bool StorageError(Exception error) => error is IOException || error is UnauthorizedAccessException ||
            error is System.Security.SecurityException || error is NotSupportedException || error is InvalidDataException;

        internal static string ResolveManagedRoot(string appDirectory, string localData)
        {
            var volume = Path.GetPathRoot(Path.GetFullPath(appDirectory));
            if (SamePath(volume, Path.GetPathRoot(Path.GetFullPath(localData)))) return Path.GetFullPath(localData);
            return Path.Combine(volume, "MoniqiData", Environment.UserName, "Console");
        }

        // 1.0.4 stages the desktop before it can validate a newer Orange host. Its
        // default download directory can be on a different drive from the new one.
        // Read only the exact receipt package. Never adopt, move or clean the old cache.
        internal static bool PreviousConsoleDownload(string digest, string localData, string[] fixedRoots)
        {
            if (digest == null || !Regex.IsMatch(digest, @"\A[a-fA-F0-9]{64}\z")) return false;
            bool Verified(string parent, string name)
            {
                try
                {
                    RequireOrdinaryPath(parent);
                    var oldCache = Path.Combine(parent, name);
                    var downloads = Path.Combine(oldCache, "downloads");
                    var package = Path.Combine(downloads, digest + ".package");
                    if (!File.Exists(package)) return false;
                    RequireOrdinaryPath(oldCache);
                    RequireOrdinaryPath(downloads);
                    RequireOrdinaryPath(package);
                    return Matches(package, digest);
                }
                catch (Exception error) when (StorageError(error)) { return false; }
            }
            return Verified(localData, "Cache") || fixedRoots.Any(root =>
                Verified(Path.Combine(root, "MoniqiCache"), Environment.UserName));
        }

        private bool HasConsoleDownload(ReleaseInfo before, ReleaseInfo selected)
        {
            var digest = selected.consoleZipHash;
            if (Matches(Path.Combine(cache, digest + ".package"), digest)) return true;
            if (before.version != "1.0.4.0" || selected.version != "1.0.5.0" ||
                !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("MONIQI_CACHE_ROOT")) ||
                !SamePath(cache, DownloadsPath)) return false;
            try
            {
                var fixedRoots = DriveInfo.GetDrives().Where(drive => {
                    try { return drive.DriveType == DriveType.Fixed && drive.IsReady; }
                    catch (Exception error) when (StorageError(error)) { return false; }
                }).Select(drive => drive.Name).ToArray();
                return PreviousConsoleDownload(digest, DataPath, fixedRoots);
            }
            catch (Exception error) when (StorageError(error)) { return false; }
        }

        private static string OpenManagedRoot(string appDirectory, string localData)
        {
            var preferred = ResolveManagedRoot(appDirectory, localData);
            try
            {
                Directory.CreateDirectory(localData);
                if (SamePath(preferred, localData)) return localData;
                // A restricted volume root may have forced a previous extraction to use
                // its own writable directory. Reuse that private tree across upgrades.
                foreach (var name in new[] { "PracticeClient", "PracticeClient-Soil", "LocalWorld" })
                {
                    var previous = RecordedRoot(localData, name);
                    if (previous != null && SamePath(Path.GetPathRoot(previous), Path.GetPathRoot(preferred)) &&
                        Directory.Exists(previous)) return OpenPrivateRoot(previous);
                }
                return OpenPrivateRootOrFallback(preferred, appDirectory);
            }
            catch (Exception error) when (StorageError(error))
            {
                throw new IOException("无法创建个人练习目录。请将塔塔露解压到有写入权限和足够空间的 NTFS 目录，并检查用户目录权限。", error);
            }
        }

        private static string OpenPrivateRootOrFallback(string preferred, string appDirectory)
        {
            try { return OpenPrivateRoot(preferred); }
            catch (Exception error) when (StorageError(error))
            {
                // A different Windows account may already own the same user name.
                return OpenPrivateRoot(Path.Combine(appDirectory, "MoniqiData", WindowsIdentity.GetCurrent().User.Value, "Console"));
            }
        }

        private static void CheckPrivateRoot(string root)
        {
            var user = Path.GetDirectoryName(root);
            RequireOrdinaryPath(Path.GetDirectoryName(user));
            RequireOrdinaryPath(user);
            RequireOrdinaryPath(root);
            var identity = WindowsIdentity.GetCurrent().User;
            bool Trusted(SecurityIdentifier sid) => identity.Equals(sid) || sid.IsWellKnown(WellKnownSidType.LocalSystemSid) ||
                sid.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid);
            foreach (var path in new[] { user, root })
            {
                if (!Directory.Exists(path)) continue;
                var access = Directory.GetAccessControl(path);
                if ((path == user && !access.AreAccessRulesProtected) || !Trusted((SecurityIdentifier)access.GetOwner(typeof(SecurityIdentifier))) ||
                    access.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().Any(rule =>
                        rule.AccessControlType == AccessControlType.Allow && !Trusted((SecurityIdentifier)rule.IdentityReference)))
                    throw new IOException("练习数据目录不属于当前用户或对其他用户开放。请检查该目录的权限。");
            }
        }

        private static string OpenPrivateRoot(string root)
        {
            var user = Path.GetDirectoryName(root);
            var parent = Path.GetDirectoryName(user);
            RequireOrdinaryPath(parent);
            Directory.CreateDirectory(parent);
            RequireOrdinaryPath(user);
            if (!Directory.Exists(user))
            {
                var identity = WindowsIdentity.GetCurrent().User;
                var access = new DirectorySecurity();
                access.SetAccessRuleProtection(true, false);
                access.SetOwner(identity);
                foreach (var sid in new[] { identity, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                    new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null) })
                    access.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl,
                        InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
                Directory.CreateDirectory(user, access);
            }
            CheckPrivateRoot(root);
            Directory.CreateDirectory(root);
            CheckPrivateRoot(root);
            ProbeWritableDirectory(root);
            return root;
        }

        private static string RecordedRoot(string localData, string name)
        {
            var marker = Path.Combine(localData, name + ".location");
            if (!File.Exists(marker)) return null;
            RequireOrdinaryPath(marker);
            if (new FileInfo(marker).Length > 4096) return null;
            var root = File.ReadAllText(marker).Trim();
            if (SamePath(root, localData)) return localData;
            // Never use a settings file to import an arbitrary directory or network path.
            if (!Regex.IsMatch(root, @"\A[A-Za-z]:\\") || root.IndexOfAny(Path.GetInvalidPathChars()) >= 0 ||
                root.IndexOf(':', 2) >= 0 || !SamePath(Path.GetFullPath(root), root)) return null;
            return root.EndsWith(Path.Combine("\\MoniqiData", Environment.UserName, "Console"), StringComparison.OrdinalIgnoreCase) ||
                root.EndsWith(Path.Combine("\\MoniqiData", WindowsIdentity.GetCurrent().User.Value, "Console"), StringComparison.OrdinalIgnoreCase)
                ? root : null;
        }

        private static string ManagedName(PracticeChannel channel) => channel == PracticeChannel.Soil ? "PracticeClient-Soil" : "PracticeClient";

        private static void RecordRoot(string marker, string root)
        {
            RequireOrdinaryPath(marker);
            var temp = marker + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, root);
                if (File.Exists(marker)) File.Replace(temp, marker, null);
                else File.Move(temp, marker);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        // News and game detection can inspect an earlier release before the first
        // login. Never direct a writer to this read-only fallback.
        internal static string ProfileForInspection(PracticeChannel channel)
        {
            var active = ProfileFor(channel);
            if (Directory.Exists(active)) return active;
            var name = ManagedName(channel);
            var previous = RecordedRoot(DataPath, name) ?? DataPath;
            if (SamePath(previous, ManagedDataPath)) return active;
            if (!SamePath(previous, DataPath)) CheckPrivateRoot(previous);
            var old = Path.Combine(previous, name);
            RequireOrdinaryPath(old);
            return Directory.Exists(old) ? old : active;
        }

        // Only an explicit login/install needs to copy an environment. Do not copy gigabytes
        // on the UI thread, on a news poll, or because the other channel was selected.
        internal static void PrepareManagedProfile(string localData, string managedRoot, string name, IProgress<string> progress)
        {
            if (name != "PracticeClient" && name != "PracticeClient-Soil" && name != "LocalWorld") throw new ArgumentException(nameof(name));
            Directory.CreateDirectory(localData);
            var destination = Path.Combine(managedRoot, name);
            var marker = Path.Combine(localData, name + ".location");
            using (var gate = new FileStream(marker + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                RequireOrdinaryPath(destination);
                // The per-profile lock excludes a live import for this account.
                if (Directory.Exists(managedRoot))
                    TryCleanup(() => PruneStaging(managedRoot, ".profile-" + name + "-"));
                var previous = RecordedRoot(localData, name);
                if (!Directory.Exists(destination))
                {
                    var sourceRoot = previous ?? localData;
                    if (!SamePath(sourceRoot, managedRoot))
                    {
                        var source = Path.Combine(sourceRoot, name);
                        if (Directory.Exists(source))
                        {
                            if (!SamePath(sourceRoot, localData)) CheckPrivateRoot(sourceRoot);
                            progress?.Report("正在迁移已有练习环境和设置，请稍候…");
                            ImportManagedProfile(source, destination);
                            if (name != "LocalWorld") RecordRoot(Path.Combine(localData, name + ".previous.location"), sourceRoot);
                        }
                        else if (previous != null)
                            progress?.Report("找不到上次的练习目录，正在当前盘准备新环境。原盘数据将保留。");
                    }
                    Directory.CreateDirectory(destination);
                }
                ProbeWritableDirectory(destination);
                if (!SamePath(previous, managedRoot)) RecordRoot(marker, managedRoot);
            }
        }

        internal static void ImportManagedProfile(string source, string destination)
        {
            if (Directory.Exists(destination) || !Directory.Exists(source)) return;
            RequireOrdinaryPath(source);
            var parent = Directory.CreateDirectory(Path.GetDirectoryName(destination)).FullName;
            var stage = Child(parent, ".profile-" + Path.GetFileName(destination) + "-" + Guid.NewGuid().ToString("N"));
            void CopyTree(string input, string output)
            {
                Directory.CreateDirectory(output);
                foreach (var path in Directory.EnumerateFileSystemEntries(input))
                {
                    var name = Path.GetFileName(path);
                    var attrs = File.GetAttributes(path);
                    if ((attrs & FileAttributes.ReparsePoint) != 0) continue;
                    if (SamePath(input, source) && (SamePath(name, "patches") || SamePath(name, "launch.lock") ||
                        name.EndsWith(".log", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".dmp", StringComparison.OrdinalIgnoreCase))) continue;
                    if (SamePath(input, Path.Combine(source, "moniqi-install")) &&
                        (!Regex.IsMatch(name, @"\Aframework-[a-fA-F0-9]{64}\.dat\z") || (attrs & FileAttributes.Directory) != 0 || new FileInfo(path).Length > 8192)) continue;
                    var target = Child(output, name);
                    if ((attrs & FileAttributes.Directory) != 0) CopyTree(path, target);
                    else File.Copy(path, target);
                }
            }
            try
            {
                CopyTree(source, stage);
                Directory.Move(stage, destination);
            }
            catch (Exception error) when (StorageError(error))
            {
                throw new IOException("练习环境迁移未完成，原目录已保留。请检查可用空间、目录权限和正在使用的文件后重试。", error);
            }
            finally { if (Directory.Exists(stage)) TryCleanup(() => DeleteOrdinaryTree(stage)); }
        }

        private static bool NeedsManagedPatchPath(string root, string current, string name)
        {
            if (string.IsNullOrWhiteSpace(current)) return true;
            if (!SamePath(Path.GetFileName(root), name) || SamePath(current, Path.Combine(root, "patches"))) return false;
            if (SamePath(current, Path.Combine(DataPath, name, "patches"))) return true;
            if (!Regex.IsMatch(current, @"\A[A-Za-z]:\\")) return false;
            var volume = Path.GetPathRoot(current);
            return SamePath(current, Path.Combine(volume, "MoniqiCache", Environment.UserName, "patches")) ||
                new[] { Environment.UserName, WindowsIdentity.GetCurrent().User.Value }.Any(user =>
                    current.TrimEnd('\\').EndsWith(Path.Combine("\\MoniqiData", user, "Console", name, "patches"), StringComparison.OrdinalIgnoreCase));
        }
    }
}
