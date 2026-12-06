using VisualIvr.Core.Flows;
using VisualIvr.Core.Sessions;

namespace VisualIvr.Server.Calls;

/// <summary>What the visual menu needs to render a call. Sent to the browser on every change.</summary>
public sealed record SessionView(
    string Id,
    string AccessCode,
    string Caller,
    SessionStatus Status,
    string FlowName,
    NodeView Node,
    string? Notice,
    IReadOnlyList<HistoryView> History,
    DateTimeOffset StartedAt)
{
    public static SessionView From(CallSession s, Flow flow)
    {
        var node = flow.GetNode(s.CurrentNodeId);
        return new SessionView(
            s.Id,
            s.AccessCode,
            s.CallerNumber,
            s.Status,
            flow.Name,
            new NodeView(s.CurrentNodeId, node.Type, node.Title, node.Prompt,
                node.Options.Select(o => new OptionView(o.Key, o.Label)).ToList()),
            s.Notice,
            s.History.Select(h => new HistoryView(h.At, h.NodeTitle, h.Key, h.Source)).ToList(),
            s.StartedAt);
    }
}

public sealed record NodeView(string Id, NodeType Type, string Title, string Prompt, IReadOnlyList<OptionView> Options);

public sealed record OptionView(string Key, string Label);

public sealed record HistoryView(DateTimeOffset At, string Title, string? Key, InputSource? Source);
