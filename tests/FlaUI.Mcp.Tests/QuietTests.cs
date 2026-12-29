using System.Drawing;
using System.Text.Json;
using FlaUI.Mcp.Core;
using FlaUI.Mcp.Tools;
using Xunit;

namespace FlaUI.Mcp.Tests;

public sealed class QuietTests
{
    [Fact]
    public void OwnedEvidenceRequestsCannotFallBackToTheScreen()
    {
        var args = JsonSerializer.SerializeToElement(ScreenshotTool.QuietWindow("w1", "proof.png"));
        Assert.Equal("w1", args.GetProperty("handle").GetString());
        Assert.Equal("proof.png", args.GetProperty("savePath").GetString());
        Assert.True(args.GetProperty("strictNative").GetBoolean());
        Assert.True(args.GetProperty("includeMetadata").GetBoolean());
        Assert.False(args.TryGetProperty("parkPointer", out _));
    }

    [Theory]
    [InlineData("windows_launch", "{}")]
    [InlineData("windows_batch", "{}")]
    [InlineData("windows_snapshot", "{}")]
    [InlineData("windows_screenshot", """{"handle":"w1","background":true}""")]
    [InlineData("windows_screenshot", """{"handle":"w1","strictNative":true,"parkPointer":true}""")]
    [InlineData("windows_screenshot", """{"handle":"w1","strictNative":true,"ref":"x"}""")]
    [InlineData("windows_screenshot", """{"handle":"w1","strictNative":true,"fullScreen":true}""")]
    public async Task RefusesBeforeDispatchAndAcceptsTheNextIndependentRead(string name, string args)
    {
        var registry = new ToolRegistry();
        var calls = new List<string>();
        registry.RegisterTool(new RecordingTool("windows_screenshot", calls));
        registry.RegisterTool(new RecordingTool("windows_launch", calls));
        registry.RestrictToInspection();
        var blocked = await registry.ExecuteToolAsync(name, JsonSerializer.Deserialize<JsonElement>(args));
        Assert.True(blocked.IsError);
        Assert.Contains("quiet mode", blocked.Content.Single().Text);
        Assert.Empty(calls);
        Assert.Equal("windows_screenshot", Assert.Single(registry.GetToolDefinitions()).Name);
        var next = await registry.ExecuteToolAsync(
            "windows_screenshot",
            JsonSerializer.SerializeToElement(ScreenshotTool.QuietWindow("w1", "proof.png"))
        );
        Assert.False(next.IsError == true);
        Assert.Equal("windows_screenshot", Assert.Single(calls));
    }

    private sealed class RecordingTool(string name, List<string> calls) : ToolBase
    {
        public override string Name => name;
        public override string Description => "Record dispatch";
        public override object InputSchema => new { };

        public override Task<McpToolResult> ExecuteAsync(JsonElement? arguments)
        {
            calls.Add(name);
            return Task.FromResult(TextResult("observed"));
        }
    }

    [Theory]
    [InlineData("null")]
    [InlineData("0")]
    [InlineData("65")]
    [InlineData("2.5")]
    [InlineData("999999999999999999")]
    [InlineData("\"10\"")]
    public async Task MalformedDepthIsRejectedBeforeResolvingAWindow(string value)
    {
        using var sessions = new SessionManager(null, ProcessPolicy.AllowAll);
        var tool = new SnapshotTool(sessions, new ElementRegistry());
        var result = await tool.ExecuteAsync(JsonSerializer.Deserialize<JsonElement>("{\"maxDepth\":" + value + "}"));
        Assert.True(result.IsError);
        Assert.Contains("maxDepth", result.Content.Single().Text);
    }

    [Fact]
    public void StrictCaptureRequiresMoreThanUniformOrSparsePixels()
    {
        using var bitmap = new Bitmap(32, 32);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.Clear(Color.White);
        Assert.False(NativeWindowCapture.HasDetail(bitmap));
        graphics.Clear(Color.Black);
        Assert.False(NativeWindowCapture.HasDetail(bitmap));
        bitmap.SetPixel(3, 3, Color.White);
        Assert.False(NativeWindowCapture.HasDetail(bitmap));
        graphics.FillRectangle(Brushes.Blue, 5, 5, 15, 15);
        Assert.True(NativeWindowCapture.HasDetail(bitmap));
    }

    [Fact]
    public void CloakedWindowsRequireAnExplicitOtherDesktopMatch()
    {
        Assert.True(DesktopMembership.Include(false, false, () => throw new InvalidOperationException()));
        Assert.False(DesktopMembership.Include(true, false, () => throw new InvalidOperationException()));
        Assert.False(DesktopMembership.Include(true, true, () => "unknown"));
        Assert.False(DesktopMembership.Include(true, true, () => "current"));
        Assert.True(DesktopMembership.Include(true, true, () => "other"));
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 2)]
    public async Task FailedSnapshotRetainsErrorAndHonorsStop(bool stop, int expected)
    {
        var rows = JsonSerializer.Deserialize<JsonElement[]>(
            """[{"action":"snapshot","handle":"missing","maxDepth":31},{"action":"snapshot","handle":"ok"}]"""
        )!;
        var calls = new List<JsonElement>();
        var result = await BatchTool.ExecuteRows(
            rows,
            (_, args) =>
            {
                calls.Add(args);
                return Task.FromResult(new McpToolResult { IsError = calls.Count == 1, Content = [] });
            },
            stop
        );
        Assert.True(result.IsError);
        Assert.Equal(expected, calls.Count);
        Assert.Equal(31, calls[0].GetProperty("maxDepth").GetInt32());
    }
}
