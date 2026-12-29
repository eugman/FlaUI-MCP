using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace IsolatedWorker;

internal static class PipePeers
{
    internal static NamedPipeClientStream Open(string name)
    {
        ClientImageAccess.Prepare();
        return new NamedPipeClientStream(
            ".",
            name,
            PipeDirection.InOut,
            PipeOptions.Asynchronous,
            TokenImpersonationLevel.Identification
        );
    }

    // The SSH token can have Administrators as its default owner. Compare the actual
    // login SID to the limited interactive server's pipe owner before sending any data.
    internal static void RequireUserOwnedPipe(NamedPipeClientStream client)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var owner = client.GetAccessControl().GetOwner(typeof(SecurityIdentifier));
        if (identity.User == null || !identity.User.Equals(owner))
        {
            throw new UnauthorizedAccessException("Pipe is not owned by this Windows user.");
        }
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetNamedPipeClientProcessId(
        Microsoft.Win32.SafeHandles.SafePipeHandle pipe,
        out int pid
    );

    internal static bool KnownClient(NamedPipeServerStream pipe, Location location)
    {
        if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var pid))
        {
            return false;
        }

        using var process = Process.GetProcessById(pid);
        return string.Equals(ImagePath(pid), Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)
            && (location.Mode != "child" || process.SessionId == location.Parent);
    }

    [DllImport("kernel32.dll")]
    private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int pid);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(
        SafeProcessHandle process,
        uint flags,
        StringBuilder path,
        ref int size
    );

    private static string ImagePath(int pid)
    {
        const uint limitedQuery = 0x1000;
        using var handle = OpenProcess(limitedQuery, false, pid);
        var size = 32768;
        var path = new StringBuilder(size);
        if (handle.IsInvalid || !QueryFullProcessImageName(handle, 0, path, ref size))
        {
            throw new UnauthorizedAccessException("Cannot verify pipe client image");
        }

        return path.ToString();
    }

    internal static void Test()
    {
        if (
            !string.Equals(
                ImagePath(Environment.ProcessId),
                Environment.ProcessPath,
                StringComparison.OrdinalIgnoreCase
            )
        )
        {
            throw new InvalidOperationException("Unexpected client executable path");
        }
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetNamedPipeServerProcessId(
        Microsoft.Win32.SafeHandles.SafePipeHandle pipe,
        out int pid
    );

    internal static void RequireServer(NamedPipeClientStream client, Location location)
    {
        RequireUserOwnedPipe(client);
        if (!GetNamedPipeServerProcessId(client.SafePipeHandle, out var pid))
        {
            throw new IOException("Unknown pipe server");
        }

        using var peer = Process.GetProcessById(pid);
        if (
            peer.SessionId != location.Session
            || !string.Equals(peer.MainModule?.FileName, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)
        )
        {
            throw new InvalidOperationException("Worker identity mismatch");
        }
    }
}
