using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using VisualIvr.Core.Flows;
using VisualIvr.Core.Sessions;
using VisualIvr.Server.Ari;
using VisualIvr.Server.Hubs;

namespace VisualIvr.Server.Calls;

public sealed class IvrOptions
{
    /// <summary>Flow JSON file, relative to the repository root unless absolute.</summary>
    public string FlowPath { get; set; } = "flows/demo.json";
    public int AgentRingTimeoutSeconds { get; set; } = 30;
}

/// <summary>
/// Connects Asterisk to the engine. ARI events (from the queue) and screen actions (from the hub)
/// both pass through one gate, so a call's state changes strictly one step at a time.
/// </summary>
public sealed class CallOrchestrator(
    AriEventQueue queue,
    AriClient ari,
    IvrEngine engine,
    SessionStore store,
    IHubContext<IvrHub> hub,
    IOptions<IvrOptions> ivrOptions,
    ILogger<CallOrchestrator> log) : BackgroundService
{
    private const string AgentArg = "agent";
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Flow Flow => engine.Flow;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var evt in queue.Reader.ReadAllAsync(stoppingToken))
        {
            await _gate.WaitAsync(stoppingToken);
            try
            {
                await HandleEventAsync(evt, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Error handling ARI event {Type}", evt.GetProperty("type").GetString());
            }
            finally
            {
                _gate.Release();
            }
        }
    }

    // ---- Screen side -------------------------------------------------------------------------

    public Task<bool> SelectFromScreenAsync(string sessionId, string key) =>
        WithSessionAsync(sessionId, s => engine.HandleInput(s, key, InputSource.Screen));

    public Task<bool> RepeatAsync(string sessionId) =>
        WithSessionAsync(sessionId, engine.Repeat);

    private async Task<bool> WithSessionAsync(string sessionId, Func<CallSession, PlayCommand?> step)
    {
        await _gate.WaitAsync();
        try
        {
            var session = store.Get(sessionId);
            if (session is null || session.Status == SessionStatus.Ended)
                return false;
            var cmd = step(session);
            if (cmd is null)
                return false;
            await ExecuteAsync(session, cmd, CancellationToken.None);
            await PublishAsync(session);
            return true;
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Error handling screen action for session {Session}", sessionId);
            return false;
        }
        finally
        {
            _gate.Release();
        }
    }

    // ---- Asterisk side -----------------------------------------------------------------------

    private Task HandleEventAsync(JsonElement evt, CancellationToken ct)
    {
        var type = evt.GetProperty("type").GetString();
        log.LogDebug("ARI event {Type}", type);

        return type switch
        {
            "StasisStart" => OnStasisStartAsync(evt, ct),
            "ChannelDtmfReceived" => OnDtmfAsync(ChannelId(evt), evt.GetProperty("digit").GetString()!, ct),
            "PlaybackFinished" => OnPlaybackFinishedAsync(evt.GetProperty("playback"), ct),
            "StasisEnd" or "ChannelDestroyed" => OnChannelGoneAsync(ChannelId(evt), ct),
            _ => Task.CompletedTask,
        };
    }

    private async Task OnStasisStartAsync(JsonElement evt, CancellationToken ct)
    {
        var channel = evt.GetProperty("channel");
        var channelId = channel.GetProperty("id").GetString()!;
        var args = evt.TryGetProperty("args", out var a) ? a.EnumerateArray().Select(x => x.GetString() ?? "").ToArray() : [];

        if (args is [AgentArg, var sessionId])
        {
            await OnAgentAnsweredAsync(channelId, sessionId, ct);
            return;
        }

        var caller = channel.GetProperty("caller").GetProperty("number").GetString();
        var session = store.Create(Flow.Id, channelId, string.IsNullOrEmpty(caller) ? "unknown" : caller);
        log.LogInformation("Call {Channel} from {Caller} -> session {Session}, access code {Code}",
            channelId, session.CallerNumber, session.Id, session.AccessCode);

        await ari.AnswerAsync(channelId, ct);
        await ExecuteAsync(session, engine.Start(session), ct);
        await PublishAsync(session);
    }

    private async Task OnDtmfAsync(string channelId, string digit, CancellationToken ct)
    {
        var session = store.FindByChannel(channelId);
        if (session is null || session.CallerChannelId != channelId)
            return;
        var cmd = engine.HandleInput(session, digit, InputSource.Keypad);
        if (cmd is null)
            return;
        await ExecuteAsync(session, cmd, ct);
        await PublishAsync(session);
    }

    private async Task OnPlaybackFinishedAsync(JsonElement playback, CancellationToken ct)
    {
        var playbackId = playback.GetProperty("id").GetString()!;
        var session = store.FindByPlayback(playbackId);
        if (session is null)
            return; // a playback we stopped on purpose (barge-in), or of a finished call

        if (playback.TryGetProperty("state", out var state) && state.GetString() == "failed")
            log.LogWarning("Playback {Playback} failed for {Media}; are the prompt files generated and mounted?",
                playbackId, playback.TryGetProperty("media_uri", out var m) ? m.GetString() : "?");

        var cmd = session.CurrentPlayback!;
        session.CurrentPlaybackId = null;
        session.CurrentPlayback = null;

        switch (cmd.FollowUp)
        {
            case FollowUp.Transfer:
                await StartTransferAsync(session, cmd.Endpoint!, ct);
                break;
            case FollowUp.Hangup:
                await ari.HangupAsync(session.CallerChannelId!, ct);
                break;
        }
    }

    private async Task StartTransferAsync(CallSession session, string endpoint, CancellationToken ct)
    {
        await ari.StartRingingAsync(session.CallerChannelId!, ct);
        try
        {
            var agentChannel = await ari.OriginateAsync(endpoint, $"{AgentArg},{session.Id}",
                $"Visual IVR <{session.CallerNumber}>", ivrOptions.Value.AgentRingTimeoutSeconds, ct);
            session.AgentChannelId = agentChannel;
            store.MapChannel(agentChannel, session);
            log.LogInformation("Session {Session}: ringing {Endpoint} on {Channel}", session.Id, endpoint, agentChannel);
        }
        catch (AriException ex)
        {
            log.LogWarning("Session {Session}: could not dial {Endpoint}: {Message}", session.Id, endpoint, ex.Message);
            await TransferFailedAsync(session, ct);
        }
        await PublishAsync(session);
    }

    private async Task OnAgentAnsweredAsync(string agentChannelId, string sessionId, CancellationToken ct)
    {
        var session = store.Get(sessionId);
        if (session is null || session.Status != SessionStatus.Transferring)
        {
            await ari.HangupAsync(agentChannelId, ct);
            return;
        }

        var bridgeId = await ari.CreateBridgeAsync(ct);
        session.BridgeId = bridgeId;
        await ari.AddToBridgeAsync(bridgeId, [session.CallerChannelId!, agentChannelId], ct);
        await ari.StopRingingAsync(session.CallerChannelId!, ct);
        engine.AgentConnected(session);
        log.LogInformation("Session {Session}: caller connected to agent", session.Id);
        await PublishAsync(session);
    }

    private async Task OnChannelGoneAsync(string channelId, CancellationToken ct)
    {
        var session = store.FindByChannel(channelId);
        if (session is null)
            return;

        if (channelId == session.CallerChannelId)
        {
            engine.Ended(session);
            session.CurrentPlaybackId = null;
            session.CurrentPlayback = null;
            store.Retire(session);
            if (session.AgentChannelId is { } agent)
                await ari.HangupAsync(agent, ct);
            if (session.BridgeId is { } bridge)
                await ari.DestroyBridgeAsync(bridge, ct);
            log.LogInformation("Session {Session}: call ended", session.Id);
            await PublishAsync(session);
            return;
        }

        if (channelId == session.AgentChannelId)
        {
            store.UnmapChannel(channelId);
            session.AgentChannelId = null;
            if (session.Status == SessionStatus.ConnectedToAgent)
            {
                // Agent hung up: end the call. The caller's StasisEnd will finish the session.
                await ari.HangupAsync(session.CallerChannelId!, ct);
            }
            else if (session.Status == SessionStatus.Transferring)
            {
                log.LogInformation("Session {Session}: agent did not answer", session.Id);
                await TransferFailedAsync(session, ct);
                await PublishAsync(session);
            }
        }
    }

    private async Task TransferFailedAsync(CallSession session, CancellationToken ct)
    {
        await ari.StopRingingAsync(session.CallerChannelId!, ct);
        if (engine.TransferFailed(session) is { } cmd)
            await ExecuteAsync(session, cmd, ct);
    }

    /// <summary>Replaces whatever is playing on the caller's channel with the command's media.</summary>
    private async Task ExecuteAsync(CallSession session, PlayCommand cmd, CancellationToken ct)
    {
        if (session.CurrentPlaybackId is { } previous)
        {
            session.CurrentPlaybackId = null;
            session.CurrentPlayback = null;
            await ari.StopPlaybackAsync(previous, ct);
        }

        var playbackId = Guid.NewGuid().ToString("N");
        session.CurrentPlaybackId = playbackId;
        session.CurrentPlayback = cmd;
        await ari.PlayAsync(session.CallerChannelId!, playbackId, cmd.Media, ct);
    }

    private Task PublishAsync(CallSession session) =>
        hub.Clients.Group(IvrHub.GroupFor(session.Id)).SendAsync("sessionUpdated", SessionView.From(session, Flow));

    private static string ChannelId(JsonElement evt) => evt.GetProperty("channel").GetProperty("id").GetString()!;
}
