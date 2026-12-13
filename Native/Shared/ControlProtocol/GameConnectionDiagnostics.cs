using System;
using System.Diagnostics;
using System.IO;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace Moniqi.Control.Transport
{
    public sealed class GameConnectionDiagnosis
    {
        public string Code, Title, Detail;
        public int ProcessId;
        public bool CanLoadFramework, CanElevate;
    }

    public static class GameConnectionDiagnostics
    {
        public static GameConnectionDiagnosis Evaluate(int gameCount, int processId, bool inspected, bool frameworkLoaded)
        {
            if (gameCount == 0) return new GameConnectionDiagnosis { Code = "game-missing", Title = "游戏尚未启动",
                Detail = "请先启动 FF14；进入游戏后再连接。控制台不能独立运行副本。" };
            if (gameCount != 1) return new GameConnectionDiagnosis { Code = "multiple-games", Title = "检测到多个游戏客户端",
                Detail = "请保留一个需要连接的 FF14 客户端，再检查连接，避免连接到其他客户端。" };
            if (!inspected) return new GameConnectionDiagnosis { Code = "inspection-denied", Title = "无法读取游戏加载状态",
                ProcessId = processId, CanElevate = true,
                Detail = "游戏与控制台可能权限不同。可用管理员权限重新打开控制台再检查；当前不能断言卫月未加载。" };
            if (!frameworkLoaded) return new GameConnectionDiagnosis { Code = "framework-missing", Title = "游戏已启动，卫月尚未加载",
                ProcessId = processId, CanLoadFramework = true,
                Detail = "点击“加载卫月并连接”，使用项目现有加载器检查版本并加载卫月与模拟器插件。Windows 可能请求管理员授权。" };
            return new GameConnectionDiagnosis { Code = "bridge-unavailable", Title = "卫月已加载，模拟器尚未连接",
                ProcessId = processId,
                Detail = "请在卫月插件管理器检查 Moniqi.Practice 是否启用及有无加载错误，再点击“重新连接”。不会重复加载卫月。" };
        }

        public static GameConnectionDiagnosis Inspect()
        {
            try
            {
                var games = FindGames();
                if (games.Count != 1) return Evaluate(games.Count, 0, false, false);
                return InspectModules(games[0]);
            }
            catch (Exception e)
            {
                return new GameConnectionDiagnosis { Code = "inspection-error", Title = "连接检查未完成", Detail = e.Message };
            }
        }

        static List<int> FindGames()
        {
            var snapshot = CreateToolhelp32Snapshot(2, 0);
            if (snapshot == new IntPtr(-1)) throw new Win32Exception(Marshal.GetLastWin32Error());
            try
            {
                var games = new List<int>();
                var entry = new ProcessEntry { Size = (uint)Marshal.SizeOf(typeof(ProcessEntry)) };
                var found = Process32FirstW(snapshot, ref entry);
                while (found)
                {
                    if (string.Equals(entry.Exe, "ffxiv_dx11.exe", StringComparison.OrdinalIgnoreCase)) games.Add((int)entry.ProcessId);
                    found = Process32NextW(snapshot, ref entry);
                }
                if (Marshal.GetLastWin32Error() != 18) throw new Win32Exception(Marshal.GetLastWin32Error());
                return games;
            }
            finally { CloseHandle(snapshot); }
        }

        static GameConnectionDiagnosis InspectModules(int processId)
        {
            var snapshot = CreateToolhelp32Snapshot(0x18, (uint)processId);
            if (snapshot == new IntPtr(-1)) return Evaluate(1, processId, false, false);
            try
            {
                var entry = new ModuleEntry { Size = (uint)Marshal.SizeOf(typeof(ModuleEntry)) };
                var game = false; var kernel = false; var framework = false;
                var found = Module32FirstW(snapshot, ref entry);
                while (found)
                {
                    game |= string.Equals(entry.Name, "ffxiv_dx11.exe", StringComparison.OrdinalIgnoreCase);
                    kernel |= string.Equals(entry.Name, "kernel32.dll", StringComparison.OrdinalIgnoreCase);
                    framework |= string.Equals(entry.Name, "Dalamud.Boot.dll", StringComparison.OrdinalIgnoreCase);
                    found = Module32NextW(snapshot, ref entry);
                }
                return Evaluate(1, processId, game && kernel && Marshal.GetLastWin32Error() == 18, framework);
            }
            finally { CloseHandle(snapshot); }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct ProcessEntry
        {
            public uint Size, Usage, ProcessId;
            public UIntPtr Heap;
            public uint ModuleId, Threads, ParentId;
            public int Priority;
            public uint Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Exe;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct ModuleEntry
        {
            public uint Size, ModuleId, ProcessId, GlobalUsage, ProcessUsage;
            public IntPtr Base;
            public uint BaseSize;
            public IntPtr Module;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Path;
        }

        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool Process32FirstW(IntPtr snapshot, ref ProcessEntry entry);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool Process32NextW(IntPtr snapshot, ref ProcessEntry entry);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool Module32FirstW(IntPtr snapshot, ref ModuleEntry entry);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool Module32NextW(IntPtr snapshot, ref ModuleEntry entry);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);

        public static string FindWorkspace(string consoleDirectory)
        {
            var directory = new DirectoryInfo(Path.GetFullPath(consoleDirectory));
            for (var i = 0; directory != null && i < 6; i++, directory = directory.Parent)
                if (File.Exists(Path.Combine(directory.FullName, "Native", "start-online-cn.ps1"))) return directory.FullName;
            throw new FileNotFoundException("找不到项目卫月加载器。请从项目内的“启动模拟器.cmd”启动控制台。");
        }

        public static Process StartFrameworkLoader(string workspace, int processId)
        {
            var script = Path.Combine(workspace, "Native", "start-online-cn.ps1");
            if (!File.Exists(script) || processId <= 0) throw new InvalidOperationException("加载器或游戏进程无效，请重新检查连接。");
            return Process.Start(new ProcessStartInfo {
                FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe"),
                Arguments = "-NoProfile -ExecutionPolicy RemoteSigned -File \"" + script + "\" -GameProcessId " + processId + " -IncludePractice -Execute",
                WorkingDirectory = workspace, UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden
            });
        }
    }
}
