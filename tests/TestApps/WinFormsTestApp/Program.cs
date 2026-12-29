using System;
using System.Threading;
using System.Windows.Forms;

namespace WinFormsTestApp;

static class Program
{
    [STAThread]
    static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        if (Environment.GetEnvironmentVariable("FLAUI_ISOLATION_FIXTURE") == "1")
        {
            using var window = new Form
            {
                Text = "Isolation sentinel",
                Width = 900,
                Height = 690,
                StartPosition = FormStartPosition.CenterScreen,
            };
            var field = new TextBox { Dock = DockStyle.Fill, Multiline = true };
            field.TextChanged += (_, _) =>
            {
                window.Text = field.TextLength == 0 ? "Isolation sentinel" : "Typing";
                if (string.Equals(field.Text, "flaui", StringComparison.Ordinal))
                {
                    window.Text = "Sentinel received text";
                }
            };
            using var ready = new EventWaitHandle(
                false,
                EventResetMode.AutoReset,
                @"Local\FlaUI-Ready-" + Environment.ProcessId
            );
            using var cue = new System.Windows.Forms.Timer { Interval = 100 };
            cue.Tick += (_, _) =>
            {
                if (ready.WaitOne(0) && field.TextLength == 0)
                {
                    window.Text = "Ready - type flaui";
                    cue.Stop();
                }
            };
            cue.Start();
            window.Controls.Add(field);
            window.Shown += (_, _) =>
            {
                window.Activate();
                field.Focus();
            };
            Application.Run(window);
            return;
        }

        Application.Run(new MainForm());
    }
}
