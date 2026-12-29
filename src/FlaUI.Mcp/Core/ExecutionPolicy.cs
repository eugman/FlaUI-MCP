namespace FlaUI.Mcp.Core;

public enum ExecutionMode
{
    Auto,
    Background,
    ChildSession,
    Remote,
    Foreground,
}

/// <summary>Observations supplied by a host. Routing never grants permission.</summary>
public sealed record WorkerLocation(ExecutionMode Mode, string Machine, int Session, bool Available, bool Verified);

public sealed record ExecutionStep(string Id, string[] DependsOn, bool Quiet);

public sealed record StepReport(string Id, string Status, string? Detail = null);

public sealed record CaptureObservation(string Target, string State, string Hash);

/// <summary>Pin one route per owned run. Unknown outcomes stop even independent dispatch.</summary>
public sealed class ExecutionPolicy
{
    private readonly WorkerLocation location;
    private readonly Func<WorkerLocation> observe;
    private int started;

    public ExecutionPolicy(WorkerLocation location, Func<WorkerLocation> observe)
    {
        this.location = location;
        this.observe = observe;
    }

    private static bool Valid(WorkerLocation worker) =>
        worker.Verified && worker.Available && worker.Session > 0 && Identified(worker);

    private static bool Identified(WorkerLocation worker) =>
        !string.IsNullOrWhiteSpace(worker.Machine) && Enum.IsDefined(worker.Mode) && worker.Mode != ExecutionMode.Auto;

    public static WorkerLocation? Select(ExecutionMode mode, bool quiet, IEnumerable<WorkerLocation> workers)
    {
        var candidates = workers.Where(Valid).ToArray();
        if (mode == ExecutionMode.Auto)
        {
            var order = quiet
                ? new[] { ExecutionMode.Background, ExecutionMode.ChildSession, ExecutionMode.Remote }
                : new[] { ExecutionMode.ChildSession, ExecutionMode.Remote };

            return order.Select(m => candidates.FirstOrDefault(w => w.Mode == m)).FirstOrDefault(w => w != null);
        }

        return candidates.FirstOrDefault(w => w.Mode == mode);
    }

    public async Task<IReadOnlyList<StepReport>> Run(
        IReadOnlyList<ExecutionStep> steps,
        Func<ExecutionStep, CancellationToken, Task<StepReport>> dispatch,
        CancellationToken token
    )
    {
        steps = steps.Select(step => step with { DependsOn = [.. step.DependsOn] }).ToArray();
        Validate(steps);
        if (Interlocked.Exchange(ref started, 1) != 0)
        {
            throw new InvalidOperationException("A dispatched plan cannot be replayed.");
        }

        var done = new HashSet<string>(StringComparer.Ordinal);
        var results = new List<StepReport>();
        var stopped = false;
        foreach (var step in steps)
        {
            stopped |= token.IsCancellationRequested;
            if (stopped || !step.DependsOn.All(done.Contains))
            {
                results.Add(new(step.Id, "blocked", stopped ? "inspect-before-resuming" : "dependency"));
                continue;
            }

            StepReport result;
            try
            {
                result = await DispatchOne(step, dispatch, token);
            }
            catch (Exception ex)
            {
                result = new(step.Id, "pending", ex.GetType().Name);
            }

            results.Add(result);
            stopped = result.Status is not ("completed" or "blocked" or "unverified" or "rejected");
            if (result.Status == "completed")
            {
                done.Add(step.Id);
            }
        }

        return results;
    }

    private static void Validate(IReadOnlyList<ExecutionStep> steps)
    {
        var prior = new HashSet<string>(StringComparer.Ordinal);
        ArgumentOutOfRangeException.ThrowIfZero(steps.Count);
        foreach (var step in steps)
        {
            if (string.IsNullOrWhiteSpace(step.Id) || !step.DependsOn.All(prior.Contains) || !prior.Add(step.Id))
            {
                throw new ArgumentException("Expected unique step IDs and earlier dependencies.", nameof(steps));
            }
        }
    }

    private async Task<StepReport> DispatchOne(
        ExecutionStep step,
        Func<ExecutionStep, CancellationToken, Task<StepReport>> dispatch,
        CancellationToken token
    )
    {
        if (location.Mode == ExecutionMode.Background && !step.Quiet)
        {
            return new(step.Id, "blocked", "requires-isolation");
        }

        if (!Valid(location))
        {
            return new(step.Id, "blocked", "unverified-backend");
        }

        if (observe() != location)
        {
            return new(step.Id, "pending", "session-changed");
        }

        var result = await dispatch(step, token);
        return result.Id == step.Id && observe() == location ? result : new(step.Id, "pending", "identity-changed");
    }

    private static bool Incomplete(CaptureObservation capture) =>
        string.IsNullOrWhiteSpace(capture.Target)
        || string.IsNullOrWhiteSpace(capture.State)
        || string.IsNullOrWhiteSpace(capture.Hash);

    /// <summary>Identical pixels are inconclusive after a transition. Require independent image verification.</summary>
    public static string Assess(
        CaptureObservation? prior,
        CaptureObservation current,
        string target,
        string state,
        bool? visualMatch
    )
    {
        if (current.Target != target || current.State != state || visualMatch == false || Incomplete(current))
        {
            return "rejected";
        }

        if (prior?.Target == target && prior.State != state && prior.Hash == current.Hash)
        {
            return "unverified";
        }

        return visualMatch == true ? "verified" : "unverified";
    }
}
