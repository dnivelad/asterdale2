namespace VisualIvr.Core.Sessions;

public enum SessionStatus
{
    /// <summary>Waiting for the caller to pick a menu option (keypad or screen).</summary>
    InMenu,
    /// <summary>Playing the transfer prompt, or ringing the agent.</summary>
    Transferring,
    /// <summary>Caller and agent are bridged.</summary>
    ConnectedToAgent,
    /// <summary>Playing a final prompt before hanging up.</summary>
    Ending,
    /// <summary>The call is over.</summary>
    Ended,
}

public enum InputSource { Keypad, Screen }

public sealed record HistoryEntry(DateTimeOffset At, string NodeId, string NodeTitle, string? Key, InputSource? Source);

/// <summary>
/// The state of one call through a flow. Holds no Asterisk details beyond identifiers,
/// so the engine that changes it can be unit-tested without a PBX.
/// </summary>
public sealed class CallSession
{
    public CallSession(string id, string flowId, string accessCode, string callerNumber, DateTimeOffset startedAt)
    {
        Id = id;
        FlowId = flowId;
        AccessCode = accessCode;
        CallerNumber = callerNumber;
        StartedAt = startedAt;
    }

    public string Id { get; }
    public string FlowId { get; }
    public string AccessCode { get; }
    public string CallerNumber { get; }
    public DateTimeOffset StartedAt { get; }

    public SessionStatus Status { get; internal set; } = SessionStatus.InMenu;
    public string CurrentNodeId { get; internal set; } = "";

    /// <summary>Text of the last informational or error prompt, shown on screen above the menu.</summary>
    public string? Notice { get; internal set; }

    public List<HistoryEntry> History { get; } = [];

    // Telephony bookkeeping, set by the server.
    public string? CallerChannelId { get; set; }
    public string? AgentChannelId { get; set; }
    public string? BridgeId { get; set; }
    public string? CurrentPlaybackId { get; set; }
    public PlayCommand? CurrentPlayback { get; set; }
}
