using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using FlaUI.Mcp.Core;
using FlaUI.Mcp.Isolation;
using Xunit.Abstractions;

namespace FlaUI.Mcp.IntegrationTests;

[CollectionDefinition("Isolation", DisableParallelization = true)]
public class IsolationGroup { }

[AttributeUsage(AttributeTargets.Method)]
internal sealed class IsolationFactAttribute : FactAttribute
{
    public IsolationFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("FLAUI_ISOLATION_APPROVED") != "1")
        {
            Skip = "Run scripts/test-isolation.ps1 with explicit machine-clear approval.";
        }
    }
}

[Collection("Isolation")]
public sealed class IsolationDesktopTests(ITestOutputHelper output)
{
    [DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();

    private static IsolationSample Observe(nint sentinel) =>
        new(
            Win32Desktop.GetForegroundWindow(),
            Win32Desktop.GetFocusedControl()?.Hwnd ?? 0,
            System.Windows.Forms.Cursor.Position,
            GetClipboardSequenceNumber(),
            DesktopMembership.Read(sentinel)
        );

    private static int Phase(nint hwnd)
    {
        const string prefix = "Isolation marker ";
        var title = Win32Desktop.GetWindowTitle(hwnd);
        return title.StartsWith(prefix, StringComparison.Ordinal)
            ? int.Parse(title.AsSpan(prefix.Length), CultureInfo.InvariantCulture)
            : 0;
    }

    private static Process Launch(string name)
    {
        var path = TestAppFixture.FindTestAppPath(name) ?? throw new FileNotFoundException(name);
        var start = new ProcessStartInfo(path) { UseShellExecute = false };
        start.Environment["FLAUI_ISOLATION_FIXTURE"] = "1";
        return Process.Start(start) ?? throw new InvalidOperationException(name);
    }

    private static nint Window(Process process)
    {
        Assert.True(
            PointerTestSupport.WaitFor(
                () =>
                {
                    process.Refresh();
                    return process.MainWindowHandle != 0;
                },
                10000
            )
        );
        return process.MainWindowHandle;
    }

    private static void CloseOwned(Process? process)
    {
        using (process)
        {
            if (process is { HasExited: false })
            {
                process.CloseMainWindow();
                if (!process.WaitForExit(2000))
                {
                    process.Kill();
                }
            }
        }
    }

    [IsolationFact]
    [Trait("Category", "Desktop")]
    public async Task CoveredWindowProducesFreshPixelsWhileTheEditorKeepsFocus()
    {
        DesktopClaim.RequireFree();
        using var lease = DesktopLease.Acquire(TimeSpan.FromSeconds(1));
        DpiUtility.EnablePerMonitorV2();
        using var host = new AutomationHost(new ProcessPolicy(["WpfTestApp"]), includeDesktopTools: true);
        host.Sessions.Automation.NativeAutomation2.AutoSetFocus = 0;
        host.Tools.RestrictToInspection();
        var target = Launch("WpfTestApp");
        Process? editor = null;
        try
        {
            var hwnd = Window(target);
            var handle = host.Sessions.RegisterNativeWindow(hwnd, target.Id);
            Assert.True(PointerTestSupport.WaitFor(() => Phase(hwnd) > 0, 10000));
            editor = Launch("WinFormsTestApp");
            var sentinel = Window(editor);
            Assert.Equal(editor.Id, Win32Desktop.GetProcessId(sentinel));
            Win32Desktop.FocusWindow(sentinel);
            Assert.True(
                PointerTestSupport.WaitFor(
                    () =>
                        Win32Desktop.GetForegroundWindow() == sentinel
                        && Win32Desktop.GetFocusedControl() is { } focus
                        && focus.RootHwnd == sentinel
                        && focus.Hwnd != sentinel,
                    25000
                ),
                "Setup requires the disposable sentinel textbox to have foreground focus."
            );
            var covered = Win32Desktop.GetWindowBounds(hwnd) ?? throw new InvalidOperationException("Lost target");
            var overlay =
                Win32Desktop.GetWindowBounds(sentinel) ?? throw new InvalidOperationException("Lost sentinel");
            Assert.True(overlay.Contains(covered));
            await Task.Delay(650);
            await Measure(host, handle, hwnd, sentinel);
        }
        finally
        {
            try
            {
                CloseOwned(editor);
            }
            finally
            {
                CloseOwned(target);
            }
        }
    }

    private async Task Measure(AutomationHost host, string handle, nint hwnd, nint sentinel)
    {
        var start = Observe(sentinel);
        Assert.True(start.Reliable);
        Assert.Equal(sentinel, Win32Desktop.GetFocusedControl()?.RootHwnd);
        Assert.NotEqual((long)sentinel, start.Focus);
        Assert.Equal((long)sentinel, start.Foreground);
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var count = 0;
        var monitor = Task.Factory.StartNew(
            () => MonitorDesktop(start, sentinel, stop, () => Interlocked.Increment(ref count)),
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default
        );
        var phases = new List<int>();
        var typing = Environment.GetEnvironmentVariable("FLAUI_ISOLATION_TYPING") == "1";
        var received = false;
        try
        {
            Assert.True(PointerTestSupport.WaitFor(() => Volatile.Read(ref count) > 0));
            Assert.Equal("Isolation sentinel", Win32Desktop.GetWindowTitle(sentinel));
            if (typing)
            {
                using var ready = EventWaitHandle.OpenExisting(
                    @"Local\FlaUI-Ready-" + Win32Desktop.GetProcessId(sentinel)
                );
                ready.Set();
            }

            var phase = 0;
            for (var i = 0; i < (typing ? 10 : 3); i++)
            {
                var before = Volatile.Read(ref count);
                phase = await ReadMarker(host, handle, hwnd, phase, stop.Token);
                Assert.True(PointerTestSupport.WaitFor(() => Volatile.Read(ref count) > before));
                phases.Add(phase);
                received |= Win32Desktop.GetWindowTitle(sentinel) == "Sentinel received text";
            }

            await Task.Delay(250, stop.Token);
            received &= Win32Desktop.GetWindowTitle(sentinel) == "Sentinel received text";
            Assert.True(!typing || received, "Type the exact text flaui into the foreground fixture.");
        }
        finally
        {
            await stop.CancelAsync();
            var samples = await monitor;
            samples.Add(Observe(sentinel));
            var violations = samples.SelectMany(start.Changes).Distinct().ToArray();
            output.WriteLine(
                JsonSerializer.Serialize(
                    new
                    {
                        phases,
                        typing,
                        received,
                        sampleCount = samples.Count,
                        violations,
                    }
                )
            );
            Assert.True(samples.Count > 2);
            Assert.Empty(violations);
        }
    }

    private static List<IsolationSample> MonitorDesktop(
        IsolationSample start,
        nint sentinel,
        CancellationTokenSource stop,
        Action sampled
    )
    {
        var samples = new List<IsolationSample> { start };
        while (!stop.IsCancellationRequested)
        {
            var next = Observe(sentinel);
            samples.Add(next);
            sampled();
            if (next != start)
            {
                stop.Cancel();
                break;
            }

            Thread.Sleep(10);
        }

        return samples;
    }

    private static async Task<int> ReadMarker(
        AutomationHost host,
        string handle,
        nint hwnd,
        int previous,
        CancellationToken token
    )
    {
        var args = JsonSerializer.SerializeToElement(
            new
            {
                handle,
                strictNative = true,
                includeMetadata = true,
            }
        );
        for (var attempt = 0; attempt < 50; attempt++)
        {
            await Task.Delay(80, token);
            var before = Phase(hwnd);
            if (before <= previous)
            {
                continue;
            }

            var shot = await host.Tools.ExecuteToolAsync("windows_screenshot", args, token);
            var after = Phase(hwnd);
            Assert.False(shot.IsError == true, shot.Content.FirstOrDefault()?.Text);
            Assert.True(shot.CaptureMetadata!.Value.GetProperty("identityChecked").GetBoolean());
            Assert.Equal("native-window", shot.CaptureMetadata.Value.GetProperty("method").GetString());
            var image = Assert.Single(shot.Content.Where(c => c.Type == "image"));
            using var stream = new MemoryStream(Convert.FromBase64String(image.Data!));
            using var bitmap = new Bitmap(stream);
            if (IsolationSample.Matches(before, after, previous, bitmap.GetPixel(bitmap.Width / 2, bitmap.Height / 2)))
            {
                return before;
            }
        }

        throw new TimeoutException("No fresh frame matched the changing WPF marker.");
    }
}
