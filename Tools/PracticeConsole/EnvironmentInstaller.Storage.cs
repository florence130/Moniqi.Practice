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
        // Inspection must not create a storage tree. A previous profile is a picker
        // suggestion, never consent to start writing to a different drive.
        private static readonly Lazy<string> StoredRoot = new Lazy<string>(() => ReadStorageChoice(DataPath));
        private static volatile string selectedRoot;
        private static string StorageChoice => selectedRoot ?? StoredRoot.Value;
        internal static bool HasStorageChoice => StorageChoice != null;
        internal static string ManagedDataPath => StorageChoice ?? ResolveManagedRoot(SuggestStorageFolder(DataPath,
            Path.GetDirectoryName(CurrentConsoleExecutablePath())));
        internal static string StorageFolder => StorageParent(ManagedDataPath);
        private static string StorageParent(string root) =>
            Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(root)));

        private static string ReadStorageChoice(string localData)
        {
            try
            {
                var root = RecordedRoot(localData, "Storage");
                return SamePath(root, localData) ? null : root;
            }
            catch (Exception ex) when (StorageError(ex) || ex is ArgumentException) { return null; }
        }

        private static string SuggestStorageFolder(string localData, string appDirectory)
        {
            foreach (var name in new[] { "PracticeClient", "PracticeClient-Soil", "LocalWorld" })
            {
                try
                {
                    var old = RecordedRoot(localData, name);
                    if (old != null && !SamePath(old, localData) && Directory.Exists(old)) return StorageParent(old);
                }
                catch (Exception ex) when (StorageError(ex) || ex is ArgumentException) { }
            }
            return appDirectory;
        }

        internal static string ChooseStorage(string folder, string localData)
        {
            if (!Regex.IsMatch(folder ?? "", @"\A[A-Za-z]:[\\/]") || !Directory.Exists(folder))
                throw new IOException("请选择本机已有且可写的文件夹。");
            var parent = new DirectoryInfo(folder);
            if (SamePath(parent.Name, "MoniqiData")) parent = parent.Parent;
            for (var part = parent; part != null; part = part.Parent)
            {
                if (SamePath(part.Name, "MoniqiData"))
                    throw new IOException("请选择 MoniqiData 本身或其上级文件夹，不能将数据目录放在旧副本里面。");
                RequireOrdinaryPath(part.FullName);
            }
            var root = OpenManagedRoot(parent.FullName, localData);
            SelectWritableCache(Path.Combine(root, "Cache"));
            RecordRoot(Path.Combine(localData, "Storage.location"), root);
            return root;
        }

        internal static void SelectStorageFolder(string folder) => selectedRoot = ChooseStorage(folder, DataPath);

        private static void PrepareStorage()
        {
            var root = StorageChoice;
            if (root == null || !SamePath(root, ReadStorageChoice(DataPath)) || !Directory.Exists(StorageParent(root)))
                throw new IOException("下载位置未选择、已更改或无法访问，请在「环境设置」中重新选择文件夹。");
            try
            {
                OpenPrivateRoot(root);
                var temp = Path.Combine(SelectWritableCache(Path.Combine(root, "Cache")), "temp");
                Environment.SetEnvironmentVariable("TEMP", temp);
                Environment.SetEnvironmentVariable("TMP", temp);
            }
            catch (Exception error) when (StorageError(error))
            {
                throw new IOException("无法写入已选下载位置，请检查目录权限和剩余空间，或在「环境设置」中重新选择。", error);
            }
        }
        private static bool SamePath(string a, string b) => string.Equals(a?.TrimEnd('\\', '/'), b?.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
        private static bool StorageError(Exception error) => error is IOException || error is UnauthorizedAccessException ||
            error is System.Security.SecurityException || error is NotSupportedException || error is InvalidDataException;

        internal static string ResolveManagedRoot(string appDirectory) =>
            Path.Combine(Path.GetFullPath(appDirectory), "MoniqiData", Environment.UserName, "Console");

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
            // A fresh extraction alone is insufficient. Require the cached target EXE
            // and the complete indexed installation when no Windows ZIP was fetched.
            if (selected.consoleFiles != null && Matches(Path.Combine(cache, selected.consoleHash + ".package"), selected.consoleHash) &&
                selected.consoleFiles.All(file => Matches(Child(bundle, file.Key), file.Value))) return true;
            if (!SamePath(cache, DownloadsPath)) return false;
            // The previous desktop may have staged the verified bundle in its own folder.
            if (PreviousPackage(digest) != null) return true;
            if (before.version != "1.0.4.0" || selected.version != "1.0.5.0") return false;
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
            try
            {
                Directory.CreateDirectory(localData);
                // A recorded location is an import source, even on the same drive.
                return OpenPrivateRootOrFallback(ResolveManagedRoot(appDirectory), appDirectory);
            }
            catch (Exception error) when (StorageError(error))
            {
                throw new IOException("无法创建个人练习目录。请选择有写入权限和足够空间的 NTFS 文件夹，并检查用户目录权限。", error);
            }
        }

        private static string OpenPrivateRootOrFallback(string preferred, string appDirectory)
        {
            var alternate = Path.Combine(appDirectory, "MoniqiData", WindowsIdentity.GetCurrent().User.Value, "Console");
            if (!Directory.Exists(preferred) && Directory.Exists(alternate)) return OpenPrivateRoot(alternate);
            try { return OpenPrivateRoot(preferred); }
            catch (Exception error) when (StorageError(error))
            {
                // A different Windows account may already own the same user name.
                return OpenPrivateRoot(alternate);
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

        // The old cache stays read-only. During inspection the active marker still
        // points there. Once the profile is imported, use the migration receipt.
        private static string PreviousDownloads(string localData, string managedRoot, string name)
        {
            try
            {
                var root = RecordedRoot(localData, name);
                if (SamePath(root, managedRoot)) root = RecordedRoot(localData, name + ".previous");
                if (root == null || SamePath(root, managedRoot)) return null;
                if (!SamePath(root, localData)) CheckPrivateRoot(root);
                RequireOrdinaryPath(root);
                var oldCache = Path.Combine(root, "Cache");
                var downloads = Path.Combine(oldCache, "downloads");
                RequireOrdinaryPath(oldCache);
                RequireOrdinaryPath(downloads);
                return Directory.Exists(downloads) ? downloads : null;
            }
            catch (Exception error) when (StorageError(error)) { return null; }
        }

        private string PreviousPackage(string digest)
        {
            if (!IsLiveConsoleBundle || !Regex.IsMatch(digest ?? "", @"\A[a-fA-F0-9]{64}\z")) return null;
            var downloads = PreviousDownloads(DataPath, ManagedDataPath, ManagedName(channel));
            if (downloads == null) return null;
            var package = Path.Combine(downloads, digest + ".package");
            try
            {
                RequireOrdinaryPath(package);
                return Matches(package, digest) ? package : null;
            }
            catch (Exception error) when (StorageError(error)) { return null; }
        }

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
                {
                    TryCleanup(() => PruneStaging(managedRoot, ".profile-" + name + "-"));
                    TryCleanup(() => PruneStagingWithSuffix(managedRoot, ProfileStagePrefix(name), 16));
                }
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
                            progress?.Report("找不到上次的练习目录，正在所选位置准备新环境。原目录数据将保留。");
                    }
                    Directory.CreateDirectory(destination);
                }
                ProbeWritableDirectory(destination);
                if (!SamePath(previous, managedRoot)) RecordRoot(marker, managedRoot);
            }
        }

        // Keep staging names short enough for deeply nested plugin settings on .NET Framework.
        private static string ProfileStagePrefix(string name) =>
            name == "PracticeClient" ? ".pb-" : name == "PracticeClient-Soil" ? ".ps-" : ".pw-";

        internal static void ImportManagedProfile(string source, string destination)
        {
            if (Directory.Exists(destination) || !Directory.Exists(source)) return;
            RequireOrdinaryPath(source);
            if (Path.GetFullPath(destination).StartsWith(Path.GetFullPath(source).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
                throw new IOException("请选择原练习环境之外的下载位置，再重试迁移。");
            var parent = Directory.CreateDirectory(Path.GetDirectoryName(destination)).FullName;
            var stage = Child(parent, ProfileStagePrefix(Path.GetFileName(destination)) + Guid.NewGuid().ToString("N").Substring(0, 16));
            if (Directory.Exists(stage)) throw new IOException("练习环境迁移临时目录已存在，请重试。");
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
            catch (IOException error) when ((error.HResult & 0xffff) == 112 || (error.HResult & 0xffff) == 39)
            {
                throw new IOException("所选磁盘空间不足，原练习环境已保留。请腾出空间或另选下载位置。", error);
            }
            catch (PathTooLongException error)
            {
                throw new IOException("迁移后的文件路径太长，原练习环境已保留。请选择路径较短的下载位置。", error);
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
