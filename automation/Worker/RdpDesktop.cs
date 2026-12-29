using System.Runtime.InteropServices;
using System.Text;

namespace IsolatedWorker;

internal static class RdpDesktop
{
    [DllImport("user32.dll")]
    private static extern nint OpenInputDesktop(uint flags, bool inherit, uint access);

    [DllImport("user32.dll")]
    private static extern bool CloseDesktop(nint desktop);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll")]
    private static extern nint GetThreadDesktop(uint id);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetUserObjectInformation(
        nint handle,
        int index,
        StringBuilder name,
        int length,
        out int needed
    );

    private static bool Default(nint handle)
    {
        const int objectName = 2;
        var text = new StringBuilder(128);
        return handle != 0
            && GetUserObjectInformation(handle, objectName, text, text.Capacity * sizeof(char), out _)
            && text.ToString().Equals("Default", StringComparison.OrdinalIgnoreCase);
    }

    // All modes require an unlocked Default desktop. An idle desktop can have no foreground HWND.
    internal static bool Available(int session)
    {
        const uint readObjects = 1;
        if (!Connection.Unlocked(session) || !Default(GetThreadDesktop(GetCurrentThreadId())))
        {
            return false;
        }

        var input = OpenInputDesktop(0, false, readObjects);
        if (input == 0)
        {
            return false;
        }

        try
        {
            return Default(input);
        }
        finally
        {
            CloseDesktop(input);
        }
    }
}
