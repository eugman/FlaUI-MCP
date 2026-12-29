using FlaUI.Mcp.Core;
using Xunit;

namespace FlaUI.Mcp.Tests;

public sealed class ExecutionPolicyTests
{
    private static readonly WorkerLocation Local = new(ExecutionMode.Background, "local", 1, true, true);
    private static readonly WorkerLocation Remote = new(ExecutionMode.Remote, "other", 2, true, true);

    [Fact]
    public void AutomaticRoutingNeverTakesTheForegroundOrSessionZero()
    {
        var foreground = Local with { Mode = ExecutionMode.Foreground };
        Assert.Null(
            ExecutionPolicy.Select(ExecutionMode.Auto, false, [Local, foreground, Remote with { Session = 0 }])
        );
        Assert.Equal(Remote, ExecutionPolicy.Select(ExecutionMode.Auto, false, [foreground, Remote]));
        Assert.Equal(Local, ExecutionPolicy.Select(ExecutionMode.Auto, true, [Remote, Local]));
    }

    [Fact]
    public async Task BlockedStepsSkipDependentsAndAllowIndependentReadsOnce()
    {
        var policy = new ExecutionPolicy(Local, () => Local);
        ExecutionStep[] steps = [new("move", [], false), new("dependent", ["move"], true), new("read", [], true)];
        var calls = new List<string>();
        Task<StepReport> Run(ExecutionStep step, CancellationToken token)
        {
            calls.Add(step.Id);
            return Task.FromResult(new StepReport(step.Id, "completed"));
        }

        var result = await policy.Run(steps, Run, default);
        Assert.Equal(["blocked", "blocked", "completed"], result.Select(x => x.Status));
        Assert.Equal("read", Assert.Single(calls));
        await Assert.ThrowsAsync<InvalidOperationException>(() => policy.Run(steps, Run, default));
    }

    [Fact]
    public async Task SessionLossDuringDispatchStopsEvenIndependentInput()
    {
        var live = Remote;
        var count = 0;
        var rows = await new ExecutionPolicy(Remote, () => live).Run(
            [new("first", [], false), new("second", [], false)],
            (step, _) =>
            {
                count++;
                live = live with { Session = 3 };
                return Task.FromResult(new StepReport(step.Id, "completed"));
            },
            default
        );
        Assert.Equal(1, count);
        Assert.Equal(["pending", "blocked"], rows.Select(r => r.Status));
    }

    [Fact]
    public async Task UncertainTransportPreservesCompletedWork()
    {
        Assert.Null(ExecutionPolicy.Select((ExecutionMode)999, false, [Remote with { Mode = (ExecutionMode)999 }]));
        Assert.Null(ExecutionPolicy.Select(ExecutionMode.Auto, false, [Remote with { Machine = " " }]));
        var result = await new ExecutionPolicy(Remote, () => Remote).Run(
            [new("one", [], false), new("two", [], false), new("three", [], true)],
            (step, _) =>
                step.Id == "one" ? Task.FromResult(new StepReport(step.Id, "completed")) : throw new IOException(),
            default
        );
        Assert.Equal(["completed", "pending", "blocked"], result.Select(r => r.Status));
        Assert.Equal("rejected", ExecutionPolicy.Assess(null, new("", "", " "), "", "", true));
    }

    [Fact]
    public async Task CancellationDuringDispatchDoesNotErasePriorResults()
    {
        using var stop = new CancellationTokenSource();
        var reports = await new ExecutionPolicy(Remote, () => Remote).Run(
            [new("first", [], false), new("cancel", [], false), new("last", [], true)],
            async (step, token) =>
            {
                if (step.Id == "cancel")
                {
                    await stop.CancelAsync();
                    token.ThrowIfCancellationRequested();
                }

                return new StepReport(step.Id, "completed");
            },
            stop.Token
        );
        Assert.Equal(["completed", "pending", "blocked"], reports.Select(r => r.Status));
    }

    [Fact]
    public void HashAloneCannotVerifyVisualState()
    {
        var first = new CaptureObservation("owned", "page1", "a");
        var second = first with { State = "page2" };
        Assert.Equal("unverified", ExecutionPolicy.Assess(first, second, "owned", "page2", true));
        Assert.Equal("rejected", ExecutionPolicy.Assess(first, second, "other", "page2", true));
        Assert.Equal("verified", ExecutionPolicy.Assess(first, first, "owned", "page1", true));
        Assert.Equal("unverified", ExecutionPolicy.Assess(null, first, "owned", "page1", null));
    }
}
