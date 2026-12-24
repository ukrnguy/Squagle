import { type Cover, type InkStroke, type Message, type Point, type SheetInfo, goodCover, goodSheet, goodStroke, unpackPoints } from "./messages.js";
import { fromBase64 } from "./wire.js";

export interface Box { x: number; y: number; w: number; h: number }
export const meet = (a: Box, b: Box) => a.x < b.x + b.w && b.x < a.x + a.w && a.y < b.y + b.h && b.y < a.y + a.h;

export interface Line { id: string; seq: number; colour: number; width: number; highlighter: boolean; points: Point[]; box: Box; path?: Path2D }
export interface Sheet { area: Box; version: number; picture?: Blob; pictureVersion: number; asked: number }

export function lineFrom(s: InkStroke): Line {
  const points = unpackPoints(s.p);
  let [l, t, r, b] = [Infinity, Infinity, -Infinity, -Infinity];
  for (const p of points) { l = Math.min(l, p.x); t = Math.min(t, p.y); r = Math.max(r, p.x); b = Math.max(b, p.y); }
  return { id: s.id, seq: s.q, colour: s.c >>> 0, width: s.w, highlighter: !!s.h, points, box: { x: l - s.w, y: t - s.w, w: r - l + 2 * s.w, h: b - t + 2 * s.w } };
}

type PageMessage = Extract<Message, { t: "page" }>;
type InkMessage = Extract<Message, { t: "ink" }>;
type SheetMessage = Extract<Message, { t: "sheet" }>;

/** A friend's page as a watcher has it. It is only ever drawn. */
export class WatchedPage {
  title = "";
  arrived = false;
  rev = 0;
  stamp = 0;
  sheets: Sheet[] = [];
  covers: Cover[] = [];
  private readonly lines = new Map<string, Line>();
  private readonly early = new Map<number, InkMessage>();
  private ordered: Line[] | null = null;
  private look: Box | null = null;

  constructor(readonly owner: string, readonly share: string) {}

  get strokes(): Line[] { return this.ordered ??= [...this.lines.values()].sort((a, b) => a.seq - b.seq); }
  get missing(): boolean { return this.early.size > 0; }

  /** The part on screen; pictures are asked for only there. */
  lookAt(area: Box): void { this.look = area; }

  page(m: PageMessage): void {
    if (this.arrived && m.rev < this.rev) return;
    this.lines.clear();
    for (const s of m.strokes) this.put(s);
    [this.title, this.rev, this.arrived] = [m.title, m.rev, true];
    this.setSheets(m.sheets);
    this.covers = m.covers.filter(goodCover);
    for (const r of [...this.early.keys()]) if (r <= this.rev) this.early.delete(r);
    this.catchUp();
    this.changed();
  }

  ink(m: InkMessage): void {
    if (this.arrived && m.rev <= this.rev) return;
    if (this.early.size < 200) this.early.set(m.rev, m);
    if (this.arrived) this.catchUp();
  }

  sheet(m: SheetMessage): void {
    const s = this.sheets[m.index];
    if (!s || (s.picture && m.version < s.pictureVersion) || !/^image\/(png|jpeg)$/.test(m.type)) return;
    try { s.picture = new Blob([fromBase64(m.data)], { type: m.type }); } catch { return; }
    s.pictureVersion = m.version;
    this.changed();
  }

  /** Sheets on screen whose picture is missing or old, and that weren't asked for in the last few seconds. */
  takeWanted(now: number): number[] {
    const want: number[] = [];
    if (!this.arrived || !this.look) return want;
    for (let i = 0; i < this.sheets.length && want.length < 4; i++) {
      const s = this.sheets[i];
      if (!meet(s.area, this.look) || (s.picture && s.pictureVersion >= s.version) || now - s.asked < 5000) continue;
      s.asked = now;
      want.push(i);
    }
    return want;
  }

  private catchUp(): void {
    let any = false;
    for (let m = this.early.get(this.rev + 1); m; m = this.early.get(this.rev + 1)) {
      this.early.delete(m.rev);
      for (const id of m.gone) this.lines.delete(id);
      for (const s of m.add) this.put(s);
      if (m.sheets) this.setSheets(m.sheets);
      if (m.covers) this.covers = m.covers.filter(goodCover);
      this.rev = m.rev;
      any = true;
    }
    if (any) this.changed();
  }

  private setSheets(sheets: SheetInfo[]): void {
    const good = sheets.filter(goodSheet).slice(0, 400);
    this.sheets.length = Math.min(this.sheets.length, good.length);
    good.forEach((g, i) => {
      const area = { x: g.x, y: g.y, w: g.w, h: g.h }, s = this.sheets[i];
      if (!s) { this.sheets[i] = { area, version: g.v, pictureVersion: 0, asked: -Infinity }; return; }
      if (s.version !== g.v) s.asked = -Infinity;
      if (s.area.x !== area.x || s.area.y !== area.y || s.area.w !== area.w || s.area.h !== area.h) { s.picture = undefined; s.pictureVersion = 0; }
      s.area = area;
      s.version = g.v;
    });
  }

  private put(s: InkStroke): void { if (goodStroke(s)) this.lines.set(s.id, lineFrom(s)); }
  private changed(): void { this.ordered = null; this.stamp++; }
}
