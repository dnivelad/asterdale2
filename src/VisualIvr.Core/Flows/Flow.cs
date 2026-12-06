using System.Text.Json;
using System.Text.Json.Serialization;

namespace VisualIvr.Core.Flows;

/// <summary>
/// An IVR flow: one definition that is rendered both as a voice menu (Asterisk)
/// and as a visual menu (web). Later the flow designer will produce this same shape.
/// </summary>
public sealed class Flow
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Start { get; init; }
    public SystemPrompts SystemPrompts { get; init; } = new();
    public required Dictionary<string, FlowNode> Nodes { get; init; }

    public FlowNode GetNode(string id) =>
        Nodes.TryGetValue(id, out var node) ? node : throw new KeyNotFoundException($"Flow '{Id}' has no node '{id}'.");

    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static Flow Parse(string json)
    {
        var flow = JsonSerializer.Deserialize<Flow>(json, JsonOptions)
                   ?? throw new FlowValidationException(["Flow JSON is empty."]);
        FlowValidator.EnsureValid(flow);
        return flow;
    }

    public static Flow Load(string path) => Parse(File.ReadAllText(path));
}

/// <summary>Prompts the engine uses outside of any node.</summary>
public sealed class SystemPrompts
{
    public string Welcome { get; init; } = "Welcome.";
    public string CodeIntro { get; init; } = "To follow this menu on your screen, open the visual menu and enter the code";
    public string Invalid { get; init; } = "Sorry, that is not a valid choice.";
    public string TransferFailed { get; init; } = "Sorry, nobody is available right now.";
}

public enum NodeType
{
    /// <summary>Plays a prompt and waits for one of its options (key press or tap).</summary>
    Menu,
    /// <summary>Plays an informational prompt, then continues to <see cref="FlowNode.Next"/>.</summary>
    Message,
    /// <summary>Plays a prompt, then connects the caller to <see cref="FlowNode.Endpoint"/>.</summary>
    Transfer,
    /// <summary>Plays a prompt, then hangs up.</summary>
    Hangup,
}

public sealed class FlowNode
{
    public required NodeType Type { get; init; }
    public required string Title { get; init; }
    public required string Prompt { get; init; }
    public List<MenuOption> Options { get; init; } = [];
    public string? Next { get; init; }
    public string? Endpoint { get; init; }
}

public sealed class MenuOption
{
    public required string Key { get; init; }
    public required string Label { get; init; }
    public required string Next { get; init; }
}
