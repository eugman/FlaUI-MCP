using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;

namespace IsolatedWorker;

/// <summary>Allow the same user's limited worker to read this short-lived SSH client's image path.</summary>
internal static class ClientImageAccess
{
    private const int DaclInformation = 4;

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetKernelObjectSecurity(
        nint handle,
        int info,
        byte[]? descriptor,
        int length,
        out int needed
    );

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool SetKernelObjectSecurity(nint handle, int info, byte[] descriptor);

    internal static void Prepare()
    {
        using var process = Process.GetCurrentProcess();
        using var identity = WindowsIdentity.GetCurrent();
        if (process.SessionId != 0 || identity.User == null || identity.User.Equals(identity.Owner))
        {
            return;
        }

        var handle = process.Handle;
        GetKernelObjectSecurity(handle, DaclInformation, null, 0, out var needed);
        if (needed <= 0 || needed > 65536)
        {
            throw new InvalidOperationException("Cannot read client security descriptor");
        }

        var data = new byte[needed];
        if (!GetKernelObjectSecurity(handle, DaclInformation, data, data.Length, out _))
        {
            throw new InvalidOperationException("Client security descriptor unavailable");
        }

        const int queryLimitedInformation = 0x1000;
        var descriptor = new CommonSecurityDescriptor(false, false, data, 0);
        var acl = descriptor.DiscretionaryAcl ?? throw new InvalidOperationException("No client ACL");
        acl.AddAccess(
            AccessControlType.Allow,
            identity.User,
            queryLimitedInformation,
            InheritanceFlags.None,
            PropagationFlags.None
        );
        var updated = new byte[descriptor.BinaryLength];
        descriptor.GetBinaryForm(updated, 0);
        if (!SetKernelObjectSecurity(handle, DaclInformation, updated))
        {
            throw new UnauthorizedAccessException("Cannot share this client image path with its owner");
        }
    }
}
