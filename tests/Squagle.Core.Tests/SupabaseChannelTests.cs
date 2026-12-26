using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Squagle.Table;
using Xunit;

namespace Squagle.Tests;

/// <summary>The real WebSocket client against a small stand-in that speaks the relay's protocol (Phoenix, version 1).</summary>
public class SupabaseChannelTests
{
    private sealed class Relay : IDisposable
    {
        private readonly HttpListener _http;
        private readonly List<(WebSocket Socket, string Topic, SemaphoreSlim Gate)> _joined = new();
        public readonly List<string> Events = new();
        public string Url { get; }
        public string? RefuseReason;

        public Relay()
        {
            for (int tries = 1; ; tries++)
            {
                Url = $"http://localhost:{Random.Shared.Next(20000, 50000)}";
                _http = new HttpListener();
                _http.Prefixes.Add(Url + "/");
                try { _http.Start(); break; }
                catch (HttpListenerException) when (tries < 10) { _http.Close(); } // another program has that port
            }
            _ = AcceptAsync();
        }

        private async Task AcceptAsync()
        {
            while (_http.IsListening)
            {
                HttpListenerContext c;
                try { c = await _http.GetContextAsync(); } catch { return; }
                lock (Events) Events.Add("connect " + c.Request.Url!.PathAndQuery);
                _ = ServeAsync((await c.AcceptWebSocketAsync(null)).WebSocket);
            }
        }

        private async Task ServeAsync(WebSocket ws)
        {
            var gate = new SemaphoreSlim(1);
            var buffer = new byte[1 << 20];
            try
            {
                while (true)
                {
                    int n = 0;
                    WebSocketReceiveResult r;
                    do { r = await ws.ReceiveAsync(buffer.AsMemory(n).ToArraySegment(), default); n += r.Count; } while (!r.EndOfMessage);
                    if (r.MessageType == WebSocketMessageType.Close) return;
                    using var doc = JsonDocument.Parse(buffer.AsMemory(0, n));
                    var m = doc.RootElement;
                    string topic = m.GetProperty("topic").GetString()!, ev = m.GetProperty("event").GetString()!;
                    lock (Events) Events.Add($"{ev} {topic}");
                    if (ev == "phx_join")
                    {
                        if (RefuseReason is null) lock (_joined) _joined.Add((ws, topic, gate));
                        object response = RefuseReason is null ? new { } : new { reason = RefuseReason };
                        await Send(ws, gate, new { topic, @event = "phx_reply", payload = new { status = RefuseReason is null ? "ok" : "error", response }, @ref = m.GetProperty("ref").GetString() });
                    }
                    else if (ev == "heartbeat")
                        await Send(ws, gate, new { topic, @event = "phx_reply", payload = new { status = "ok", response = new { } }, @ref = m.GetProperty("ref").GetString() });
                    else if (ev == "broadcast")
                    {
                        List<(WebSocket Socket, string Topic, SemaphoreSlim Gate)> to;
                        lock (_joined) to = _joined.Where(j => j.Topic == topic && j.Socket != ws).ToList();
                        foreach (var j in to) await Send(j.Socket, j.Gate, new { topic, @event = "broadcast", payload = m.GetProperty("payload"), @ref = (string?)null });
                    }
                }
            }
            catch { /* gone */ }
        }

        private static async Task Send(WebSocket ws, SemaphoreSlim gate, object o)
        {
            await gate.WaitAsync();
            try { await ws.SendAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(o)), WebSocketMessageType.Text, true, default); }
            finally { gate.Release(); }
        }

        public void DropAll()
        {
            lock (_joined) { foreach (var j in _joined) j.Socket.Abort(); _joined.Clear(); }
        }

        public void Dispose() => _http.Close();
    }

    private static async Task Until(Func<bool> done)
    {
        for (int i = 0; i < 400 && !done(); i++) await Task.Delay(25);
        Assert.True(done());
    }

    [Fact]
    public async Task Joins_the_room_and_passes_frames_on()
    {
        using var relay = new Relay();
        using var a = new SupabaseChannel(relay.Url, "public-key");
        using var b = new SupabaseChannel(relay.Url, "public-key");
        var got = new List<string>();
        b.Received += f => { lock (got) got.Add(f); };
        a.Open("ABC234"); b.Open("ABC234");
        await Until(() => a.Online && b.Online);
        string big = "{\"d\":\"" + new string('x', 200_000) + "\"}";
        a.Send("{\"d\":\"1\"}");
        a.Send(big);
        await Until(() => got.Count == 2);
        Assert.Equal("{\"d\":\"1\"}", got[0]);
        Assert.Equal(big, got[1]);
        Assert.Contains(relay.Events, e => e.StartsWith("connect /realtime/v1/websocket?apikey=public-key"));
        Assert.Contains("phx_join realtime:table-ABC234", relay.Events);
    }

    [Fact]
    public async Task Comes_back_by_itself_after_the_line_drops()
    {
        using var relay = new Relay();
        // The stand-in goes silent without hanging up, like Wi-Fi that is gone; the missing heartbeats show it.
        using var a = new SupabaseChannel(relay.Url, "k") { RetryDelay = TimeSpan.FromMilliseconds(50), HeartbeatEvery = TimeSpan.FromMilliseconds(100) };
        int changes = 0;
        a.OnlineChanged += () => Interlocked.Increment(ref changes);
        a.Open("ABC234");
        await Until(() => a.Online);
        relay.DropAll();
        await Until(() => changes >= 3 && a.Online);
    }

    [Fact]
    public async Task A_full_relay_leaves_it_offline_not_broken()
    {
        using var relay = new Relay { RefuseReason = "too_many_connections" };
        using var a = new SupabaseChannel(relay.Url, "k") { RetryDelay = TimeSpan.FromMilliseconds(50) };
        a.Open("ABC234");
        await Until(() => relay.Events.Count(e => e.StartsWith("phx_join")) >= 2);
        Assert.False(a.Online);
        relay.RefuseReason = null;
        await Until(() => a.Online);
    }
}

internal static class MemoryExtensionsForTests
{
    public static ArraySegment<byte> ToArraySegment(this Memory<byte> m) =>
        System.Runtime.InteropServices.MemoryMarshal.TryGetArray<byte>(m, out var s) ? s : throw new InvalidOperationException();
}
