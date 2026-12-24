using System.Net.WebSockets;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.Channels;

namespace Squagle.Table;

/// <summary>
/// The online relay: a Supabase Realtime broadcast room over a plain WebSocket, for networks that block one PC from
/// reaching another. It only passes sealed frames on and keeps none. The line reconnects by itself.
/// Protocol: https://supabase.com/docs/guides/realtime/protocol (version 1.0.0, JSON text).
/// </summary>
public sealed class SupabaseChannel(string projectUrl, string publicKey) : ITableChannel
{
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private readonly CancellationTokenSource _stop = new();
    private Channel<string>? _out;
    private Task _run = Task.CompletedTask;
    private volatile bool _online, _closing;
    private string _topic = "";

    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(2);
    public TimeSpan HeartbeatEvery { get; init; } = TimeSpan.FromSeconds(20);
    public bool Online => _online;
    /// <summary>Why the last try failed, for the test panel.</summary>
    public string LastError { get; private set; } = "";

    public event Action<string>? Received;
    public event Action? OnlineChanged;

    public void Open(string room)
    {
        _topic = "realtime:table-" + room;
        _run = Task.Run(RunAsync);
    }

    public void Send(string frame)
    {
        if (_online) _out?.Writer.TryWrite($$"""{"topic":"{{_topic}}","event":"broadcast","payload":{"type":"broadcast","event":"m","payload":{{frame}}},"ref":"0","join_ref":"1"}""");
    }

    public void Close()
    {
        if (_closing) return;
        _closing = true;
        _out?.Writer.TryComplete(); // the goodbye goes first
        _stop.CancelAfter(TimeSpan.FromSeconds(2));
    }

    public void Dispose() => Close();

    private async Task RunAsync()
    {
        int failures = 0;
        while (!_closing)
        {
            bool joined = false;
            try { joined = await ConnectOnceAsync(); }
            catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or IOException or JsonException or InvalidOperationException or KeyNotFoundException or System.Net.Http.HttpRequestException)
            {
                LastError = ex.Message;
            }
            if (_online) { joined = true; SetOnline(false); }
            if (_closing) return;
            failures = joined ? 0 : Math.Min(failures + 1, 5);
            // Everyone at a table loses the line together, so they don't all come back in the same moment.
            try { await Task.Delay(RetryDelay * (1 << Math.Max(0, failures - 1)) * (0.75 + Random.Shared.NextDouble() / 2), _stop.Token); }
            catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>One connection, until it ends. True when it got into the room.</summary>
    private async Task<bool> ConnectOnceAsync()
    {
        using var ws = new ClientWebSocket();
        using var life = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        string address = projectUrl.TrimEnd('/').Replace("https://", "wss://").Replace("http://", "ws://");
        using (var soon = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token))
        {
            soon.CancelAfter(TimeSpan.FromSeconds(10));
            await ws.ConnectAsync(new Uri($"{address}/realtime/v1/websocket?apikey={Uri.EscapeDataString(publicKey)}&vsn=1.0.0"), soon.Token);
        }
        var queue = Channel.CreateUnbounded<string>();
        _out = queue;
        queue.Writer.TryWrite(JsonSerializer.Serialize(new
        {
            topic = _topic, @event = "phx_join", @ref = "1", join_ref = "1",
            payload = new { config = new { broadcast = new { ack = false, self = false }, presence = new { enabled = false }, @private = false } },
        }, Json));

        var heartbeat = 0;
        var sender = Task.Run(async () =>
        {
            try
            {
                await foreach (var text in queue.Reader.ReadAllAsync(life.Token))
                    await ws.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, life.Token);
                if (_closing && ws.State == WebSocketState.Open) await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, life.Token);
            }
            catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or IOException or ObjectDisposedException) { }
            finally { life.Cancel(); }
        });
        using var beat = new Timer(_ =>
        {
            // No answer to the last heartbeat: the line is dead even if Windows hasn't noticed.
            if (Interlocked.Increment(ref heartbeat) > 2) { try { life.Cancel(); } catch (ObjectDisposedException) { } return; }
            queue.Writer.TryWrite("""{"topic":"phoenix","event":"heartbeat","payload":{},"ref":"hb"}""");
        }, null, HeartbeatEvery, HeartbeatEvery);

        bool joined = false;
        try
        {
            using var message = new MemoryStream();
            var buffer = new byte[64 * 1024];
            while (true)
            {
                message.SetLength(0);
                ValueWebSocketReceiveResult r;
                do
                {
                    r = await ws.ReceiveAsync(buffer.AsMemory(), life.Token);
                    if (r.MessageType == WebSocketMessageType.Close) return joined;
                    message.Write(buffer, 0, r.Count);
                    if (message.Length > 2 * 1024 * 1024) return joined;
                } while (!r.EndOfMessage);
                Interlocked.Exchange(ref heartbeat, 0);

                using var doc = JsonDocument.Parse(message.GetBuffer().AsMemory(0, (int)message.Length));
                var m = doc.RootElement;
                if (m.GetProperty("topic").GetString() != _topic) continue;
                switch (m.GetProperty("event").GetString())
                {
                    case "phx_reply" when !joined:
                        if (m.GetProperty("payload").GetProperty("status").GetString() != "ok")
                        {
                            LastError = m.GetProperty("payload").GetRawText();
                            return false;
                        }
                        joined = true;
                        SetOnline(true);
                        break;
                    case "broadcast":
                        if (m.GetProperty("payload").TryGetProperty("payload", out var frame)) Received?.Invoke(frame.GetRawText());
                        break;
                    case "phx_error" or "phx_close":
                        return joined;
                }
            }
        }
        finally
        {
            life.Cancel();
            queue.Writer.TryComplete();
            await sender;
        }
    }

    private void SetOnline(bool on)
    {
        _online = on;
        OnlineChanged?.Invoke();
    }
}
