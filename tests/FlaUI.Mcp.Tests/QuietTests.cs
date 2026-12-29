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
        using var sessions = new SessionManager(null, ProcessPolicy.AllowAll);
        registry.RegisterTool(new SnapshotTool(sessions, new ElementRegistry()));
        registry.RestrictToInspection();
        var blocked = await registry.ExecuteToolAsync(name, JsonSerializer.Deserialize<JsonElement>(args));
        Assert.True(blocked.IsError);
        Assert.Contains("quiet mode", blocked.Content.Single().Text);
        var next = await registry.ExecuteToolAsync(
            "windows_snapshot",
            JsonSerializer.SerializeToElement(new { handle = "w1", maxDepth = 65 })
        );
        Assert.Contains("maxDepth", next.Content.Single().Text);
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
