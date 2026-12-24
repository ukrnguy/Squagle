import { type Message, readMessage } from "./messages.js";

/** The same letters as the app: no 0, 1, I, L or O. */
const LETTERS = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
const PIECE = 140_000, MAX_PIECES = 120, MAX_FRAME = 400_000, MAX_MESSAGE = 48 * 1024 * 1024;

export interface TableCode { room: string; secret: string }

/** Reads a link, or the two codes typed one after the other. */
export function parseCode(text: string): TableCode | null {
  const s = text.slice(text.lastIndexOf("#") + 1).toUpperCase().replace(/[\s-]/g, "");
  return s.length === 18 && [...s].every(c => LETTERS.includes(c)) ? { room: s.slice(0, 6), secret: s.slice(6) } : null;
}

export const newId = () => crypto.randomUUID().replaceAll("-", "");

type Bytes = Uint8Array<ArrayBuffer>;
const text = new TextEncoder();

export function toBase64(bytes: Uint8Array): string {
  let s = "";
  for (let i = 0; i < bytes.length; i += 0x8000) s += String.fromCharCode(...bytes.subarray(i, i + 0x8000));
  return btoa(s);
}

export function fromBase64(s: string): Bytes {
  const raw = atob(s);
  const out = new Uint8Array(raw.length);
  for (let i = 0; i < raw.length; i++) out[i] = raw.charCodeAt(i);
  return out;
}

async function through(bytes: Bytes, step: CompressionStream | DecompressionStream, most = Infinity): Promise<Bytes> {
  const reader = new Blob([bytes]).stream().pipeThrough(step).getReader();
  const parts: Uint8Array[] = [];
  let size = 0;
  for (;;) {
    const { done, value } = await reader.read();
    if (done) break;
    size += value.length;
    if (size > most) { await reader.cancel(); throw new Error("too big"); }
    parts.push(value);
  }
  const all = new Uint8Array(size);
  let at = 0;
  for (const p of parts) { all.set(p, at); at += p.length; }
  return all;
}

export interface Unpacked { from: string; message: Message | null; unreadable: boolean }
interface Frame { v: number; f: string; n: number; i: number; c: number; d: string }

/**
 * Messages to frames and back, byte for byte like TableWire in the app: JSON, gzip, AES-GCM, then pieces the relay
 * accepts. The sender and message number are sealed too, so a frame can't be changed, renamed or played again.
 */
export class Wire {
  private next = 1;
  private readonly parts = new Map<string, { pieces: (Uint8Array | undefined)[]; started: number }>();
  private readonly done = new Map<string, { top: number; seen: Set<number> }>();

  private constructor(private readonly room: string, readonly me: string, private readonly key: CryptoKey) {}

  static async open(code: TableCode, me = newId().slice(0, 8)): Promise<Wire> {
    const secret = await crypto.subtle.importKey("raw", text.encode(code.secret), "PBKDF2", false, ["deriveKey"]);
    const key = await crypto.subtle.deriveKey(
      { name: "PBKDF2", hash: "SHA-256", salt: text.encode("squagle table " + code.room), iterations: 200_000 },
      secret, { name: "AES-GCM", length: 256 }, false, ["encrypt", "decrypt"]);
    return new Wire(code.room, me, key);
  }

  private sealed = (from: string, n: number) => text.encode(`1|${this.room}|${from}|${n}`);

  async pack(message: Message): Promise<string[]> {
    const n = this.next++; // taken before anything waits, so messages keep their order
    const plain = await through(text.encode(JSON.stringify(message)), new CompressionStream("gzip"));
    const nonce = crypto.getRandomValues(new Uint8Array(12));
    const shut = new Uint8Array(await crypto.subtle.encrypt({ name: "AES-GCM", iv: nonce, additionalData: this.sealed(this.me, n) }, this.key, plain));
    const all = new Uint8Array(12 + shut.length);
    all.set(nonce);
    all.set(shut, 12);
    const count = Math.ceil(all.length / PIECE);
    return Array.from({ length: count }, (_, i) =>
      JSON.stringify({ v: 1, f: this.me, n, i, c: count, d: toBase64(all.subarray(i * PIECE, (i + 1) * PIECE)) } satisfies Frame));
  }

  /** Takes one frame. Anything odd is dropped without a sound: the relay's rooms are open to strangers. */
  async unpack(frame: unknown, now: number): Promise<Unpacked> {
    const f = (typeof frame === "string" ? parse(frame) : frame) as Frame | null;
    const nothing: Unpacked = { from: "", message: null, unreadable: false };
    if (!f || f.v !== 1 || typeof f.f !== "string" || f.f.length !== 8 || typeof f.d !== "string" || f.d.length > MAX_FRAME || f.f === this.me
      || ![f.n, f.i, f.c].every(Number.isSafeInteger) || f.c < 1 || f.c > MAX_PIECES || f.i < 0 || f.i >= f.c) return nothing;
    nothing.from = f.f;
    const done = this.done.get(f.f) ?? { top: 0, seen: new Set<number>() };
    if (f.n <= done.top - 1000 || done.seen.has(f.n)) return nothing;
    for (const [k, p] of this.parts) if (now - p.started > 60_000) this.parts.delete(k);
    const name = `${f.f} ${f.n}`;
    let part = this.parts.get(name);
    if (!part) {
      if (this.parts.size >= 40) return nothing;
      this.parts.set(name, part = { pieces: new Array(f.c).fill(undefined), started: now });
    }
    if (part.pieces.length !== f.c) return nothing;
    try { part.pieces[f.i] = fromBase64(f.d); } catch { return nothing; }
    if (part.pieces.some(p => !p)) return nothing;
    this.parts.delete(name);

    const pieces = part.pieces as Uint8Array[];
    const all = new Uint8Array(pieces.reduce((n, p) => n + p.length, 0));
    let at = 0;
    for (const p of pieces) { all.set(p, at); at += p.length; }
    if (all.length < 28) return nothing;
    let plain: Bytes;
    try {
      plain = new Uint8Array(await crypto.subtle.decrypt({ name: "AES-GCM", iv: all.subarray(0, 12), additionalData: this.sealed(f.f, f.n) }, this.key, all.subarray(12)));
    } catch { return { from: f.f, message: null, unreadable: true }; }

    done.seen.add(f.n);
    done.top = Math.max(done.top, f.n);
    if (done.seen.size > 2000) for (const n of done.seen) if (n <= done.top - 1000) done.seen.delete(n);
    this.done.set(f.f, done);
    try {
      const open = await through(plain, new DecompressionStream("gzip"), MAX_MESSAGE);
      return { from: f.f, message: readMessage(JSON.parse(new TextDecoder().decode(open))), unreadable: false };
    } catch { return nothing; }
  }
}

function parse(s: string): unknown {
  try { return JSON.parse(s); } catch { return null; }
}
