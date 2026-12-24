// What people at a study table send each other. The source of truth is src/Squagle.Core/Table/TableMessages.cs;
// tests/table-samples keeps both sides the same.

export interface Seat { id: string; name: string; colour: number }
export interface GoalInfo { id: string; ver: number; target: number; each: boolean; topic: string }
export interface GoalPart { c: number; h: number }
export interface SheetInfo { x: number; y: number; w: number; h: number; v: number }
export interface Cover { id: string; x: number; y: number; w: number; h: number }
/** p: x, y (tenths of a page unit) and pressure (0 to 255) for each point, each as the difference from the one before. */
export interface InkStroke { id: string; q: number; c: number; w: number; h: boolean; p: number[] }

export type Message =
  | { t: "hello"; name: string; try: number }
  | { t: "table"; version: number; starter?: string; seats: Seat[]; full?: string }
  | { t: "here"; name: string; share?: string; title?: string; rev: number; watch?: string; goal?: GoalInfo; parts?: Record<string, GoalPart>; show: boolean }
  | { t: "bye" }
  | { t: "remove"; who: string }
  | { t: "want"; owner: string; share: string }
  | { t: "page"; share: string; title: string; rev: number; sheets: SheetInfo[]; strokes: InkStroke[]; covers: Cover[] }
  | { t: "ink"; share: string; rev: number; add: InkStroke[]; gone: string[]; sheets?: SheetInfo[]; covers?: Cover[] }
  | { t: "ask"; owner: string; share: string; sheets: number[] }
  | { t: "sheet"; share: string; index: number; version: number; type: string; data: string }
  | { t: "thumb"; share: string; type: string; data: string }
  | { t: "mark"; owner: string; share: string; s: InkStroke };

export interface Point { x: number; y: number; p: number }

export function packPoints(points: readonly Point[]): number[] {
  const out: number[] = [];
  let x = 0, y = 0, w = 0;
  for (const q of points) {
    const nx = Math.round(q.x * 10), ny = Math.round(q.y * 10), nw = Math.round(Math.min(1, Math.max(0, q.p)) * 255);
    out.push(nx - x, ny - y, nw - w);
    [x, y, w] = [nx, ny, nw];
  }
  return out;
}

export function unpackPoints(p: readonly number[]): Point[] {
  const out: Point[] = [];
  let x = 0, y = 0, w = 0;
  for (let i = 0; i + 2 < p.length; i += 3) {
    x += p[i]; y += p[i + 1]; w += p[i + 2];
    out.push({ x: x / 10, y: y / 10, p: Math.min(1, Math.max(0, w / 255)) });
  }
  return out;
}

const isText = (v: unknown): v is string => typeof v === "string";
const isNumber = (v: unknown): v is number => typeof v === "number" && Number.isFinite(v);
const isList = (v: unknown): v is unknown[] => Array.isArray(v);
const fits = (r: Record<string, unknown>) => isNumber(r.x) && isNumber(r.y) && Math.abs(r.x) < 1e7 && Math.abs(r.y) < 1e7
  && isNumber(r.w) && isNumber(r.h) && r.w > 0 && r.w < 5000 && r.h > 0 && r.h < 5000;

export const goodSheet = (s: SheetInfo) => !!s && fits(s as never) && isNumber(s.v);
export const goodCover = (c: Cover) => !!c && fits(c as never);
export const goodStroke = (s: InkStroke) => !!s && isText(s.id) && isNumber(s.c) && isNumber(s.q) && isNumber(s.w) && s.w > 0 && s.w < 500
  && isList(s.p) && s.p.length >= 3 && s.p.length < 600_000 && s.p.every(isNumber);

/** Checks a message has the parts its kind needs. Null for anything else, such as a message from a newer version. */
export function readMessage(raw: unknown): Message | null {
  if (typeof raw !== "object" || raw === null) return null;
  const m = raw as Record<string, unknown>;
  const ok = (() => {
    switch (m.t) {
      case "hello": return isText(m.name) && isNumber(m.try ?? 0);
      case "table": return isNumber(m.version) && isList(m.seats) && m.seats.every(s => { const x = s as Seat; return !!x && isText(x.id) && isText(x.name) && isNumber(x.colour); });
      case "here": return isText(m.name);
      case "bye": return true;
      case "remove": return isText(m.who);
      case "want": return isText(m.owner) && isText(m.share);
      case "page": return isText(m.share) && isText(m.title) && isNumber(m.rev) && isList(m.sheets) && isList(m.strokes) && isList(m.covers);
      case "ink": return isText(m.share) && isNumber(m.rev) && isList(m.add) && isList(m.gone);
      case "ask": return isText(m.owner) && isText(m.share) && isList(m.sheets);
      case "sheet": return isText(m.share) && isNumber(m.index) && isNumber(m.version) && isText(m.type) && isText(m.data);
      case "thumb": return isText(m.share) && isText(m.type) && isText(m.data);
      case "mark": return isText(m.owner) && isText(m.share) && goodStroke(m.s as InkStroke);
      default: return false;
    }
  })();
  return ok ? (m as unknown as Message) : null;
}
