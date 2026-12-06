namespace VisualIvr.Core.Flows;

/// <summary>A spoken prompt: where its sound file lives (relative to the visualivr sounds folder) and what it says.</summary>
public sealed record PromptAsset(string RelativePath, string Text);

/// <summary>
/// Naming convention shared by the prompt generator (writes files) and the engine (plays them).
/// Node prompts live at visualivr/{flowId}/{nodeId}; system prompts at visualivr/{flowId}/_{name}.
/// </summary>
public static class PromptCatalog
{
    public const string SoundRoot = "visualivr";

    public static string NodeMedia(Flow flow, string nodeId) => $"sound:{SoundRoot}/{flow.Id}/{nodeId}";
    public static string SystemMedia(Flow flow, string name) => $"sound:{SoundRoot}/{flow.Id}/_{name}";
    public static string DigitsMedia(string digits) => $"digits:{digits}";

    public static IEnumerable<PromptAsset> Enumerate(Flow flow)
    {
        yield return new($"{flow.Id}/_welcome", flow.SystemPrompts.Welcome);
        yield return new($"{flow.Id}/_codeIntro", flow.SystemPrompts.CodeIntro);
        yield return new($"{flow.Id}/_invalid", flow.SystemPrompts.Invalid);
        yield return new($"{flow.Id}/_transferFailed", flow.SystemPrompts.TransferFailed);
        foreach (var (id, node) in flow.Nodes)
            yield return new($"{flow.Id}/{id}", node.Prompt);
    }
}
