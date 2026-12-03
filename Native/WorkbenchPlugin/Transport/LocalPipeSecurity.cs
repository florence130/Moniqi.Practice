#nullable enable
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace Moniqi.Workbench.Plugin.Transport;

public static class LocalPipeSecurity
{
    public static NamedPipeServerStream Create(string name)
    {
        // WRITE_DAC is explicitly requested so tightening the CurrentUserOnly DACL is
        // possible without elevation. No request is read before both checks complete.
        var pipe = NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | PipeOptions.FirstPipeInstance,
            0, 0, null, HandleInheritability.None, PipeAccessRights.ChangePermissions);
        try { Restrict(pipe); return pipe; } catch { pipe.Dispose(); throw; }
    }
    public static void Restrict(NamedPipeServerStream pipe)
    {
        var user = WindowsIdentity.GetCurrent().User ?? throw new InvalidOperationException("Current user SID unavailable.");
        var security = new PipeSecurity();
        security.SetAccessRuleProtection(true, false);
        // CurrentUserOnly sets the owner during creation. Do not request WRITE_OWNER on
        // an already-created handle; this update changes only the protected DACL.
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        security.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.FullControl, AccessControlType.Allow));
        pipe.SetAccessControl(security);
    }

    public static void VerifyLocalPeer(NamedPipeServerStream pipe)
    {
        var handle = pipe.SafePipeHandle;
        // A local NPFS pipe reports ERROR_PIPE_LOCAL (229). A successful computer-name
        // result represents a redirected pipe, even when the reported host is this PC.
        var name = new byte[512];
        bool remoteName = GetNamedPipeClientComputerName(handle, name, (uint)name.Length);
        int error = Marshal.GetLastPInvokeError();
        if (remoteName || error != 229) throw new UnauthorizedAccessException("Client is not a verified local pipe peer: " + error);
        if (!GetNamedPipeClientProcessId(handle, out uint pid)) throw new UnauthorizedAccessException("Client PID lookup failed: " + Marshal.GetLastPInvokeError());
        if (!GetNamedPipeClientSessionId(handle, out uint session)) throw new UnauthorizedAccessException("Client session lookup failed: " + Marshal.GetLastPInvokeError());
        if (session != (uint)Process.GetCurrentProcess().SessionId) throw new UnauthorizedAccessException("Client Windows session differs.");
        using var peer = Process.GetProcessById(checked((int)pid));
        if (peer.SessionId != (int)session) throw new UnauthorizedAccessException("Local client session changed.");
    }

    [DllImport("kernel32.dll", EntryPoint = "GetNamedPipeClientComputerNameW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeClientComputerName(SafePipeHandle pipe, [Out] byte[] name, uint length);
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint pid);
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeClientSessionId(SafePipeHandle pipe, out uint session);
}
