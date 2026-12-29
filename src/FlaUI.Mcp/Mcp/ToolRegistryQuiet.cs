using System.Text.Json;

namespace FlaUI.Mcp;

public partial class ToolRegistry
{
    private bool inspectionOnly;

    /// <summary>Restrict this registry for its lifetime. No grant can enable input in this worker.</summary>
    internal void RestrictToInspection() => inspectionOnly = true;

    private static bool Inspectable(string name) =>
        name is "windows_list_windows" or "windows_operation_status" || NeedsHandle(name);

    private static bool NeedsHandle(string name) =>
        name is "windows_snapshot" or "windows_find" or "windows_screenshot";

    private static bool QuietRequest(string name, JsonElement? arguments)
    {
        if (!NeedsHandle(name))
        {
            return Inspectable(name);
        }

        if (
            arguments is not { ValueKind: JsonValueKind.Object } args
            || !args.TryGetProperty("handle", out var handle)
            || handle.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(handle.GetString())
        )
        {
            return false;
        }

        return name != "windows_screenshot" || StrictWindow(args);
    }

    private static bool StrictWindow(JsonElement args)
    {
        if (!args.TryGetProperty("strictNative", out var strict) || strict.ValueKind != JsonValueKind.True)
        {
            return false;
        }

        return !args.TryGetProperty("ref", out _)
            && Disabled(args, "parkPointer")
            && Disabled(args, "fullScreen")
            && Disabled(args, "allowOccludedPixels");
    }

    private static bool Disabled(JsonElement args, string key) =>
        !args.TryGetProperty(key, out var value) || value.ValueKind == JsonValueKind.False;
}
