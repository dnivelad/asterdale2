using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Options;

namespace VisualIvr.Server.Ari;

/// <summary>Queue between the WebSocket reader and the call orchestrator, so events are handled one at a time, in order.</summary>
public sealed class AriEventQueue
{
    private readonly Channel<JsonElement> _channel = Channel.CreateUnbounded<JsonElement>(new() { SingleReader = true });
    public ChannelWriter<JsonElement> Writer => _channel.Writer;
    public ChannelReader<JsonElement> Reader => _channel.Reader;
}

/// <summary>
/// Keeps a WebSocket open to /ari/events. While it is connected, Asterisk knows our Stasis app;
/// when it drops, calls to Stasis(visual-ivr) fail over to the dialplan's next priority.
/// </summary>
public sealed class AriEventListener(IOptions<AriOptions> options, AriEventQueue queue, ILogger<AriEventListener> log)
    : BackgroundService
{
    private readonly AriOptions _options = options.Value;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var wsBase = _options.BaseUrl.TrimEnd('/').Replace("http://", "ws://").Replace("https://", "wss://");
        var uri = new Uri($"{wsBase}/ari/events?app={Uri.EscapeDataString(_options.AppName)}&subscribeAll=false");
        var delay = TimeSpan.FromSeconds(1);

        while (!stoppingToken.IsCancellationRequested)
        {
            using var ws = new ClientWebSocket();
            ws.Options.SetRequestHeader("Authorization", "Basic " + _options.BasicAuth);
            ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
            try
            {
                await ws.ConnectAsync(uri, stoppingToken);
                log.LogInformation("Connected to ARI at {Uri}; Stasis app '{App}' is registered", uri.GetLeftPart(UriPartial.Path), _options.AppName);
                delay = TimeSpan.FromSeconds(1);
                await ReadLoop(ws, stoppingToken);
                log.LogWarning("ARI WebSocket closed: {Status} {Description}", ws.CloseStatus, ws.CloseStatusDescription);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                log.LogWarning("ARI connection to {Uri} failed: {Message}. Retrying in {Delay}s (is Asterisk running?)",
                    uri.GetLeftPart(UriPartial.Path), ex.Message, delay.TotalSeconds);
            }

            await Task.Delay(delay, stoppingToken);
            delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 15));
        }
    }

    private async Task ReadLoop(ClientWebSocket ws, CancellationToken ct)
    {
        var buffer = new byte[16 * 1024];
        using var message = new MemoryStream();

        while (ws.State == WebSocketState.Open)
        {
            var result = await ws.ReceiveAsync(buffer, ct);
            if (result.MessageType == WebSocketMessageType.Close)
                return;

            message.Write(buffer, 0, result.Count);
            if (!result.EndOfMessage)
                continue;

            try
            {
                using var doc = JsonDocument.Parse(message.ToArray());
                await queue.Writer.WriteAsync(doc.RootElement.Clone(), ct);
            }
            catch (JsonException ex)
            {
                log.LogWarning(ex, "Ignoring malformed ARI event");
            }
            message.SetLength(0);
        }
    }
}
