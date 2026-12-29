using System.Runtime.InteropServices;

namespace IsolatedWorker;

/// <summary>Explicit, supervised child-session test. No changes to system settings.</summary>
internal sealed class ChildViewer : AxHost
{
    private ChildViewer()
        : base(
            (
                Type.GetTypeFromProgID("MsTscAx.MsTscAx.10") ?? Type.GetTypeFromProgID("MsTscAx.MsTscAx", true)!
            ).GUID.ToString("D")
        ) { }

    [DllImport("wtsapi32.dll", SetLastError = true)]
    private static extern bool WTSIsChildSessionsEnabled(out bool enabled);

    [DllImport("wtsapi32.dll", SetLastError = true)]
    private static extern bool WTSGetChildSessionId(out uint id);

    [ComImport, Guid("302D8188-0052-4807-806A-362B628F9AC5"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IExtendedSettings
    {
        void Set([MarshalAs(UnmanagedType.BStr)] string name, [MarshalAs(UnmanagedType.Struct)] ref object value);

        [return: MarshalAs(UnmanagedType.Struct)]
        object Get([MarshalAs(UnmanagedType.BStr)] string name);
    }

    internal static bool ChildAbsent(bool success, uint id, int error) =>
        id == uint.MaxValue && (success || error == 1168);

    internal static int Open()
    {
        if (!WTSIsChildSessionsEnabled(out var enabled) || !enabled)
        {
            throw new InvalidOperationException("Child sessions are disabled.");
        }

        var found = WTSGetChildSessionId(out var id);
        if (!ChildAbsent(found, id, Marshal.GetLastPInvokeError()))
        {
            throw new InvalidOperationException("An existing child session must be left alone.");
        }

        Application.EnableVisualStyles();
        using var form = new Form
        {
            Width = 1250,
            Height = 850,
            Text = "FlaUI child-session validation",
        };
        using var viewer = new ChildViewer { Dock = DockStyle.Fill };
        form.Controls.Add(viewer);
        form.Show();
        dynamic control = viewer.GetOcx();
        control.Server = "localhost";
        control.DesktopWidth = 1280;
        control.DesktopHeight = 800;
        var extended = (IExtendedSettings)viewer.GetOcx();
        object flag = true;
        extended.Set("ConnectToChildSession", ref flag);
        if (extended.Get("ConnectToChildSession") is not true)
        {
            throw new InvalidOperationException("Child connection setting rejected.");
        }

        control.AdvancedSettings9.EnableCredSspSupport = true;
        control.AdvancedSettings9.SmartSizing = true;
        control.AdvancedSettings6.RedirectClipboard = false;
        control.AdvancedSettings6.RedirectDrives = false;
        control.AdvancedSettings6.RedirectPrinters = false;
        if (control.AdvancedSettings6.RedirectClipboard != false)
        {
            throw new InvalidOperationException("Clipboard redirection still active.");
        }

        using var poll = new System.Windows.Forms.Timer { Interval = 500 };
        var seen = false;
        poll.Tick += (_, _) =>
        {
            if (WTSGetChildSessionId(out var child) && child is > 0 and < uint.MaxValue)
            {
                seen = true;
                form.Text = $"FlaUI child-session validation - session {child}";
                poll.Stop();
            }
        };
        poll.Start();
        control.Connect();
        Application.Run(form);
        return seen ? 0 : 2;
    }
}
