using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using FlaUI.Mcp.Core;

namespace IsolatedWorker;

internal static class Program
{
    internal const int Version = 2;
    internal static readonly string Home = Path.Combine(AppContext.BaseDirectory, "..", "runs");
    private static readonly string[] Allowed = ["status", "fixture", "inspect", "cancel", "result"];

    private static string Pipe(int session) => $"FlaUI-Inspection-v{Version}-{session}";

    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            if (args is ["validate", var mode, var sessionId, var guid, var hash, var processName])
            {
                return ValidateBinding(mode, sessionId, guid, hash, processName);
            }

            if (args is ["observe", var runId])
            {
                return Observation.Watch(Guid.Parse(runId));
            }

            if (args is ["viewer"])
            {
                return ChildViewer.Open();
            }

            if (args is ["selftest"])
            {
                return SelfTest().GetAwaiter().GetResult();
            }

            return Dispatch(args);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(args is ["viewer"] ? ex.ToString() : ex.Message);
            return 1;
        }
    }

    private static int Dispatch(string[] args)
    {
        if (
            args.Length < 4
            || !int.TryParse(args[3], out var session)
            || session < 1
            || !string.Equals(args[2], Environment.MachineName, StringComparison.OrdinalIgnoreCase)
        )
        {
            throw new ArgumentException(
                "Expected serve|call remote|child MACHINE SESSION [status|fixture|inspect|cancel|result RUN_ID [BINDING_HASH]]"
            );
        }

        if (args[1] is not ("remote" or "child"))
        {
            throw new ArgumentException("Unknown mode.");
        }

        var location = new Location(args[1], session, args[1] == "child" ? Location.ActiveConsole() : 0);
        if (args is ["probe", "remote", _, _])
        {
            return Connection.Probe(session);
        }

        if (args is ["serve", _, _, _] or ["serve", _, _, _, _])
        {
            location.Require();
            Serve(location, args.ElementAtOrDefault(4)).GetAwaiter().GetResult();
            return 0;
        }

        if (
            args is ["call", _, _, _, var op, var id, ..]
            && ValidLength(op, args.Length)
            && Allowed.Contains(op)
            && Guid.TryParseExact(id, "N", out var run)
        )
        {
            return Call(location, new(Version, op, run, location, args.ElementAtOrDefault(6))).GetAwaiter().GetResult();
        }

        throw new ArgumentException("Invalid command");
    }

    private static int ValidateBinding(string mode, string sessionId, string guid, string hash, string processName)
    {
        var request = new Request(
            Version,
            "inspect",
            Guid.Parse(guid),
            new Location(mode, int.Parse(sessionId, System.Globalization.CultureInfo.InvariantCulture)),
            hash
        );
        Inspection.ReadBinding(request, processName, CancellationToken.None).GetAwaiter().GetResult();
        return 0;
    }

    private static bool ValidLength(string op, int length) => length == (op == "inspect" ? 7 : 6);

    private static async Task Serve(Location location, string? inspectionProcess)
    {
        using var single = new Mutex(true, @"Local\" + Pipe(location.Session), out var created);
        if (!created)
        {
            throw new InvalidOperationException("Worker already running.");
        }

        var worker = new Jobs(location, inspectionProcess);
        while (true)
        {
            using var pipe = new NamedPipeServerStream(
                Pipe(location.Session),
                PipeDirection.InOut,
                1,
                PipeTransmissionMode.Byte,
                PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous
            );
            await pipe.WaitForConnectionAsync();
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                if (KnownClient(pipe, location))
                {
                    await Exchange(pipe, worker, timeout.Token);
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.Message);
            }
        }
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetNamedPipeClientProcessId(
        Microsoft.Win32.SafeHandles.SafePipeHandle pipe,
        out int pid
    );

    private static bool KnownClient(NamedPipeServerStream pipe, Location location)
    {
        if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var pid))
        {
            return false;
        }

        using var process = Process.GetProcessById(pid);
        return string.Equals(process.MainModule?.FileName, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)
            && (location.Mode != "child" || process.SessionId == location.Parent);
    }

    private static async Task Exchange(Stream stream, Jobs worker, CancellationToken token)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, false, 1024, true);

        var chars = new char[1024];
        var size = 0;
        while (size < chars.Length)
        {
            if (await reader.ReadAsync(chars.AsMemory(size, 1), token) == 0)
            {
                return;
            }

            if (chars[size++] != '\n')
            {
                continue;
            }

            var request = JsonSerializer.Deserialize<Request>(chars.AsSpan(0, size));
            if (request is not { Protocol: Version } || !Allowed.Contains(request.Operation))
            {
                return;
            }

            var response = worker.Execute(request);
            await stream.WriteAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(response) + "\n"), token);
            return;
        }
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetNamedPipeServerProcessId(
        Microsoft.Win32.SafeHandles.SafePipeHandle pipe,
        out int pid
    );

    private static async Task<int> Call(Location location, Request request)
    {
        location.CheckParent();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var client = new NamedPipeClientStream(
            ".",
            Pipe(location.Session),
            PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly
        );
        await client.ConnectAsync(timeout.Token);
        if (!GetNamedPipeServerProcessId(client.SafePipeHandle, out var pid))
        {
            throw new IOException("Unknown pipe server");
        }

        using var peer = Process.GetProcessById(pid);
        if (
            peer.SessionId != location.Session
            || !string.Equals(peer.MainModule?.FileName, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)
        )
        {
            throw new InvalidOperationException("Worker identity mismatch");
        }

        using var reader = new StreamReader(client);
        await client.WriteAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request) + "\n"), timeout.Token);
        var line = await reader.ReadLineAsync(timeout.Token) ?? throw new IOException("Worker disconnected");
        var reply = JsonSerializer.Deserialize<Reply>(line) ?? throw new IOException("Missing reply");
        if (
            reply.Mode != location.Mode
            || reply.Run != request.Run
            || reply.Session != location.Session
            || reply.Protocol != Version
        )
        {
            throw new IOException("Mismatched response");
        }

        Console.WriteLine(line);
        return reply.Status is "blocked" or "failed" ? 2 : 0;
    }

    private static void CheckChildProbe()
    {
        if (
            !ChildViewer.ChildAbsent(false, uint.MaxValue, 1168)
            || !ChildViewer.ChildAbsent(true, uint.MaxValue, 0)
            || ChildViewer.ChildAbsent(false, uint.MaxValue, 5)
            || ChildViewer.ChildAbsent(true, 2, 0)
        )
        {
            throw new InvalidOperationException("Child session detection failed");
        }
    }

    private static async Task<int> SelfTest()
    {
        var session = Process.GetCurrentProcess().SessionId;
        var location = new Location("offline", session);
        Observation.Test();
        CheckChildProbe();
        Inspection.ValidateOffline();
        var job = new Jobs(location);
        var run = Guid.NewGuid();
        var request = new Request(Version, "status", run, location);
        using var server = new NamedPipeServerStream(
            Pipe(session) + run,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly
        );
        using var client = new NamedPipeClientStream(
            ".",
            Pipe(session) + run,
            PipeDirection.InOut,
            PipeOptions.Asynchronous
        );
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var wait = server.WaitForConnectionAsync(timeout.Token);
        await client.ConnectAsync(timeout.Token);
        await wait;
        var handling = Task.Run(() => Exchange(server, job, timeout.Token));
        using var reader = new StreamReader(client);
        var receiving = reader.ReadLineAsync(timeout.Token).AsTask();
        await client.WriteAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request) + "\n"), timeout.Token);
        await handling;
        var reply = JsonSerializer.Deserialize<Reply>((await receiving)!);
        if (
            reply?.Run != run
            || reply.Status != "idle"
            || job.Execute(request with { Operation = "fixture" }).Status != "blocked"
        )
        {
            throw new InvalidOperationException("Transport check failed");
        }

        if (job.Execute(request with { Target = location with { Session = session + 1 } }).Status != "blocked")
        {
            throw new InvalidOperationException("Cross-session call accepted");
        }

        Console.WriteLine("Pipe round trip passed. Unverified dispatch blocked.");
        return 0;
    }
}

internal sealed record Request(int Protocol, string Operation, Guid Run, Location Target, string? BindingHash = null);

internal sealed record Reply(
    string Mode,
    int Session,
    Guid Run,
    string Status,
    string? Detail = null,
    string? Hash = null,
    string? MetadataHash = null,
    string? BindingHash = null,
    int Protocol = Program.Version
);

internal sealed record Location(string Mode, int Session, uint Parent = 0)
{
    [DllImport("wtsapi32.dll")]
    private static extern bool WTSGetChildSessionId(out uint id);

    [DllImport("kernel32.dll")]
    private static extern uint WTSGetActiveConsoleSessionId();

    internal static uint ActiveConsole() => WTSGetActiveConsoleSessionId();

    internal void CheckParent()
    {
        if (Mode == "child" && (!WTSGetChildSessionId(out var child) || child != Session))
        {
            throw new InvalidOperationException("Expected a child of the calling session");
        }
    }

    internal void Require()
    {
        using var current = Process.GetCurrentProcess();
        if (Session <= 0 || current.SessionId != Session || !Environment.UserInteractive)
        {
            throw new InvalidOperationException("Worker must run on the selected interactive desktop");
        }

        Connection.RequireActive(Session);
        var console = ActiveConsole();
        var isolated = Mode switch
        {
            "child" => console is > 0 and < uint.MaxValue && console == Parent && console != Session,
            "remote" => Environment.MachineName.Equals("eugene-gaming", StringComparison.OrdinalIgnoreCase)
                && console == Session,
            _ => false,
        };
        if (!isolated || Win32Desktop.GetForegroundWindow() == 0)
        {
            throw new InvalidOperationException("Isolation unavailable");
        }
    }
}
