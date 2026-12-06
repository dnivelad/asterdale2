using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace VisualIvr.Server.Ari;

public sealed class AriOptions
{
    /// <summary>Asterisk HTTP server, e.g. http://localhost:8088 (no /ari suffix).</summary>
    public string BaseUrl { get; set; } = "http://localhost:8088";
    public string Username { get; set; } = "visualivr";
    public string Password { get; set; } = "";
    /// <summary>Stasis application name; must match Stasis(...) in extensions.conf.</summary>
    public string AppName { get; set; } = "visual-ivr";

    public string BasicAuth => Convert.ToBase64String(Encoding.UTF8.GetBytes($"{Username}:{Password}"));
}

public sealed class AriException(string message, HttpStatusCode? status = null) : Exception(message)
{
    public HttpStatusCode? Status { get; } = status;
}

/// <summary>
/// The handful of ARI REST calls the Visual IVR needs.
/// Reference: https://docs.asterisk.org/Asterisk_22_Documentation/API_Documentation/Asterisk_REST_Interface/
/// </summary>
public sealed class AriClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly AriOptions _options;
    private readonly ILogger<AriClient> _log;

    public AriClient(IOptions<AriOptions> options, ILogger<AriClient> log)
    {
        _options = options.Value;
        _log = log;
        _http = new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
        {
            BaseAddress = new Uri(_options.BaseUrl.TrimEnd('/') + "/ari/"),
            Timeout = TimeSpan.FromSeconds(10),
        };
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", _options.BasicAuth);
    }

    public Task AnswerAsync(string channelId, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, $"channels/{Esc(channelId)}/answer", ct);

    /// <summary>Plays one or more media URIs (sound:, digits:, ...) in sequence, under a playback id we choose.</summary>
    public Task PlayAsync(string channelId, string playbackId, IEnumerable<string> media, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, $"channels/{Esc(channelId)}/play/{Esc(playbackId)}?media={Esc(string.Join(',', media))}", ct);

    public Task StopPlaybackAsync(string playbackId, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Delete, $"playbacks/{Esc(playbackId)}", ct, ignoreNotFound: true);

    public Task StartRingingAsync(string channelId, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, $"channels/{Esc(channelId)}/ring", ct);

    public Task StopRingingAsync(string channelId, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Delete, $"channels/{Esc(channelId)}/ring", ct, ignoreNotFound: true);

    public Task HangupAsync(string channelId, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Delete, $"channels/{Esc(channelId)}", ct, ignoreNotFound: true);

    /// <summary>Dials an endpoint; when answered the channel enters our Stasis app with <paramref name="appArgs"/>.</summary>
    public async Task<string> OriginateAsync(string endpoint, string appArgs, string callerId, int timeoutSeconds, CancellationToken ct = default)
    {
        var path = $"channels?endpoint={Esc(endpoint)}&app={Esc(_options.AppName)}&appArgs={Esc(appArgs)}" +
                   $"&callerId={Esc(callerId)}&timeout={timeoutSeconds}";
        using var doc = await SendForJsonAsync(HttpMethod.Post, path, ct);
        return doc.RootElement.GetProperty("id").GetString()!;
    }

    public async Task<string> CreateBridgeAsync(CancellationToken ct = default)
    {
        using var doc = await SendForJsonAsync(HttpMethod.Post, "bridges?type=mixing", ct);
        return doc.RootElement.GetProperty("id").GetString()!;
    }

    public Task AddToBridgeAsync(string bridgeId, IEnumerable<string> channelIds, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, $"bridges/{Esc(bridgeId)}/addChannel?channel={Esc(string.Join(',', channelIds))}", ct);

    public Task DestroyBridgeAsync(string bridgeId, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Delete, $"bridges/{Esc(bridgeId)}", ct, ignoreNotFound: true);

    private async Task SendAsync(HttpMethod method, string path, CancellationToken ct, bool ignoreNotFound = false)
    {
        using var response = await _http.SendAsync(new HttpRequestMessage(method, path), ct);
        if (ignoreNotFound && response.StatusCode == HttpStatusCode.NotFound)
            return;
        await EnsureSuccess(method, path, response, ct);
    }

    private async Task<JsonDocument> SendForJsonAsync(HttpMethod method, string path, CancellationToken ct)
    {
        using var response = await _http.SendAsync(new HttpRequestMessage(method, path), ct);
        await EnsureSuccess(method, path, response, ct);
        return await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
    }

    private async Task EnsureSuccess(HttpMethod method, string path, HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode)
            return;
        var body = await response.Content.ReadAsStringAsync(ct);
        _log.LogWarning("ARI {Method} {Path} failed: {Status} {Body}", method, path, (int)response.StatusCode, body);
        throw new AriException($"ARI {method} {path} returned {(int)response.StatusCode}: {body}", response.StatusCode);
    }

    private static string Esc(string value) => Uri.EscapeDataString(value);

    public void Dispose() => _http.Dispose();
}
