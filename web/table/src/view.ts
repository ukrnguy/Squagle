import type { Point } from "./messages.js";
import { type Box, type Line, type WatchedPage, meet } from "./page.js";
import { type Mark, strength } from "./room.js";

const PAPER = "#171614", WINDOW = "#111010";
const css = (c: number) => `rgb(${(c >>> 16) & 255} ${(c >>> 8) & 255} ${c & 255})`;
const alpha = (c: number) => ((c >>> 24) & 255) / 255 || 1;

/** Long pieces follow a smooth curve, like InkSmoothing in the app. */
function smooth(p: Point[]): Point[] {
  if (p.length < 3) return p;
  const out = [p[0]];
  for (let i = 1; i < p.length; i++) {
    const a = p[i - 1], b = p[i], before = p[i - 2] ?? { x: 2 * a.x - b.x, y: 2 * a.y - b.y }, after = p[i + 1] ?? { x: 2 * b.x - a.x, y: 2 * b.y - a.y };
    const n = Math.min(24, Math.ceil(Math.hypot(b.x - a.x, b.y - a.y)));
    for (let k = 1; n > 2 && k < n; k++) {
      const t = k / n, t2 = t * t, t3 = t2 * t;
      const at = (o: number, q: number, r: number, s: number) => 0.5 * (2 * q + (r - o) * t + (2 * o - 5 * q + 4 * r - s) * t2 + (3 * q - o - 3 * r + s) * t3);
      out.push({ x: at(before.x, a.x, b.x, after.x), y: at(before.y, a.y, b.y, after.y), p: a.p + (b.p - a.p) * t });
    }
    out.push(b);
  }
  return out;
}

/** The whole stroke as one shape to fill: a dot at each point, and a piece between each two, all turning the same way. */
function outline(line: Line, extra = 0): Path2D {
  const path = new Path2D(), pts = smooth(line.points);
  const r = (q: Point) => (extra || (line.highlighter ? line.width : line.width * (0.35 + 1.3 * q.p))) / 2;
  pts.forEach((b, i) => {
    path.moveTo(b.x + r(b), b.y);
    path.arc(b.x, b.y, r(b), 0, Math.PI * 2);
    const a = pts[i - 1];
    if (!a) return;
    const d = Math.hypot(b.x - a.x, b.y - a.y);
    if (d < 0.01) return;
    const nx = (b.y - a.y) / d, ny = (a.x - b.x) / d;
    path.moveTo(a.x + nx * r(a), a.y + ny * r(a));
    path.lineTo(b.x + nx * r(b), b.y + ny * r(b));
    path.lineTo(b.x - nx * r(b), b.y - ny * r(b));
    path.lineTo(a.x - nx * r(a), a.y - ny * r(a));
    path.closePath();
  });
  return path;
}

/** One canvas with a friend's page. The pen always marks; a finger or the mouse marks while markAll is on; two fingers zoom. */
export class PageView {
  markAll = false;
  colour = 0xff6fa8d6;
  marks: () => Mark[] = () => [];
  marked: (points: Point[]) => void = () => {};
  private page: WatchedPage | null = null;
  private owner = "";
  private readonly ctx: CanvasRenderingContext2D;
  private x = 0;
  private y = 0;
  private scale = 1;
  private placed = false;
  private stamp = -1;
  private frame = 0;
  private line: Line | null = null;
  private linePointer = -1;
  private readonly glows = new WeakMap<Line, Path2D>();
  private readonly pointers = new Map<number, { x: number; y: number }>();
  private readonly pictures = new Map<number, { version: number; bitmap: ImageBitmap }>();
  private readonly opening = new Set<string>();

  constructor(private readonly canvas: HTMLCanvasElement) {
    this.ctx = canvas.getContext("2d")!;
    new ResizeObserver(() => { this.place(); this.moved(); }).observe(canvas);
    canvas.addEventListener("pointerdown", e => this.down(e));
    canvas.addEventListener("pointermove", e => this.move(e));
    canvas.addEventListener("pointerup", e => this.up(e, true));
    canvas.addEventListener("pointercancel", e => this.up(e, false));
    canvas.addEventListener("wheel", e => {
      e.preventDefault();
      if (e.ctrlKey || e.metaKey) this.zoom(e.offsetX, e.offsetY, Math.exp(-e.deltaY * 0.01));
      else { this.x -= e.deltaX; this.y -= e.deltaY; this.moved(); }
    }, { passive: false });
    canvas.addEventListener("keydown", e => this.key(e));
    // Safari sends its own zoom events besides the pointers.
    for (const g of ["gesturestart", "gesturechange"]) canvas.addEventListener(g, e => e.preventDefault());
  }

  show(page: WatchedPage | null, owner: string): void {
    if (page !== this.page) {
      this.page = page;
      [this.placed, this.stamp, this.line] = [false, -1, null];
      for (const p of this.pictures.values()) p.bitmap.close();
      this.pictures.clear();
    }
    this.owner = owner;
    this.canvas.setAttribute("aria-label", page?.arrived ? `${owner}'s page ${page.title}, live. Arrows move it, plus and minus zoom, M puts a ring in the middle` : `${owner}'s page`);
    if (page && page.stamp !== this.stamp) {
      this.stamp = page.stamp;
      this.place();
      page.lookAt(this.visible());
      page.sheets.forEach((s, i) => { if (s.picture && this.pictures.get(i)?.version !== s.pictureVersion) void this.openPicture(page, i, s.pictureVersion, s.picture); });
      for (const i of [...this.pictures.keys()]) if (!page.sheets[i]?.picture) { this.pictures.get(i)!.bitmap.close(); this.pictures.delete(i); }
      this.draw();
    }
  }

  /** Asks for one new frame. */
  draw(): void { this.frame ||= requestAnimationFrame(() => { this.frame = 0; this.paint(); }); }

  ring(): void {
    const c = this.world(this.canvas.clientWidth / 2, this.canvas.clientHeight / 2), r = 40 / this.scale;
    this.marked(Array.from({ length: 41 }, (_, i) => ({ x: c.x + r * Math.cos(i * Math.PI / 20), y: c.y + r * Math.sin(i * Math.PI / 20), p: 0.5 })));
    this.draw();
  }

  zoom(sx: number, sy: number, by: number): void {
    const next = Math.min(8, Math.max(0.1, this.scale * by)), k = next / this.scale;
    [this.x, this.y, this.scale] = [sx - (sx - this.x) * k, sy - (sy - this.y) * k, next];
    this.moved();
  }

  /** For tests: how many sheet pictures are on screen. */
  get pictureCount(): number { return this.pictures.size; }

  private world(sx: number, sy: number) { return { x: (sx - this.x) / this.scale, y: (sy - this.y) / this.scale }; }

  private visible(): Box {
    const a = this.world(0, 0);
    return { ...a, w: Math.max(1, this.canvas.clientWidth) / this.scale, h: Math.max(1, this.canvas.clientHeight) / this.scale };
  }

  /** First look: the sheet's full width, from the top. */
  private place(): void {
    const first = this.page?.arrived ? this.page.sheets[0]?.area : undefined, w = this.canvas.clientWidth;
    if (this.placed || !first || w < 10) return;
    this.placed = true;
    this.scale = Math.min(1.25, (w - 32) / first.w);
    this.x = (w - first.w * this.scale) / 2 - first.x * this.scale;
    this.y = 16 - first.y * this.scale;
  }

  private moved(): void {
    this.page?.lookAt(this.visible());
    this.draw();
  }

  private async openPicture(page: WatchedPage, i: number, version: number, blob: Blob): Promise<void> {
    const name = `${page.share} ${i} ${version}`;
    if (this.opening.has(name)) return;
    this.opening.add(name);
    try {
      const bitmap = await createImageBitmap(blob);
      const old = this.pictures.get(i);
      if (page !== this.page || (old && old.version > version)) { bitmap.close(); return; }
      old?.bitmap.close();
      this.pictures.set(i, { version, bitmap });
      this.draw();
    } catch { /* not a picture: the sheet stays plain */ } finally { this.opening.delete(name); }
  }

  // ------------------------------------------------------------ hands

  private down(e: PointerEvent): void {
    this.canvas.focus({ preventScroll: true });
    if (e.pointerType === "mouse" && e.button !== 0) return;
    this.canvas.setPointerCapture(e.pointerId);
    this.pointers.set(e.pointerId, { x: e.offsetX, y: e.offsetY });
    if (this.pointers.size > 1) {
      // Two fingers zoom after all. A palm next to a working pen does nothing.
      if (this.line && this.penDown !== "pen") { this.line = null; this.draw(); }
      return;
    }
    if (this.page?.arrived && (this.markAll || e.pointerType === "pen")) {
      [this.linePointer, this.penDown] = [e.pointerId, e.pointerType];
      this.startLine();
      this.add(e);
    }
  }

  private penDown = "";

  private move(e: PointerEvent): void {
    const was = this.pointers.get(e.pointerId);
    if (!was) return;
    const now = { x: e.offsetX, y: e.offsetY };
    if (this.line) { if (e.pointerId === this.linePointer) this.add(e); this.pointers.set(e.pointerId, now); return; }
    const other = [...this.pointers].find(([id]) => id !== e.pointerId)?.[1];
    this.pointers.set(e.pointerId, now);
    if (!other) { this.x += now.x - was.x; this.y += now.y - was.y; this.moved(); return; }
    // The other finger stays put for this event: follow the middle, and zoom by how far apart they are.
    const before = Math.hypot(was.x - other.x, was.y - other.y), after = Math.hypot(now.x - other.x, now.y - other.y);
    this.x += (now.x - was.x) / 2;
    this.y += (now.y - was.y) / 2;
    this.zoom((now.x + other.x) / 2, (now.y + other.y) / 2, before > 8 && after > 8 ? after / before : 1);
  }

  private up(e: PointerEvent, send: boolean): void {
    this.pointers.delete(e.pointerId);
    if (!this.line || e.pointerId !== this.linePointer) return;
    const line = this.line;
    this.line = null;
    if (send && line.points.length) this.marked(line.points);
    this.draw();
  }

  private startLine(): void {
    this.line = { id: "", seq: 0, colour: this.colour, width: 3, highlighter: false, points: [], box: { x: 0, y: 0, w: 0, h: 0 } };
  }

  private add(e: PointerEvent): void {
    const events = e.getCoalescedEvents?.() ?? [], box = this.canvas.getBoundingClientRect();
    for (const q of events.length ? events : [e]) {
      const at = { ...this.world(q.clientX - box.left, q.clientY - box.top), p: q.pointerType === "mouse" || !q.pressure ? 0.5 : q.pressure };
      const pts = this.line!.points, last = pts.at(-1);
      if (last && Math.hypot(last.x - at.x, last.y - at.y) < 1 / this.scale) continue;
      pts.push(at);
      if (pts.length < 1200) continue;
      this.marked(pts);
      this.startLine();
      this.line!.points.push(at);
    }
    this.draw();
  }

  private key(e: KeyboardEvent): void {
    if (e.ctrlKey || e.metaKey || e.altKey) return;
    const h = this.canvas.clientHeight, w = this.canvas.clientWidth;
    switch (e.key) {
      case "ArrowLeft": this.x += 80; break;
      case "ArrowRight": this.x -= 80; break;
      case "ArrowUp": this.y += 80; break;
      case "ArrowDown": this.y -= 80; break;
      case "PageUp": this.y += h * 0.9; break;
      case "PageDown": this.y -= h * 0.9; break;
      case "+": case "=": this.zoom(w / 2, h / 2, 1.2); break;
      case "-": this.zoom(w / 2, h / 2, 1 / 1.2); break;
      case "Home": this.placed = false; this.place(); break;
      case "m": case "M": this.ring(); break;
      default: return;
    }
    e.preventDefault();
    this.moved();
  }

  // ------------------------------------------------------------ drawing

  private paint(): void {
    const c = this.ctx, dpr = window.devicePixelRatio || 1, w = this.canvas.clientWidth, h = this.canvas.clientHeight;
    if (this.canvas.width !== Math.round(w * dpr) || this.canvas.height !== Math.round(h * dpr)) {
      this.canvas.width = Math.round(w * dpr);
      this.canvas.height = Math.round(h * dpr);
    }
    c.setTransform(dpr, 0, 0, dpr, 0, 0);
    c.fillStyle = WINDOW;
    c.fillRect(0, 0, w, h);
    const page = this.page;
    if (!page?.arrived) {
      c.fillStyle = "#9c9890";
      c.font = "18px osifont, sans-serif";
      c.textAlign = "center";
      c.fillText(page ? `Getting ${this.owner}'s page` : `${this.owner} isn't sharing a page right now`, w / 2, h / 2, w - 32);
      return;
    }
    c.setTransform(dpr * this.scale, 0, 0, dpr * this.scale, dpr * this.x, dpr * this.y);
    c.imageSmoothingQuality = "high";
    const seen = this.visible();
    page.sheets.forEach((s, i) => {
      if (!meet(s.area, seen)) return;
      const picture = this.pictures.get(i);
      c.fillStyle = PAPER;
      c.fillRect(s.area.x, s.area.y, s.area.w, s.area.h);
      if (picture) c.drawImage(picture.bitmap, s.area.x, s.area.y, s.area.w, s.area.h);
    });
    for (const s of page.strokes) {
      if (!meet(s.box, seen)) continue;
      c.globalAlpha = s.highlighter ? 0.38 : alpha(s.colour);
      c.fillStyle = css(s.colour);
      c.fill(s.path ??= outline(s));
    }
    c.globalAlpha = 1;
    for (const v of page.covers) if (meet(v, seen)) this.cover(v);
    const now = Date.now();
    for (const m of this.marks()) {
      const k = strength(m, now);
      if (k <= 0) continue;
      let glow = this.glows.get(m.line);
      if (!glow) this.glows.set(m.line, glow = outline(m.line, 11));
      c.fillStyle = css(m.line.colour);
      c.globalAlpha = 0.25 * k;
      c.fill(glow);
      c.globalAlpha = k;
      c.fill(m.line.path ??= outline(m.line));
    }
    c.globalAlpha = 1;
    if (this.line) { c.fillStyle = css(this.line.colour); c.fill(outline(this.line)); }
  }

  /** A covered answer: a hatched cell drawn like the sheet, with a note beside it. */
  private cover(a: Box): void {
    const c = this.ctx;
    c.save();
    c.beginPath();
    c.rect(a.x, a.y, a.w, a.h);
    c.fillStyle = "#1e1c1a";
    c.fill();
    c.save();
    c.clip();
    c.beginPath();
    for (let d = 7; d < a.w + a.h; d += 7) { c.moveTo(a.x + d - a.h, a.y + a.h); c.lineTo(a.x + d, a.y); }
    c.strokeStyle = "#4a4741";
    c.lineWidth = 1.5;
    c.stroke();
    c.restore();
    c.strokeStyle = "#8a867f";
    c.lineWidth = 1 / this.scale;
    c.strokeRect(a.x, a.y, a.w, a.h);
    c.fillStyle = "#b5b0a7";
    c.font = "13px osifont, sans-serif";
    c.textAlign = "left";
    c.textBaseline = "middle";
    c.fillText(`Covered until ${this.owner} shows it`, a.x + a.w + 10, a.y + a.h / 2);
    c.restore();
  }
}
