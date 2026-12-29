using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using FlaUI.Mcp.Core;
using FlaUI.Mcp.Tools;

namespace IsolatedWorker;

internal sealed class Jobs(Location location, string? inspectionProcess = null)
{
    private readonly object gate = new();
    private CancellationTokenSource? running;
    private Guid active;
    private long heartbeat;

    internal static void TestPath()
    {
        var target = Path.Combine(Program.Home, Guid.NewGuid().ToString("N"), "fixture.png");
        if (HostPath.Validate(target, "savePath") != target)
        {
            throw new InvalidOperationException("Unexpected fixture evidence path");
        }
    }

    private string Folder(Guid run) => Path.Combine(Program.Home, run.ToString("N"));

    private Reply Report(Guid id, string state, string? detail = null) =>
        new(location.Mode, location.Session, id, state, detail);

    internal Reply Execute(Request request)
    {
        if (request.Target != location || request.Protocol != Program.Version)
        {
            return Report(request.Run, "blocked", "Target mismatch");
        }

        lock (gate)
        {
            var id = request.Run;
            if (request.Operation == "status")
            {
                return Status(id);
            }

            var start = request.Operation is "fixture" or "inspect";
            if (start && CannotStart(request))
            {
                return Report(id, "blocked", "Invalid binding, reserved run or busy worker. Query result.");
            }

            if (running != null && active == id)
            {
                return ActiveRequest(request, running);
            }

            var path = Folder(id);
            if (Directory.Exists(path))
            {
                var file = Path.Combine(path, "result.json");
                return File.Exists(file)
                    ? JsonSerializer.Deserialize<Reply>(File.ReadAllText(file))!
                    : Report(id, "pending", "Inspect run. Never replay.");
            }

            if (running != null || !start || id == Guid.Empty)
            {
                return Report(id, "blocked", "Unknown run or worker busy");
            }

            try
            {
                location.Require();
                Directory.CreateDirectory(path);
                using var reservation = new FileStream(Path.Combine(path, "started"), FileMode.CreateNew);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                return Report(id, "blocked", e.Message);
            }

            active = id;
            Interlocked.Exchange(ref heartbeat, Environment.TickCount64);
            running = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            _ = Task.Run(() => Run(request, path, running.Token));
            return Report(id, "running");
        }
    }

    private bool CannotStart(Request request) =>
        Directory.Exists(Folder(request.Run))
        || running != null
        || (request.Operation == "inspect" && !Inspection.ValidHash(request.BindingHash));

    private Reply Status(Guid id)
    {
        if (location.Mode != "offline")
        {
            try
            {
                location.Require();
            }
            catch (InvalidOperationException error)
            {
                return Report(id, "blocked", error.Message);
            }
        }

        return Report(id, running == null ? "idle" : "busy");
    }

    private Reply ActiveRequest(Request request, CancellationTokenSource lifetime)
    {
        if (request.Operation == "cancel")
        {
            lifetime.Cancel();
        }

        if (request.Operation == "result")
        {
            Interlocked.Exchange(ref heartbeat, Environment.TickCount64);
        }

        return Report(request.Run, "running");
    }

    private async Task Run(Request request, string folder, CancellationToken token)
    {
        var id = request.Run;
        Reply reply;
        try
        {
            using var input = new PhysicalInputObserver();
            var initial = input.Sequence;
            void Check()
            {
                token.ThrowIfCancellationRequested();
                location.Require();
                if (input.Sequence != initial || Environment.TickCount64 - Interlocked.Read(ref heartbeat) > 10000)
                {
                    throw new InvalidOperationException("Input detected or coordinator lost");
                }
            }

            await Task.Delay(2000, token);
            Check();
            using var lease = GuardedInput.AcquireLease();
            var mode = location.Mode == "child" ? ExecutionMode.ChildSession : ExecutionMode.Remote;
            var here = new WorkerLocation(mode, Environment.MachineName, location.Session, true, true);
            var policy = new ExecutionPolicy(
                here,
                () =>
                {
                    Check();
                    return here;
                }
            );
            if (request.Operation == "inspect")
            {
                var inspection = new Inspection(folder, location, request, Check, inspectionProcess);
                var report = (await policy.Run([new("capture", [], true)], inspection.Step, token)).Single();
                reply = Report(id, report.Status, report.Detail) with
                {
                    Hash = inspection.Hash,
                    MetadataHash = inspection.MetadataHash,
                };
            }
            else
            {
                reply = await Exercise(folder, Check, policy, token, id);
            }
        }
        catch (Exception ex)
        {
            reply = Report(id, "pending", ex.Message);
        }

        Publish(
            folder,
            ForPublication(reply) with
            {
                BindingHash = request.Operation == "inspect" ? request.BindingHash : null,
            }
        );
    }

    private async Task<Reply> Exercise(
        string folder,
        Action check,
        ExecutionPolicy policy,
        CancellationToken token,
        Guid id
    )
    {
        using var fixture = new Fixture(folder, check);
        var reports = await policy.Run(
            [new("launch", [], false), new("invoke", ["launch"], false), new("capture", ["invoke"], true)],
            fixture.Step,
            token
        );
        return Report(
            id,
            reports.FirstOrDefault(r => r.Status != "completed")?.Status ?? "completed",
            JsonSerializer.Serialize(reports)
        ) with
        {
            Hash = fixture.Hash,
            MetadataHash = fixture.MetadataHash,
        };
    }

    internal static Reply ForPublication(Reply reply) =>
        reply.Status == "unverified" && Inspection.ValidHash(reply.Hash) && Inspection.ValidHash(reply.MetadataHash)
            ? reply
            : reply with
            {
                Hash = null,
                MetadataHash = null,
            };

    private void Publish(string folder, Reply reply)
    {
        try
        {
            var staging = Path.Combine(folder, "result.partial");
            File.WriteAllText(staging, JsonSerializer.Serialize(reply));
            File.Move(staging, Path.Combine(folder, "result.json"));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine(error.Message);
        }
        finally
        {
            lock (gate)
            {
                running?.Dispose();
                running = null;
            }
        }
    }
}

internal sealed class Fixture(string folder, Action check) : IDisposable
{
    private readonly AutomationHost host = new(new ProcessPolicy(["WinFormsTestApp"]));
    private Process? app;
    private string? handle;
    internal string? Hash { get; private set; }
    internal string? MetadataHash { get; private set; }

    internal async Task<StepReport> Step(ExecutionStep step, CancellationToken token)
    {
        check();
        switch (step.Id)
        {
            case "launch":
                await Launch(token);
                break;
            case "invoke":
                var window = host.Sessions.GetWindow(handle!)!;
                var button = window.FindFirstDescendant(cf => cf.ByAutomationId("ClickMeButton"));
                var counter = window.FindFirstDescendant(cf => cf.ByAutomationId("ClickCountLabel"));
                if (counter.Name != "Click count: 0" || button.Properties.ProcessId.Value != app!.Id)
                {
                    throw new InvalidOperationException("Unexpected fixture state");
                }

                host.Sessions.Automation.NativeAutomation2.AutoSetFocus = 0;
                host.Sessions.GetInputTarget(handle!).EnsureAlive();
                check();
                button.Patterns.Invoke.Pattern.Invoke();
                while (counter.Name != "Click count: 1")
                {
                    await Task.Delay(100, token);
                    check();
                }

                break;
            case "capture":
                var path = Path.Combine(folder, "fixture.png");
                var reply = await host.Tools.ExecuteToolAsync(
                    "windows_screenshot",
                    JsonSerializer.SerializeToElement(ScreenshotTool.QuietWindow(handle!, path)),
                    token
                );
                if (reply.IsError == true || reply.CaptureMetadata == null)
                {
                    return new(step.Id, "pending", reply.Content.FirstOrDefault()?.Text ?? "No native evidence");
                }

                Hash = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(path, token)));
                File.WriteAllText(Path.Combine(folder, "capture.json"), reply.CaptureMetadata.Value.GetRawText());
                var file = Path.Combine(folder, "capture.json");
                MetadataHash = Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(file, token)));
                return new(
                    step.Id,
                    ExecutionPolicy.Assess(null, new(handle!, "1", Hash), handle!, "1", null),
                    "Review fixture.png"
                );
            default:
                throw new ArgumentException("Unknown fixture action");
        }

        return new(step.Id, "completed");
    }

    private async Task Launch(CancellationToken token)
    {
        var exe = Path.GetFullPath(
            Path.Combine(AppContext.BaseDirectory, "..", "WinFormsTestApp", "WinFormsTestApp.exe")
        );
        var info = new ProcessStartInfo(exe) { UseShellExecute = false };
        info.Environment.Remove("FLAUI_ISOLATION_FIXTURE");
        app = Process.Start(info) ?? throw new InvalidOperationException("No process");
        while (app.MainWindowHandle == 0)
        {
            await Task.Delay(100, token);
            app.Refresh();
            check();
        }

        using (var self = Process.GetCurrentProcess())
        {
            if (app.SessionId != self.SessionId)
            {
                throw new InvalidOperationException("Wrong session");
            }
        }

        handle = host.Sessions.RegisterNativeWindow(app.MainWindowHandle, app.Id);
    }

    public void Dispose()
    {
        host.Dispose();
        if (app == null)
        {
            return;
        }

        using (app)
        {
            if (!app.HasExited)
            {
                app.Kill();
            }
        }
    }
}
