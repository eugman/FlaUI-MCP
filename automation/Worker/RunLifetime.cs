namespace IsolatedWorker;

internal sealed class RunLifetime : IDisposable
{
    private readonly Lock gate = new();
    private const int CoordinatorTimeout = 10000;
    private readonly CancellationTokenSource stop = new(CoordinatorTimeout);
    private readonly long deadline;
    private readonly Func<long> clock;
    private long last;

    internal RunLifetime(Func<long> clock)
    {
        this.clock = clock;
        last = clock();
        deadline = last + 60000;
    }

    internal CancellationToken Token => stop.Token;

    internal bool Expired => Observe(false);

    internal void Refresh() => Observe(true);

    // A delayed poll must never revive a run whose coordinator has already gone silent.
    private bool Observe(bool refresh)
    {
        lock (gate)
        {
            var now = clock();
            if (now - last >= CoordinatorTimeout || now >= deadline)
            {
                Cancel();
            }
            else if (refresh && !stop.IsCancellationRequested)
            {
                last = now;
                // Interrupt a stalled provider's owned fixture even without another poll.
                stop.CancelAfter((int)Math.Min(CoordinatorTimeout, deadline - now));
            }

            return stop.IsCancellationRequested;
        }
    }

    internal void Check(long sequence)
    {
        if (sequence != 0)
        {
            Cancel();
            throw new InvalidOperationException("Physical input detected");
        }

        if (Expired)
        {
            Token.ThrowIfCancellationRequested();
        }
    }

    internal void Cancel() => stop.Cancel();

    public void Dispose() => stop.Dispose();
}
