using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using FILETIME = System.Runtime.InteropServices.ComTypes.FILETIME;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;
using Moniqi.Control.Protocol;

namespace Moniqi.Desktop
{
    internal static class GameConnection
    {
        // ProcessInfo in the .NET diagnostic IPC protocol returns the PID followed by the runtime cookie.
        static readonly byte[] Header = Encoding.ASCII.GetBytes("DOTNET_IPC_V1\0");
        [StructLayout(LayoutKind.Sequential)]
        struct FileInfoByHandle
        {
            public uint Attributes;
            public FILETIME Created, Accessed, Written;
            public uint Volume, SizeHigh, SizeLow, Links, IndexHigh, IndexLow;
        }
        [DllImport("kernel32.dll", SetLastError=true)]
        static extern bool GetFileInformationByHandle(SafeFileHandle file, out FileInfoByHandle info);
        [DllImport("kernel32.dll", SetLastError=true)]
        static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint pid);

        static FileInfoByHandle Identity(string path)
        {
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (!GetFileInformationByHandle(file.SafeFileHandle, out var info)) throw new Win32Exception();
                return info;
            }
        }
        static bool IsUnavailable(Exception e) => e is IOException || e is UnauthorizedAccessException || e is Win32Exception ||
            e is OperationCanceledException || e is InvalidOperationException || e is TimeoutException || e is ArgumentException || e is NotSupportedException;

        internal sealed class Instance
        {
            public int Id;
            public DateTime Started;
            public override string ToString() => $"{Started:HH:mm:ss} 启动 · PID {Id}";
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool WaitNamedPipe(string name, uint milliseconds);
        // ERROR_FILE_NOT_FOUND means the plugin has not published this endpoint yet.
        // A busy pipe still exists. Let Connect report access and other real errors.
        internal static bool HasPipe(string name) =>
            WaitNamedPipe(@"\\.\pipe\" + name, 1) || Marshal.GetLastWin32Error() != 2;
        internal static bool HasScopedPipe(int pid) => HasPipe(ControlContract.ProcessPipe(pid));

        internal static string SelectPipe(int pid, bool trySharedFirst)
        {
            var scoped = ControlContract.ProcessPipe(pid);
            var shared = ControlContract.PipeName;
            if (trySharedFirst && HasPipe(shared)) return shared;
            if (HasPipe(scoped)) return scoped;
            return !trySharedFirst && HasPipe(shared) ? shared : null;
        }
        internal static bool OwnsPipe(NamedPipeClientStream pipe, Instance game)
        {
            if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var owner) || owner != game.Id) return false;
            try { using (var process = Process.GetProcessById(game.Id)) return process.StartTime == game.Started; }
            catch (Exception ex) when (IsUnavailable(ex)) { return false; }
        }
        internal static Instance[] Find(string selectedGame)
        {
            var processes = Process.GetProcessesByName("ffxiv_dx11");
            try
            {
                var matches = new System.Collections.Generic.List<Instance>();
                var selected = string.IsNullOrWhiteSpace(selectedGame) ? (FileInfoByHandle?)null : Identity(selectedGame);
                foreach (var process in processes)
                {
                    if (selected.HasValue)
                    {
                        FileInfoByHandle actual;
                        try { actual = Identity(process.MainModule.FileName); }
                        catch (Exception ex) when (IsUnavailable(ex)) { continue; }
                        var wanted = selected.Value;
                        if (wanted.Volume != actual.Volume || wanted.IndexHigh != actual.IndexHigh || wanted.IndexLow != actual.IndexLow) continue;
                    }
                    try { matches.Add(new Instance { Id = process.Id, Started = process.StartTime }); }
                    catch (Exception ex) when (IsUnavailable(ex)) { }
                }
                return matches.OrderBy(game => game.Started).ToArray();
            }
            catch (Exception ex) when (IsUnavailable(ex)) { return new Instance[0]; }
            finally { foreach (var process in processes) process.Dispose(); }
        }
        internal static async Task<int> Check(Instance match)
        {
            try
            {
                using (var timeout = new CancellationTokenSource(1200))
                using (var pipe = new NamedPipeClientStream(".", "dotnet-diagnostic-" + match.Id, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification))
                using (timeout.Token.Register(pipe.Dispose))
                {
                    await pipe.ConnectAsync(800, timeout.Token).ConfigureAwait(false);
                    if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var owner) || owner != match.Id) return 0;
                    var request = new byte[20];
                    Array.Copy(Header, request, Header.Length);
                    request[14] = 20; // packet size
                    request[16] = 4;  // Process command set, GetProcessInfo (0)
                    await pipe.WriteAsync(request, 0, request.Length, timeout.Token).ConfigureAwait(false);
                    var reply = new byte[44];
                    int used = 0;
                    while (used < reply.Length)
                    {
                        int count = await pipe.ReadAsync(reply, used, reply.Length - used, timeout.Token).ConfigureAwait(false);
                        if (count == 0) return 0;
                        used += count;
                    }
                    if (Header.SequenceEqual(reply.Take(Header.Length)) && BitConverter.ToUInt16(reply, 14) >= used &&
                        reply[16] == 0xff && reply[17] == 0 && BitConverter.ToInt64(reply, 20) == match.Id &&
                        reply.Skip(28).Any(b => b != 0) && OwnsPipe(pipe, match)) return match.Id;
                    return 0;
                }
            }
            catch (Exception ex) when (IsUnavailable(ex)) { return 0; }
        }
    }
}
