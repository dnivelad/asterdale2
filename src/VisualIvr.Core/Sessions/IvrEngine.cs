using VisualIvr.Core.Flows;

namespace VisualIvr.Core.Sessions;

/// <summary>What happens once a <see cref="PlayCommand"/> has finished playing.</summary>
public enum FollowUp { None, Transfer, Hangup }

/// <summary>
/// The one thing the engine asks the telephony side to do: play these media URIs
/// (replacing whatever is playing now), then optionally transfer or hang up.
/// </summary>
public sealed record PlayCommand(IReadOnlyList<string> Media, FollowUp FollowUp = FollowUp.None, string? Endpoint = null);

/// <summary>
/// Moves a <see cref="CallSession"/> through a <see cref="Flow"/>. Keypad presses and screen taps
/// go through the same <see cref="HandleInput"/>, which keeps voice and screen in step.
/// </summary>
public sealed class IvrEngine(Flow flow, TimeProvider? clock = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public Flow Flow { get; } = flow;

    /// <summary>Greets the caller, reads out the access code and enters the start node.</summary>
    public PlayCommand Start(CallSession session)
    {
        var media = new List<string>
        {
            PromptCatalog.SystemMedia(Flow, "welcome"),
            PromptCatalog.SystemMedia(Flow, "codeIntro"),
            PromptCatalog.DigitsMedia(session.AccessCode),
        };
        return Enter(session, Flow.Start, media, key: null, source: null);
    }

    /// <summary>
    /// Handles a menu choice from the keypad or the screen. Returns null when the input is ignored
    /// (the call is not at a menu).
    /// </summary>
    public PlayCommand? HandleInput(CallSession session, string key, InputSource source)
    {
        if (session.Status != SessionStatus.InMenu)
            return null;

        var node = Flow.GetNode(session.CurrentNodeId);
        var option = node.Options.FirstOrDefault(o => o.Key == key);
        if (option is null)
        {
            session.Notice = Flow.SystemPrompts.Invalid;
            return new PlayCommand([PromptCatalog.SystemMedia(Flow, "invalid"), PromptCatalog.NodeMedia(Flow, session.CurrentNodeId)]);
        }

        return Enter(session, option.Next, [], key, source);
    }

    /// <summary>Repeats the current menu prompt, e.g. when the screen asks to hear it again.</summary>
    public PlayCommand? Repeat(CallSession session) =>
        session.Status == SessionStatus.InMenu ? new PlayCommand([PromptCatalog.NodeMedia(Flow, session.CurrentNodeId)]) : null;

    /// <summary>The agent leg was answered and bridged.</summary>
    public void AgentConnected(CallSession session)
    {
        if (session.Status == SessionStatus.Transferring)
            session.Status = SessionStatus.ConnectedToAgent;
    }

    /// <summary>The agent leg could not be reached; tell the caller and go back to the start.</summary>
    public PlayCommand? TransferFailed(CallSession session)
    {
        if (session.Status != SessionStatus.Transferring)
            return null;
        session.Notice = Flow.SystemPrompts.TransferFailed;
        return Enter(session, Flow.Start, [PromptCatalog.SystemMedia(Flow, "transferFailed")], key: null, source: null, keepNotice: true);
    }

    public void Ended(CallSession session) => session.Status = SessionStatus.Ended;

    private PlayCommand Enter(CallSession session, string nodeId, List<string> media, string? key, InputSource? source, bool keepNotice = false)
    {
        if (!keepNotice)
            session.Notice = null;

        // Message nodes are played and passed through; the validator guarantees this terminates.
        while (true)
        {
            var node = Flow.GetNode(nodeId);
            session.CurrentNodeId = nodeId;
            session.History.Add(new HistoryEntry(_clock.GetUtcNow(), nodeId, node.Title, key, source));
            key = null;
            source = null;
            media.Add(PromptCatalog.NodeMedia(Flow, nodeId));

            switch (node.Type)
            {
                case NodeType.Message:
                    session.Notice = node.Prompt;
                    nodeId = node.Next!;
                    continue;

                case NodeType.Menu:
                    session.Status = SessionStatus.InMenu;
                    return new PlayCommand(media);

                case NodeType.Transfer:
                    session.Status = SessionStatus.Transferring;
                    return new PlayCommand(media, FollowUp.Transfer, node.Endpoint);

                case NodeType.Hangup:
                    session.Status = SessionStatus.Ending;
                    return new PlayCommand(media, FollowUp.Hangup);

                default:
                    throw new InvalidOperationException($"Unknown node type {node.Type}.");
            }
        }
    }
}
