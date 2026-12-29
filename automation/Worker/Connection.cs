using System.Runtime.InteropServices;

namespace IsolatedWorker;

internal static class Connection
{
    [DllImport("wtsapi32.dll", EntryPoint = "WTSQuerySessionInformationW", SetLastError = true)]
    private static extern bool Query(nint server, int session, int infoClass, out nint result, out int size);

    [DllImport("wtsapi32.dll")]
    private static extern void WTSFreeMemory(nint data);

    internal static void RequireActive(int session)
    {
        const int connectionState = 8;
        if (!Query(0, session, connectionState, out var data, out var size))
        {
            throw new InvalidOperationException("Unknown session state");
        }

        try
        {
            if (data == 0 || size != sizeof(int) || Marshal.ReadInt32(data) != 0)
            {
                throw new InvalidOperationException("Session is not active");
            }
        }
        finally
        {
            WTSFreeMemory(data);
        }
    }

    internal static int Probe(int session)
    {
        RequireActive(session);
        if (Location.ActiveConsole() != session)
        {
            throw new InvalidOperationException("Not the active console");
        }

        Console.WriteLine("Active console");
        return 0;
    }
}
