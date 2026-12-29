namespace IsolatedWorker;

internal sealed partial class Jobs
{
    internal static void TestLifecycle()
    {
        long now = 0;
        using var lifetime = new RunLifetime(() => now);
        now += 9999;
        lifetime.Refresh();
        now += 9999;
        lifetime.Check(0);
        now += 1;
        lifetime.Refresh();
        lifetime.Refresh();
        RequireStopped(lifetime);

        using var capped = new RunLifetime(() => now);
        for (var index = 0; index < 12; index++)
        {
            now += 5000;
            capped.Refresh();
        }

        RequireStopped(capped);
        using var interrupted = new RunLifetime(() => now);
        try
        {
            interrupted.Check(1);
            throw new InvalidDataException("Input did not stop the worker");
        }
        catch (InvalidOperationException)
        {
            RequireStopped(interrupted);
        }

        var root = Directory.CreateTempSubdirectory("worker-lifecycle-");
        try
        {
            var location = new Location("offline", 1);
            var errors = new List<string>();
            var worker = new Jobs(location) { Home = root.FullName, Log = errors.Add };
            var request = new Request(Program.Version, "result", Guid.NewGuid(), location);
            worker.TestCancelledReceipt(request);
            worker.TestFailedPublication(request with { Run = Guid.NewGuid() });
            if (errors.Count != 1)
            {
                throw new InvalidDataException("Unexpected receipt failure count");
            }
        }
        finally
        {
            root.Delete(true);
        }
    }

    private static void RequireStopped(RunLifetime lifetime)
    {
        try
        {
            lifetime.Check(0);
            throw new InvalidDataException("Stopped run resumed");
        }
        catch (OperationCanceledException) when (lifetime.Token.IsCancellationRequested)
        {
            // Expected even after a late poll.
        }
    }

    private string ReserveOffline(Request request)
    {
        active = request.Run;
        var folder = Folder(active);
        Directory.CreateDirectory(folder);
        File.Create(Path.Combine(folder, "started")).Dispose();
        running = new RunLifetime(() => 0);
        return folder;
    }

    private void TestCancelledReceipt(Request request)
    {
        var folder = ReserveOffline(request);
        Execute(request with { Operation = "cancel" });
        Execute(request);
        RequireStopped(running!);
        Publish(folder, Report(request.Run, "unverified") with { Hash = new string('A', 64) });
        if (Execute(request) is not { Status: "pending", Hash: null } || running != null)
        {
            throw new InvalidDataException("Cancelled evidence was published");
        }
    }

    private void TestFailedPublication(Request request)
    {
        var folder = ReserveOffline(request);
        var partial = Path.Combine(folder, "result.partial");
        File.WriteAllText(partial, "prior");
        Publish(folder, Report(request.Run, "completed"));
        if (
            running != null
            || File.ReadAllText(partial) != "prior"
            || Execute(request).Status != "pending"
            || Execute(request with { Operation = "fixture" }).Status != "blocked"
        )
        {
            throw new InvalidDataException("Failed publication lost its reservation");
        }
    }
}
