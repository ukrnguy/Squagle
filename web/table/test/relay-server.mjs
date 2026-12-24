// A stand-in for the online relay (Phoenix over WebSocket, version 1) that also serves dist/. Only for tests.
import { createServer } from "node:http";
import { readFile } from "node:fs/promises";
import { extname } from "node:path";
import { fileURLToPath } from "node:url";
import { WebSocketServer } from "ws";

const TYPES = { ".html": "text/html", ".js": "text/javascript", ".css": "text/css", ".json": "application/json", ".svg": "image/svg+xml", ".ttf": "font/ttf" };

export function startRelay(port = 0) {
  const http = createServer(async (req, res) => {
    const path = new URL(req.url, "http://x").pathname;
    const name = path === "/" ? "/index.html" : path;
    try {
      if (name.includes("..")) throw new Error();
      const at = `127.0.0.1:${http.address().port}`;
      let body = await readFile(fileURLToPath(new URL("../dist" + name, import.meta.url)));
      // The built page knows only its own relay. Here that is this server, on whatever port it got.
      if (name === "/config.json") body = JSON.stringify({ url: "http://" + at, key: "test", support: "help@example.com" });
      if (name === "/index.html") body = body.toString().replace(/connect-src 'self'[^;]*/, `connect-src 'self' ws://${at}`);
      res.writeHead(200, { "content-type": TYPES[extname(name)] ?? "application/octet-stream" }).end(body);
    } catch { res.writeHead(404).end(); }
  });
  const rooms = new Map();
  new WebSocketServer({ server: http }).on("connection", ws => {
    ws.on("message", data => {
      const m = JSON.parse(data);
      const reply = () => ws.send(JSON.stringify({ topic: m.topic, event: "phx_reply", ref: m.ref, payload: { status: "ok", response: {} } }));
      if (m.event === "phx_join") { (rooms.get(m.topic) ?? rooms.set(m.topic, new Set()).get(m.topic)).add(ws); reply(); }
      else if (m.event === "heartbeat") reply();
      else if (m.event === "broadcast")
        for (const other of rooms.get(m.topic) ?? []) if (other !== ws) other.send(JSON.stringify({ topic: m.topic, event: "broadcast", ref: null, payload: m.payload }));
    });
    ws.on("close", () => { for (const r of rooms.values()) r.delete(ws); });
  });
  return new Promise(done => http.listen(port, "127.0.0.1", () => done({
    port: http.address().port,
    drop: () => { for (const r of rooms.values()) for (const ws of r) ws.terminate(); },
    close: () => { for (const r of rooms.values()) for (const ws of r) ws.terminate(); http.close(); },
  })));
}
if (process.argv[1] === fileURLToPath(import.meta.url)) await startRelay(Number(process.argv[2]));
