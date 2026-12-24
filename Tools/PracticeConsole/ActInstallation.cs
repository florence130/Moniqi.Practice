using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Moniqi.Desktop
{
    internal static class ActInstallation
    {
        // An inaccessible or elevated ACT can still save over its settings when it exits.
        // Be conservative even if its executable path could not be determined.
        internal static bool InUse() => Busy(false) || Busy(true);
        internal static bool Busy(bool cafe)
        {
            foreach (string name in cafe ? new[] { "CafeACT" } : new[] { "Advanced Combat Tracker", "点我启动ACT" })
            {
                var processes = Process.GetProcessesByName(name);
                foreach (var process in processes) process.Dispose();
                if (processes.Length != 0) return true;
            }
            return false;
        }

        // MainModule requires more access than reading an executable path, particularly
        // when ACT and the desktop have different elevation or bitness.
        [DllImport("kernel32.dll")]
        private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int id);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern bool QueryFullProcessImageName(SafeProcessHandle handle, uint flags, StringBuilder path, ref int length);

        [DllImport("iphlpapi.dll")]
        private static extern uint GetExtendedTcpTable(IntPtr table, ref int bytes, bool order, int family, int tableClass, int reserved);

        // Both distributions default to 10501. Verify only the selected loopback listener
        // before opening a fallback socket. An endpoint saved in a file may belong to the other ACT.
        internal static bool OwnsEndpoint(string address, bool cafe, string root)
        {
            if (!OverlayConnection.TryEndpoint(address, out var uri)) return false;
            bool ipv6 = uri.HostNameType == UriHostNameType.IPv6;
            int bytes = 0, family = ipv6 ? 23 : 2, size = ipv6 ? 56 : 24;
            const int listeners = 3; // TCP_TABLE_OWNER_PID_LISTENER
            if (GetExtendedTcpTable(IntPtr.Zero, ref bytes, false, family, listeners, 0) != 122 || bytes < 4 || bytes > 8388608) return false;
            var buffer = Marshal.AllocHGlobal(bytes);
            try
            {
                if (GetExtendedTcpTable(buffer, ref bytes, false, family, listeners, 0) != 0) return false;
                int count = Marshal.ReadInt32(buffer);
                if (count < 0 || count > (bytes - 4) / size) return false;
                for (int i = 0; i < count; ++i)
                {
                    var row = IntPtr.Add(buffer, 4 + i * size);
                    int offset = ipv6 ? 20 : 8;
                    if (Marshal.ReadByte(row, offset) * 256 + Marshal.ReadByte(row, offset + 1) != uri.Port) continue;
                    var ip = new byte[ipv6 ? 16 : 4];
                    Marshal.Copy(IntPtr.Add(row, ipv6 ? 0 : 4), ip, 0, ip.Length);
                    var local = new System.Net.IPAddress(ip);
                    if (!System.Net.IPAddress.IsLoopback(local) && !local.Equals(ipv6 ? System.Net.IPAddress.IPv6Any : System.Net.IPAddress.Any)) continue;
                    int pid = Marshal.ReadInt32(row, size - 4);
                    using var owner = Process.GetProcessById(pid);
                    using var current = Process.GetCurrentProcess();
                    if (owner.SessionId != current.SessionId || !string.Equals(owner.ProcessName, cafe ? "CafeACT" : "Advanced Combat Tracker", StringComparison.OrdinalIgnoreCase)) return false;
                    using var handle = OpenProcess(0x1000, false, pid);
                    int length = 32768;
                    var path = new StringBuilder(length);
                    if (handle.IsInvalid || !QueryFullProcessImageName(handle, 0, path, ref length)) return false;
                    var folder = Path.GetDirectoryName(path.ToString());
                    return string.IsNullOrEmpty(root) ? PracticeActSetup.Matches(folder, cafe) :
                        string.Equals(root, folder, StringComparison.OrdinalIgnoreCase);
                }
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException) { }
            finally { Marshal.FreeHGlobal(buffer); }
            return false;
        }

        internal static string[] Running()
        {
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using var current = Process.GetCurrentProcess();
            foreach (var name in new[] { "Advanced Combat Tracker", "CafeACT" })
            foreach (var process in Process.GetProcessesByName(name))
            using (process)
            {
                try
                {
                    if (process.SessionId != current.SessionId) continue;
                    using var handle = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, process.Id);
                    int size = 32768;
                    var path = new StringBuilder(size);
                    if (handle.IsInvalid || !QueryFullProcessImageName(handle, 0, path, ref size)) continue;
                    var file = path.ToString();
                    if (string.Equals(Path.GetFileNameWithoutExtension(file), name, StringComparison.OrdinalIgnoreCase) &&
                        !new Uri(file).IsUnc) paths.Add(Path.GetDirectoryName(file));
                }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or ArgumentException)
                { /* ACT may have closed during enumeration. */ }
            }
            return new List<string>(paths).ToArray();
        }

        internal static string DataRoot(string root, bool cafe) => string.IsNullOrWhiteSpace(root) ? null :
            cafe ? Path.Combine(root, @"AppData\Advanced Combat Tracker") : root;

        internal static string[] Candidates(string remembered) => Find(remembered, false);
        internal static string[] Find(string remembered, bool cafe)
        {
            var active = Running().Where(p => PracticeActSetup.Matches(p, cafe)).ToArray();
            if (active.Length != 0 || Busy(cafe)) return active;
            if (PracticeActSetup.Matches(remembered, cafe)) return new[] { remembered };
            return Shortcuts(new[] { Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory) }, cafe);
        }

        // Only after an explicit connection request. Read the target of a named local shortcut
        // without running it, resolving arguments, or scanning the user's drive for installations.
        internal static string[] FromShortcuts(string[] desktops) => Shortcuts(desktops, false);
        private static string[] Shortcuts(string[] desktops, bool cafe)
        {
            var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            object shell = null;
            try
            {
                foreach (var desktop in desktops.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    if (string.IsNullOrEmpty(desktop) || desktop.Length < 3 || desktop[1] != ':' ||
                        new DriveInfo(desktop.Substring(0, 3)).DriveType != DriveType.Fixed || !Directory.Exists(desktop)) continue;
                    foreach (var path in Directory.EnumerateFiles(desktop, "*.lnk", SearchOption.TopDirectoryOnly))
                    {
                        string name = Path.GetFileNameWithoutExtension(path);
                        if (name.IndexOf(cafe ? "咖啡" : "呆萌", StringComparison.OrdinalIgnoreCase) < 0 &&
                            name.IndexOf("ACT", StringComparison.OrdinalIgnoreCase) < 0 &&
                            name.IndexOf("Advanced Combat Tracker", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        object link = null;
                        try
                        {
                            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) continue;
                            shell ??= Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                            link = ((dynamic)shell).CreateShortcut(path);
                            string target = ((dynamic)link).TargetPath;
                            if (cafe ? !string.Equals(Path.GetFileName(target), "CafeACT.exe", StringComparison.OrdinalIgnoreCase) : !IsActExecutable(target)) continue;
                            string root = Path.GetDirectoryName(target);
                            if (PracticeActSetup.Matches(root, cafe) && File.Exists(target)) candidates.Add(root);
                        }
                        catch (Exception ex) when (ex is not OutOfMemoryException) { /* Broken shortcut. */ }
                        finally { if (link != null) Marshal.FinalReleaseComObject(link); }
                    }
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { return Array.Empty<string>(); }
            finally { if (shell != null) Marshal.FinalReleaseComObject(shell); }
            return candidates.ToArray();
        }

        internal static bool IsActExecutable(string path) =>
            string.Equals(Path.GetFileName(path), "Advanced Combat Tracker.exe", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(Path.GetFileName(path), "点我启动ACT.exe", StringComparison.OrdinalIgnoreCase);

        internal static IEnumerable<string> Configurations(string[] roots)
        {
            foreach (var root in roots) yield return Path.Combine(root, "Config");
            var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (!string.IsNullOrEmpty(roaming)) yield return Path.Combine(roaming, "Advanced Combat Tracker", "Config");
        }
    }
}
