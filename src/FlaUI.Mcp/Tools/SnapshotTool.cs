using System.Text.Json;
using FlaUI.Core.AutomationElements;
using FlaUI.Mcp.Core;

namespace FlaUI.Mcp.Tools;

/// <summary>
/// Inspect unfamiliar accessibility structure with fresh element refs.
/// </summary>
public class SnapshotTool : ToolBase
{
    private readonly SessionManager _sessionManager;
    private readonly ElementRegistry _elementRegistry;
    private readonly PendingInvokeTracker _invokeTracker;

    public SnapshotTool(
        SessionManager sessionManager,
        ElementRegistry elementRegistry,
        PendingInvokeTracker? invokeTracker = null
    )
    {
        _sessionManager = sessionManager;
        _elementRegistry = elementRegistry;
        _invokeTracker = invokeTracker ?? new PendingInvokeTracker();
    }

    public override string Name => "windows_snapshot";

    protected override bool Observation => true;

    public override McpToolAnnotations Annotations => McpToolAnnotations.ReadOnly;

    public override string Description =>
        "Capture accessibility snapshot of a window. Returns a structured tree with element refs "
        + "that can be used with windows_click, windows_type, etc. Prefer windows_find for known "
        + "selectors and compact state; use this to explore unfamiliar structure. A new snapshot invalidates earlier refs for that window.";

    public override object InputSchema => ToolSchema.For<Arguments>();

    /// <summary>The tool's arguments; its schema is generated from them.</summary>
    internal sealed record Arguments
    {
        [ToolDoc("Window handle from windows_launch or windows_list_windows. If omitted, uses the foreground window.")]
        public string? Handle { get; init; }

        [ToolRange(1, Maximum = 64)]
        [ToolDoc("Maximum tree depth (default 10). Node and character budgets still apply.")]
        public int? MaxDepth { get; init; }

        [ToolRange(1, Maximum = 100000)]
        [ToolDoc("Client-side node budget (default 3000); cannot interrupt a blocking provider call.")]
        public int? MaxNodes { get; init; }

        [ToolRange(256, Maximum = 1000000)]
        [ToolDoc("Output character budget including partial-result notice (default 20000).")]
        public int? MaxCharacters { get; init; }
    }

    public override Task<McpToolResult> ExecuteAsync(JsonElement? arguments)
    {
        if (arguments is { } args && args.TryGetProperty("ref", out _))
        {
            return Task.FromResult(
                ErrorResult("Snapshot does not support ref; use handle or omit both for the foreground window")
            );
        }

        var depth = 10;
        if (
            arguments is { } supplied
            && supplied.TryGetProperty("maxDepth", out var value)
            && !TryDepth(value, out depth)
        )
        {
            return Task.FromResult(ErrorResult(RefusalCodes.InvalidArguments, "maxDepth must be between 1 and 64"));
        }

        return Capture(arguments, depth);
    }

    private static bool TryDepth(JsonElement value, out int depth)
    {
        depth = 0;
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out depth) && depth is >= 1 and <= 64;
    }

    private Task<McpToolResult> Capture(JsonElement? arguments, int depth)
    {
        var handle = GetStringArgument(arguments, "handle");
        try
        {
            Window? window;
            if (!string.IsNullOrEmpty(handle))
            {
                // Walking a blocked provider's tree would hang until the global timeout.
                if (_invokeTracker.TryGetPending(_sessionManager.GetWindowProcessId(handle), out var pending))
                {
                    return Task.FromResult(BlockedResult(pending));
                }

                window = _sessionManager.GetWindow(handle);
                if (window == null)
                {
                    return Task.FromResult(ErrorResult($"Window not found: {handle}"));
                }
            }
            else
            {
                // Resolve the foreground window through Win32; a focused-element walk can hang on unrelated apps.
                var foreground = InputDesktop.Current.Foreground();
                if (OperationContext.Current.Value is { } operation)
                {
                    var target = _sessionManager.ResolveNativeTarget(
                        foreground,
                        InputDesktop.Current.ProcessOf(foreground)
                    );
                    operation.ProcessId = target?.ProcessId ?? 0;
                    operation.ProcessStartedTicks = target?.StartedTicks ?? 0;
                }

                window = foreground == 0 ? null : _sessionManager.Automation.FromHandle(foreground)?.AsWindow();
                if (window == null)
                {
                    return Task.FromResult(
                        ErrorResult(
                            "No window specified and no foreground window found. Use windows_list_windows to see available windows."
                        )
                    );
                }

                // Registration applies the app allowlist.
                handle = _sessionManager.RegisterWindow(window);
            }

            var builder = new SnapshotBuilder(_elementRegistry, depth);
            var snapshot = builder.BuildSnapshot(
                handle,
                window,
                GetArgument<int?>(arguments, "maxNodes") ?? 3000,
                GetArgument<int?>(arguments, "maxCharacters") ?? 20000,
                _sessionManager.GetWindowHwnd(handle)
            );
            return Task.FromResult(TextResult(snapshot));
        }
        catch (Exception ex)
        {
            return Task.FromResult(ErrorResult($"Failed to capture snapshot: {ex.Message}"));
        }
    }
}
