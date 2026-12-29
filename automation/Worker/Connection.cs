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

    private static string ReadText(int session, int infoClass)
    {
        if (!Query(0, session, infoClass, out var data, out var size))
        {
            throw new InvalidOperationException("Session owner unavailable");
        }

        try
        {
            return data != 0 && size >= 2 ? Marshal.PtrToStringUni(data, size / 2)!.TrimEnd('\0') : "";
        }
        finally
        {
            WTSFreeMemory(data);
        }
    }

    private static short Protocol(int session)
    {
        const int clientProtocolType = 16;
        if (!Query(0, session, clientProtocolType, out var data, out var size))
        {
            throw new InvalidOperationException("Unknown client protocol");
        }

        try
        {
            return data != 0 && size == sizeof(short) ? Marshal.ReadInt16(data) : (short)-1;
        }
        finally
        {
            WTSFreeMemory(data);
        }
    }

    internal static bool Matches(
        string mode,
        int session,
        uint console,
        short protocol,
        string owner,
        string current
    ) =>
        session > 0
        && !string.IsNullOrWhiteSpace(current)
        && string.Equals(owner, current, StringComparison.OrdinalIgnoreCase)
        && CorrectTransport(mode, session, console, protocol);

    private static bool CorrectTransport(string mode, int session, uint console, short protocol) =>
        mode switch
        {
            "rdp" => protocol == 2 && console is > 0 and < uint.MaxValue && console != session,
            "remote" => protocol == 0 && console == session,
            _ => false,
        };

    internal static bool Remote(string mode, int session)
    {
        const int domain = 7;
        const int userName = 5;
        var owner = ReadText(session, domain) + "\\" + ReadText(session, userName);
        using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
        return Environment.MachineName.Equals("eugene-gaming", StringComparison.OrdinalIgnoreCase)
            && Matches(mode, session, Location.ActiveConsole(), Protocol(session), owner, identity.Name);
    }

    internal static int Probe(string mode, int session)
    {
        RequireActive(session);
        if (!Remote(mode, session) || (mode == "rdp" && !Unlocked(session)))
        {
            throw new InvalidOperationException("Wrong machine, session owner or transport");
        }

        Console.WriteLine($"Active {mode} session {session}");
        return 0;
    }

    // WTSINFOEXW contains an eight-byte-aligned level data union in the win-x64 package.
    internal static bool Unlocked(int session)
    {
        const int sessionInfoEx = 25;
        if (!Environment.Is64BitProcess || !Query(0, session, sessionInfoEx, out var data, out var size))
        {
            return false;
        }

        try
        {
            if (data == 0 || size < 20)
            {
                return false;
            }

            return Ready(
                session,
                Marshal.ReadInt32(data),
                Marshal.ReadInt32(data, 8),
                Marshal.ReadInt32(data, 12),
                Marshal.ReadInt32(data, 16)
            );
        }
        finally
        {
            WTSFreeMemory(data);
        }
    }

    private static bool Ready(int session, int level, int observed, int state, int flags) =>
        level == 1 && observed == session && state == 0 && flags == 1;

    internal static void Test()
    {
        if (!Ready(2, 1, 2, 0, 1) || Ready(2, 1, 2, 0, 0) || Ready(2, 1, 2, 4, 1) || Ready(2, 1, 1, 0, 1))
        {
            throw new InvalidOperationException("Wrong RDP lock-state decision");
        }

        if (Matches("rdp", 2, uint.MaxValue, 2, "test", "test") || Matches("rdp", 2, 0, 2, "test", "test"))
        {
            throw new InvalidOperationException("Accepted unknown console");
        }

        if (!Matches("rdp", 2, 3, 2, "test", "TEST") || !Matches("remote", 2, 2, 0, "test", "test"))
        {
            throw new InvalidOperationException("Expected authorized transport");
        }

        if (
            Matches("remote", 2, 3, 2, "test", "test")
            || Matches("rdp", 2, 2, 0, "test", "test")
            || Matches("rdp", 2, 3, 2, "other", "test")
            || Matches("rdp", 2, 3, -1, "test", "test")
        )
        {
            throw new InvalidOperationException("Accepted wrong transport or owner");
        }
    }
}
