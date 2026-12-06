using Microsoft.AspNetCore.SignalR;
using VisualIvr.Core.Flows;
using VisualIvr.Server.Calls;

namespace VisualIvr.Server.Hubs;

/// <summary>
/// The browser side of a call. A screen joins with the access code the IVR read out,
/// then receives "sessionUpdated" on every change and sends menu choices back.
/// </summary>
public sealed class IvrHub(SessionStore store, CallOrchestrator orchestrator, Flow flow) : Hub
{
    public static string GroupFor(string sessionId) => $"session:{sessionId}";

    public async Task<SessionView?> Join(string code)
    {
        var session = store.FindByCode(code ?? "");
        if (session is null)
            return null;
        await Groups.AddToGroupAsync(Context.ConnectionId, GroupFor(session.Id));
        return SessionView.From(session, flow);
    }

    /// <summary>Rejoins a known session after a reconnect, even if the call has since ended.</summary>
    public async Task<SessionView?> Rejoin(string sessionId)
    {
        var session = store.Get(sessionId ?? "");
        if (session is null)
            return null;
        await Groups.AddToGroupAsync(Context.ConnectionId, GroupFor(session.Id));
        return SessionView.From(session, flow);
    }

    public Task<bool> Select(string sessionId, string key) => orchestrator.SelectFromScreenAsync(sessionId, key);

    public Task<bool> Repeat(string sessionId) => orchestrator.RepeatAsync(sessionId);
}
