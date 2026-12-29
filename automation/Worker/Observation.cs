using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using FlaUI.Mcp.Core;
using FlaUI.Mcp.Isolation;

namespace IsolatedWorker;

/// <summary>Supervised stability measurements only. Persist no input, clipboard contents or window titles.</summary>
internal sealed class Observation(IsolationSample baseline)
{
    [DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();

    private readonly HashSet<string> changes = [];
    private long last;
    private long maxGap;
    private int count;
    private bool Stable => baseline.Reliable && count >= 2 && maxGap <= 250 && changes.Count == 0;

    private static IsolationSample Sample(nint sentinel) =>
        new(
            Win32Desktop.GetForegroundWindow(),
            Win32Desktop.GetFocusedControl()?.Hwnd ?? 0,
            Cursor.Position,
            GetClipboardSequenceNumber(),
            DesktopMembership.Read(sentinel)
        );

    private void Record(IsolationSample sample, long elapsed)
    {
        changes.UnionWith(baseline.Changes(sample));
        count++;
        maxGap = Math.Max(maxGap, elapsed - last);
        last = elapsed;
    }

    internal static int Watch(Guid run)
    {
        var sentinel = Win32Desktop.GetForegroundWindow();
        var baseline = Sample(sentinel);
        if (!baseline.Reliable || baseline.Foreground != sentinel)
        {
            throw new InvalidOperationException("Unreliable parent desktop baseline");
        }

        var monitor = new Observation(baseline);
        var watch = Stopwatch.StartNew();
        var signal = Task.Run(Console.ReadLine);
        Console.WriteLine("ready");
        do
        {
            Thread.Sleep(25);
            monitor.Record(Sample(sentinel), watch.ElapsedMilliseconds);
        } while (!signal.IsCompleted && watch.Elapsed < TimeSpan.FromMinutes(3));

        if (!signal.IsCompletedSuccessfully || signal.Result != "stop")
        {
            throw new InvalidOperationException("Interrupted observation");
        }

        Console.WriteLine(
            JsonSerializer.Serialize(
                new
                {
                    Run = run,
                    Stable = monitor.Stable,
                    Samples = monitor.count,
                    MaxGapMs = monitor.maxGap,
                    Changes = monitor.changes,
                    DurationMs = monitor.last,
                }
            )
        );
        return 0;
    }

    internal static void Test()
    {
        var sample = new IsolationSample(42, 43, Point.Empty, 9, "current");
        var monitor = new Observation(sample);
        monitor.Record(sample, 25);
        monitor.Record(sample, 50);
        if (!monitor.Stable)
        {
            throw new InvalidOperationException("Stable samples rejected");
        }

        monitor.Record(sample with { Focus = 11 }, 75);
        monitor.Record(sample, 100);
        var delayed = new Observation(sample);
        delayed.Record(sample, 25);
        delayed.Record(sample, 500);
        if (monitor.Stable || !monitor.changes.Contains("focus") || delayed.Stable)
        {
            throw new InvalidOperationException("Disturbance or sample gap missed");
        }
    }
}
