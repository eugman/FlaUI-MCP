using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using FlaUI.Mcp.Core;

namespace IsolatedWorker;

internal sealed record Binding(
    Guid Run,
    string Machine,
    int Session,
    string Mode,
    string ProcessName,
    int ProcessId,
    long StartedTicks,
    long Window,
    string Title,
    string Manifest,
    string ManifestHash,
    string Fixture,
    string FixtureHash,
    DateTimeOffset Expires,
    Dictionary<string, string>? Dependencies = null,
    string Workflow = "adhoc",
    string? HostBinary = null,
    string? HostHash = null
);

internal static class BindingFiles
{
    private static void Require(bool valid)
    {
        if (!valid)
        {
            throw new InvalidDataException("Changed or unsafe inspection file");
        }
    }

    internal static void LocalFile(string path)
    {
        Require(new DriveInfo(Path.GetPathRoot(path)!).DriveType == DriveType.Fixed);
        for (string? part = path; part != null; part = Path.GetDirectoryName(part))
        {
            Require(!File.GetAttributes(part).HasFlag(FileAttributes.ReparsePoint));
        }
    }

    private static void VerifyFile(string path, string hash)
    {
        Require(
            Path.IsPathFullyQualified(path)
                && !path.StartsWith(@"\\", StringComparison.Ordinal)
                && Inspection.ValidHash(hash)
        );
        LocalFile(path);
        using var stream = File.OpenRead(path);
        Require(Convert.ToHexString(SHA256.HashData(stream)) == hash);
    }

    internal static string PackageHash()
    {
        var manifest = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "manifest.json"));
        LocalFile(manifest);
        using var file = File.OpenRead(manifest);
        return Convert.ToHexString(SHA256.HashData(file));
    }

    internal static void CheckFiles(Binding b)
    {
        VerifyFile(b.Fixture, b.FixtureHash);
        VerifyFile(b.Manifest, b.ManifestHash);
        if (b.Workflow != "adhoc")
        {
            VerifyFile(b.HostBinary!, b.HostHash!);
        }

        foreach (var pair in b.Dependencies ?? [])
        {
            VerifyFile(pair.Key, pair.Value);
        }
    }
}

internal sealed class Inspection(
    string folder,
    Location location,
    Request request,
    Action check,
    string? inspectionProcess
)
{
    internal string? Hash { get; private set; }
    internal string? MetadataHash { get; private set; }

    internal static bool ValidHash(string? value) => value is { Length: 64 } && value.All(char.IsAsciiHexDigit);

    private static void Require(bool valid)
    {
        if (!valid)
        {
            throw new InvalidOperationException("Invalid or changed inspection binding");
        }
    }

    private static void Validate(Binding b, Request r, string machine, DateTimeOffset now)
    {
        Require(b.Run != Guid.Empty);
        Require(b.Workflow is { Length: > 0 and <= 80 });
        Require(b.Workflow.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.'));
        Require(b.Workflow == "adhoc" || (b.HostBinary != null && ValidHash(b.HostHash)));
        Require(b.Run == r.Run && b.Machine == machine && b.Session == r.Target.Session && b.Mode == r.Target.Mode);
        Require(b.Expires > now && b.Expires <= now.AddMinutes(10) && ValidHash(b.ManifestHash));
        Require(b.ProcessId > 0 && b.StartedTicks > 0 && b.Window != 0 && !string.IsNullOrWhiteSpace(b.ProcessName));
        Require(!string.IsNullOrWhiteSpace(b.Title) && b.Title.Length < 511);
        Require(
            ValidHash(b.FixtureHash)
                && Path.IsPathFullyQualified(b.Fixture)
                && !b.Fixture.StartsWith(@"\\", StringComparison.Ordinal)
        );
        Require(Path.IsPathFullyQualified(b.Manifest) && !b.Manifest.StartsWith(@"\\", StringComparison.Ordinal));
    }

    private void Verify(Binding b, InputTarget target)
    {
        check();
        Validate(b, request, Environment.MachineName, DateTimeOffset.UtcNow);
        BindingFiles.CheckFiles(b);
        Require(target.ProcessId == b.ProcessId && target.StartedTicks == b.StartedTicks && target.Hwnd == b.Window);
        using var app = Process.GetProcessById(b.ProcessId);
        Require(
            app.SessionId == location.Session
                && app.ProcessName.Equals(b.ProcessName, StringComparison.OrdinalIgnoreCase)
        );
        Require(app.MainWindowHandle == target.Hwnd && Win32Desktop.GetWindowTitle(target.Hwnd) == b.Title);
        var windows = Win32Desktop
            .GetTopLevelWindows(b.ProcessId)
            .Where(w => !w.IsToolWindow && !w.IsCloaked && !string.IsNullOrWhiteSpace(w.Title))
            .ToArray();
        Require(windows is [{ IsEnabled: true }] && windows[0].Hwnd == target.Hwnd && windows[0].Title == b.Title);
        Validate(b, request, Environment.MachineName, DateTimeOffset.UtcNow);
        target.EnsureAlive();
        check();
    }

    internal static async Task<Binding> ReadBinding(Request request, string? inspectionProcess, CancellationToken token)
    {
        var path = Path.GetFullPath(Path.Combine(Program.Home, "..", "bindings", request.Run.ToString("N") + ".json"));
        BindingFiles.LocalFile(path);
        Require(new FileInfo(path).Length <= 16384);
        var bytes = await File.ReadAllBytesAsync(path, token);
        Require(Convert.ToHexString(SHA256.HashData(bytes)) == request.BindingHash);
        var b = JsonSerializer.Deserialize<Binding>(bytes) ?? throw new InvalidDataException();
        Validate(b, request, Environment.MachineName, DateTimeOffset.UtcNow);
        Require(inspectionProcess == b.ProcessName);
        BindingFiles.CheckFiles(b);
        Require(ProcessPolicy.FromEnvironment().IsNameAllowed(b.ProcessName));
        return b;
    }

    internal async Task<StepReport> Step(ExecutionStep step, CancellationToken token)
    {
        var b = await ReadBinding(request, inspectionProcess, token);
        using var host = new AutomationHost(new ProcessPolicy([b.ProcessName]));
        var handle = host.Sessions.RegisterNativeWindow((nint)b.Window, b.ProcessId);
        var target = host.Sessions.GetInputTarget(handle)!;
        Verify(b, target);
        var args = new
        {
            handle,
            background = true,
            strictNative = true,
            includeMetadata = true,
            includeImage = true,
        };
        var reply = await host.Tools.ExecuteToolAsync(
            "windows_screenshot",
            JsonSerializer.SerializeToElement(args),
            token
        );
        if (reply.IsError == true || reply.CaptureMetadata == null)
        {
            throw new InvalidOperationException("No native evidence");
        }

        var png = Convert.FromBase64String(reply.Content.Single(x => x.Type == "image").Data!);
        var metadata = JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                request.Run,
                request.BindingHash,
                b.ProcessName,
                b.Machine,
                b.Workflow,
                b.HostHash,
                PackageHash = BindingFiles.PackageHash(),
                b.Window,
                b.StartedTicks,
                frame = reply.CaptureMetadata,
            }
        );
        Verify(b, target);
        Hash = Save("fixture.png", png);
        MetadataHash = Save("capture.json", metadata);
        return new(step.Id, "unverified", "Review image against expected application state.");
    }

    private string Save(string name, byte[] bytes)
    {
        using var stream = new FileStream(Path.Combine(folder, name), FileMode.CreateNew);
        stream.Write(bytes);
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    private static Binding Sample(Request r, DateTimeOffset now) =>
        new Binding(
            r.Run,
            "test",
            2,
            "child",
            "example",
            1,
            2,
            3,
            "owned",
            @"C:\fixture\manifest.json",
            new string('A', 64),
            @"C:\fixture\model",
            new string('B', 64),
            now.AddMinutes(2)
        );

    private static void TestPublication(Request r)
    {
        var hash = new string('A', 64);
        var pair = new Reply("child", 2, r.Run, "unverified", Hash: hash, MetadataHash: hash);
        Require(Jobs.ForPublication(pair) == pair);
        Require(Jobs.ForPublication(pair with { Status = "pending" }) is { Hash: null, MetadataHash: null });
        Require(Jobs.ForPublication(pair with { MetadataHash = null }) is { Hash: null, MetadataHash: null });
    }

    internal static void ValidateOffline()
    {
        var now = DateTimeOffset.UtcNow;
        var r = new Request(Program.Version, "inspect", Guid.NewGuid(), new("child", 2));
        TestPublication(r);
        var b = Sample(r, now);
        Validate(b, r, "test", now);
        CheckInvalid(b, r, now);
    }

    private static void CheckInvalid(Binding b, Request r, DateTimeOffset now)
    {
        foreach (
            var bad in new[]
            {
                b with
                {
                    Workflow = "qualification",
                },
                b with
                {
                    Workflow = "bad workflow",
                },
                b with
                {
                    Session = 1,
                },
                b with
                {
                    Machine = "other",
                },
                b with
                {
                    Mode = "remote",
                },
                b with
                {
                    Run = Guid.Empty,
                },
                b with
                {
                    Expires = now,
                },
                b with
                {
                    Window = 0,
                },
                b with
                {
                    Title = new string('x', 511),
                },
                b with
                {
                    ManifestHash = "missing",
                },
            }
        )
        {
            try
            {
                Validate(bad, r, "test", now);
            }
            catch (InvalidOperationException)
            {
                continue;
            }

            throw new InvalidOperationException("Accepted invalid inspection target");
        }
    }
}
