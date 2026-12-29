using System.Drawing;
using FlaUI.Mcp.Isolation;
using Xunit;

namespace FlaUI.Mcp.Tests;

public sealed class IsolationEvidenceTests
{
    [Fact]
    public void DetectsEachKindOfInterferenceAndUnknownReadings()
    {
        var start = new IsolationSample(10, 11, new Point(5, 8), 99, "current");
        Assert.Empty(start.Changes(start));
        Assert.Equal("foreground", Assert.Single(start.Changes(start with { Foreground = 12 })));
        Assert.Equal("focus", Assert.Single(start.Changes(start with { Focus = 15 })));
        Assert.Equal("cursor", Assert.Single(start.Changes(start with { Cursor = Point.Empty })));
        Assert.Equal("clipboard", Assert.Single(start.Changes(start with { Clipboard = 100 })));
        Assert.Contains("desktop", start.Changes(start with { Desktop = "other" }));
        var lost = start with { Focus = 0 };
        Assert.Contains("unknown-state", lost.Changes(lost));
    }

    [Fact]
    public void OnlyANewStableMarkerMatchesItsExpectedPixels()
    {
        var frame = Color.FromArgb(80, 128, 32);
        Assert.True(IsolationSample.Matches(9, 9, 8, frame));
        Assert.False(IsolationSample.Matches(9, 9, 9, frame));
        Assert.False(IsolationSample.Matches(9, 10, 8, frame));
        Assert.False(IsolationSample.Matches(10, 10, 9, frame));
        Assert.False(IsolationSample.Matches(73, 73, 9, frame));
        Assert.False(IsolationSample.Matches(9, 9, 8, Color.Black));
    }
}
