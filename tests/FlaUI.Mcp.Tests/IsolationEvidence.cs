using System.Drawing;

namespace FlaUI.Mcp.Isolation;

internal sealed record IsolationSample(long Foreground, long Focus, Point Cursor, uint Clipboard, string Desktop)
{
    public bool Reliable => Foreground != 0 && Focus != 0 && Clipboard != 0 && Desktop == "current";

    public string[] Changes(IsolationSample sample)
    {
        var changes = new List<string>();
        if (!Reliable || !sample.Reliable)
        {
            changes.Add("unknown-state");
        }

        if (Foreground != sample.Foreground)
        {
            changes.Add("foreground");
        }

        if (Focus != sample.Focus)
        {
            changes.Add("focus");
        }

        if (Cursor != sample.Cursor)
        {
            changes.Add("cursor");
        }

        if (Clipboard != sample.Clipboard)
        {
            changes.Add("clipboard");
        }

        if (Desktop != sample.Desktop)
        {
            changes.Add("desktop");
        }

        return changes.ToArray();
    }

    /// <summary>The WPF fixture encodes its six-bit phase as three base-four digits.</summary>
    public static bool Matches(int before, int after, int previous, Color pixel)
    {
        if (before != after || before <= previous || before is < 1 or > 63)
        {
            return false;
        }

        int Channel(int shift) => 32 + 48 * ((before >> shift) & 3);
        return Math.Abs(pixel.R - Channel(0)) < 8
            && Math.Abs(pixel.G - Channel(2)) < 8
            && Math.Abs(pixel.B - Channel(4)) < 8;
    }
}
