/** A line to the relay. It passes frames to everyone else in the room, and may lose or reorder them. */
export interface Line {
  readonly online: boolean;
  received: (frame: unknown) => void;
  open(room: string): void;
  send(frame: string): void;
  close(): void;
}

/** A Supabase Realtime broadcast room, spoken the same way as SupabaseChannel in the app. It reconnects by itself. */
export class SupabaseLine implements Line {
  online = false;
  received: (frame: unknown) => void = () => {};
  private topic = "";
  private socket: WebSocket | null = null;
  private failures = 0;
  private quiet = 0;
  private closing = false;
  private beat: ReturnType<typeof setInterval> | undefined;
  private retry: ReturnType<typeof setTimeout> | undefined;

  constructor(private readonly url: string, private readonly key: string, private readonly retryDelay = 2000) {}

  open(room: string): void {
    this.topic = "realtime:table-" + room;
    this.connect();
  }

  send(frame: string): void {
    if (this.online) this.socket?.send(`{"topic":"${this.topic}","event":"broadcast","payload":{"type":"broadcast","event":"m","payload":${frame}},"ref":"0","join_ref":"1"}`);
  }

  close(): void {
    this.closing = true;
    this.online = false;
    clearTimeout(this.retry);
    clearInterval(this.beat);
    this.socket?.close(1000);
  }

  /** Tries now instead of after the wait: a tablet that wakes up has usually lost its line. */
  wake(): void {
    if (this.closing || this.socket) return;
    clearTimeout(this.retry);
    this.connect();
  }

  private connect(): void {
    const address = this.url.replace(/\/+$/, "").replace(/^http/, "ws");
    const ws = new WebSocket(`${address}/realtime/v1/websocket?apikey=${encodeURIComponent(this.key)}&vsn=1.0.0`);
    this.socket = ws;
    this.quiet = 0;
    let joined = false;
    const lost = () => {
      if (this.socket !== ws) return;
      this.socket = null;
      this.online = false;
      clearInterval(this.beat);
      clearTimeout(slow);
      if (ws.readyState < 2) ws.close();
      if (this.closing) return;
      this.failures = joined ? 0 : Math.min(this.failures + 1, 5);
      // Everyone at a table loses the line together, so they don't all come back in the same moment.
      this.retry = setTimeout(() => this.connect(), this.retryDelay * 2 ** Math.max(0, this.failures - 1) * (0.75 + Math.random() / 2));
    };
    const slow = setTimeout(() => { if (!joined) lost(); }, 10_000);
    ws.onopen = () => {
      ws.send(JSON.stringify({
        topic: this.topic, event: "phx_join", ref: "1", join_ref: "1",
        payload: { config: { broadcast: { ack: false, self: false }, presence: { enabled: false }, private: false } },
      }));
      this.beat = setInterval(() => {
        if (++this.quiet > 2) { lost(); return; } // no answer: the line is dead even if the browser hasn't noticed
        ws.send('{"topic":"phoenix","event":"heartbeat","payload":{},"ref":"hb"}');
      }, 20_000);
    };
    ws.onclose = ws.onerror = lost;
    ws.onmessage = e => {
      this.quiet = 0;
      let m: { topic?: string; event?: string; payload?: { status?: string; payload?: unknown } };
      try { m = JSON.parse(e.data); } catch { return; }
      if (this.socket !== ws || m.topic !== this.topic) return;
      if (m.event === "phx_reply" && !joined) {
        if (m.payload?.status !== "ok") { lost(); return; }
        joined = this.online = true;
      } else if (m.event === "broadcast") {
        if (m.payload?.payload) this.received(m.payload.payload);
      } else if (m.event === "phx_error" || m.event === "phx_close") lost();
    };
  }
}
