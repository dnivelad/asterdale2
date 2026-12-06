using System.Collections.Concurrent;
using System.Security.Cryptography;
using VisualIvr.Core.Sessions;

namespace VisualIvr.Server.Calls;

/// <summary>In-memory sessions, indexed by id, Asterisk channel and access code. Dev-grade: lost on restart.</summary>
public sealed class SessionStore
{
    private static readonly TimeSpan KeepEndedFor = TimeSpan.FromMinutes(30);

    private readonly ConcurrentDictionary<string, CallSession> _byId = new();
    private readonly ConcurrentDictionary<string, string> _byChannel = new();
    private readonly ConcurrentDictionary<string, string> _byCode = new();
    private readonly TimeProvider _clock;

    public SessionStore(TimeProvider clock) => _clock = clock;

    public CallSession Create(string flowId, string callerChannelId, string callerNumber)
    {
        Prune();
        string code;
        do code = RandomNumberGenerator.GetInt32(0, 10_000).ToString("D4");
        while (_byCode.ContainsKey(code));

        var session = new CallSession(Guid.NewGuid().ToString("N"), flowId, code, callerNumber, _clock.GetUtcNow())
        {
            CallerChannelId = callerChannelId,
        };
        _byId[session.Id] = session;
        _byCode[code] = session.Id;
        _byChannel[callerChannelId] = session.Id;
        return session;
    }

    public CallSession? Get(string id) => _byId.GetValueOrDefault(id);

    public CallSession? FindByChannel(string channelId) =>
        _byChannel.TryGetValue(channelId, out var id) ? Get(id) : null;

    public CallSession? FindByCode(string code) =>
        _byCode.TryGetValue(code.Trim(), out var id) ? Get(id) : null;

    public CallSession? FindByPlayback(string playbackId) =>
        _byId.Values.FirstOrDefault(s => s.CurrentPlaybackId == playbackId);

    public void MapChannel(string channelId, CallSession session) => _byChannel[channelId] = session.Id;

    public void UnmapChannel(string channelId) => _byChannel.TryRemove(channelId, out _);

    /// <summary>Frees the code and channels of an ended call; the session stays readable for a while.</summary>
    public void Retire(CallSession session)
    {
        _byCode.TryRemove(session.AccessCode, out _);
        if (session.CallerChannelId is { } c) _byChannel.TryRemove(c, out _);
        if (session.AgentChannelId is { } a) _byChannel.TryRemove(a, out _);
    }

    public IEnumerable<CallSession> All() => _byId.Values.OrderByDescending(s => s.StartedAt);

    private void Prune()
    {
        var cutoff = _clock.GetUtcNow() - KeepEndedFor;
        foreach (var s in _byId.Values.Where(s => s.Status == SessionStatus.Ended && s.StartedAt < cutoff))
            _byId.TryRemove(s.Id, out _);
    }
}
