using System;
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
            window.Controls.Add(field);
            window.Shown += (_, _) => field.Focus();
            Application.Run(window);
            return;
        }

        Application.Run(new MainForm());
    }
}
