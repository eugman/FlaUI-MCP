using System.Runtime.InteropServices;

namespace FlaUI.Mcp.Core;

/// <summary>Task View membership is distinct from a window being cloaked by DWM.</summary>
internal static class DesktopMembership
{
    [ComImport, Guid("A5CD92FF-29BE-454C-8D04-D82879FB3F1B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IVirtualDesktopManager
    {
        [PreserveSig]
        int IsWindowOnCurrentVirtualDesktop(nint window, out int current);
    }

    internal static string Read(nint hwnd)
    {
        if (hwnd == 0)
        {
            return "unknown";
        }

        try
        {
            var type = Type.GetTypeFromCLSID(new Guid("AA509086-5CA9-4C25-8F95-589D3C07B48A"), true)!;
            var manager = (IVirtualDesktopManager)Activator.CreateInstance(type)!;
            if (manager.IsWindowOnCurrentVirtualDesktop(hwnd, out var current) != 0)
            {
                return "unknown";
            }

            return current == 0 ? "other" : "current";
        }
        catch (Exception ex)
            when (ex
                    is COMException
                        or InvalidCastException
                        or UnauthorizedAccessException
                        or System.Reflection.TargetInvocationException
            )
        {
            return "unknown";
        }
    }

    internal static bool Include(bool cloaked, bool enabled, Func<string> read) =>
        !cloaked || (enabled && read() == "other");
}
