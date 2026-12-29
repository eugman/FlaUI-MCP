using System.Text.Json;
using System.Text.Json.Serialization;

namespace FlaUI.Mcp;

/// <summary>
/// MCP Protocol message types and JSON-RPC handling
/// </summary>
public static class McpProtocol
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
    };
}

// JSON-RPC request
public record JsonRpcRequest
{
    [JsonPropertyName("jsonrpc")]
    public string JsonRpc { get; init; } = "2.0";

    [JsonPropertyName("id")]
    public JsonElement? Id { get; init; }

    [JsonPropertyName("method")]
    public string Method { get; init; } = "";

    [JsonPropertyName("params")]
    public JsonElement? Params { get; init; }
}

// JSON-RPC response
public record JsonRpcResponse
{
    [JsonPropertyName("jsonrpc")]
    public string JsonRpc { get; init; } = "2.0";

    [JsonPropertyName("id")]
    public JsonElement? Id { get; init; }

    [JsonPropertyName("result")]
    public object? Result { get; init; }

    [JsonPropertyName("error")]
    public JsonRpcError? Error { get; init; }
}

public record JsonRpcError
{
    [JsonPropertyName("code")]
    public int Code { get; init; }

    [JsonPropertyName("message")]
    public string Message { get; init; } = "";

    [JsonPropertyName("data")]
    public object? Data { get; init; }
}

// MCP-specific types
public record McpServerInfo
{
    [JsonPropertyName("name")]
    public string Name { get; init; } = "flaui-mcp";

    [JsonPropertyName("version")]
    public string Version { get; init; } = "0.1.0";
}

public record McpCapabilities
{
    [JsonPropertyName("experimental")]
    public Dictionary<string, object>? Experimental { get; init; }

    [JsonPropertyName("tools")]
    public ToolsCapability? Tools { get; init; }
}

public record ToolsCapability
{
    [JsonPropertyName("listChanged")]
    public bool ListChanged { get; init; } = false;
}

public record McpInitializeResult
{
    [JsonPropertyName("protocolVersion")]
    public string ProtocolVersion { get; init; } = "2024-11-05";

    [JsonPropertyName("capabilities")]
    public McpCapabilities Capabilities { get; init; } = new();

    [JsonPropertyName("serverInfo")]
    public McpServerInfo ServerInfo { get; init; } = new();
}

public record McpTool
{
    [JsonPropertyName("name")]
    public string Name { get; init; } = "";

    [JsonPropertyName("description")]
    public string Description { get; init; } = "";

    [JsonPropertyName("inputSchema")]
    public object InputSchema { get; init; } = new { type = "object" };

    [JsonPropertyName("annotations")]
    public McpToolAnnotations? Annotations { get; init; }
}

/// <summary>
/// MCP tool annotations: hints that let a client tell a failed observation (safe to retry) from a
/// failed mutation (inspect before retrying). Hints, not guarantees.
/// </summary>
public record McpToolAnnotations
{
    /// <summary>Observes only; never sends input or changes the app.</summary>
    [JsonPropertyName("readOnlyHint")]
    public bool? ReadOnlyHint { get; init; }

    /// <summary>Can remove or overwrite existing content (close a window, replace text, arbitrary keys or clicks).</summary>
    [JsonPropertyName("destructiveHint")]
    public bool? DestructiveHint { get; init; }

    /// <summary>Repeating the call with the same arguments has no further effect.</summary>
    [JsonPropertyName("idempotentHint")]
    public bool? IdempotentHint { get; init; }

    /// <summary>Reaches beyond the local desktop session.</summary>
    [JsonPropertyName("openWorldHint")]
    public bool? OpenWorldHint { get; init; }

    /// <summary>Reads the app's state; a successful call is evidence of what is on screen.</summary>
    [JsonPropertyName("observationHint"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? ObservationHint { get; init; }

    /// <summary>Usable while an app's UI Automation provider is blocked (Win32 only, by handle).</summary>
    [JsonPropertyName("recoveryHint"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? RecoveryHint { get; init; }

    /// <summary>Arguments that make an otherwise observing call change the desktop (screenshot parkPointer).</summary>
    [JsonPropertyName("mutatingWhenArgument"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? MutatingWhenArgument { get; init; }

    /// <summary>
    /// Set by status tools: read-only tools that report on other calls. With <see cref="ReadOnlyHint"/>
    /// true, the server answers them at once, never refused for capacity and never waiting for the serial
    /// slot. Not sent to clients.
    /// </summary>
    [JsonIgnore]
    public bool StatusHint { get; init; }

    public static readonly McpToolAnnotations ReadOnly = new()
    {
        ReadOnlyHint = true,
        DestructiveHint = false,
        IdempotentHint = true,
        OpenWorldHint = false,
    };

    /// <summary>A read-only tool that reports on other calls; see <see cref="StatusHint"/>.</summary>
    public static readonly McpToolAnnotations Status = ReadOnly with { StatusHint = true };

    /// <summary>A tool that sends input or changes the app.</summary>
    public static McpToolAnnotations Input(bool destructive, bool idempotent = false) =>
        new()
        {
            ReadOnlyHint = false,
            DestructiveHint = destructive,
            IdempotentHint = idempotent,
            OpenWorldHint = false,
        };
}

public record McpToolsListResult
{
    [JsonPropertyName("tools")]
    public List<McpTool> Tools { get; init; } = new();
}

public record McpToolCallParams
{
    [JsonPropertyName("name")]
    public string Name { get; init; } = "";

    [JsonPropertyName("arguments")]
    public JsonElement? Arguments { get; init; }
}

public record McpToolResult
{
    /// <summary>In-process access to screenshot metadata already carried in the wire content.</summary>
    [JsonIgnore]
    public System.Text.Json.JsonElement? CaptureMetadata { get; init; }

    [JsonIgnore]
    public Core.ToolOutcome? Outcome { get; init; }

    // Clients that show structuredContent instead of content would otherwise
    // never see the tool's own message, such as "Selected X" or why a click fell back.
    [JsonPropertyName("structuredContent")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Core.ToolOutcome? StructuredContent => Outcome is null ? null : Outcome with { Message = TextMessage() };

    // Null, not "", for an image-only result.
    private string? TextMessage()
    {
        var texts = Content.Select(c => c.Text).OfType<string>().ToList();
        return texts.Count > 0 ? string.Join('\n', texts) : null;
    }

    [JsonPropertyName("content")]
    public List<McpContent> Content { get; init; } = new();

    [JsonPropertyName("isError")]
    public bool? IsError { get; init; }
}

public record McpContent
{
    [JsonPropertyName("type")]
    public string Type { get; init; } = "text";

    [JsonPropertyName("text")]
    public string? Text { get; init; }

    [JsonPropertyName("data")]
    public string? Data { get; init; }

    [JsonPropertyName("mimeType")]
    public string? MimeType { get; init; }
}
