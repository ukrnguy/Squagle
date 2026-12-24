import { Goal, type Progress } from "./goal.js";
import { type GoalInfo, type Message, type Point, packPoints } from "./messages.js";
import { type Line as Ink, WatchedPage, lineFrom } from "./page.js";
import type { Line } from "./relay.js";
import { Wire, fromBase64, newId } from "./wire.js";

export type State = "joining" | "open" | "paused" | "full" | "notfound" | "wrongcode" | "removed" | "left";
export const MAX_PEOPLE = 5, MAX_NAME = 24;
export const COLOURS = [0xff6fa8d6, 0xff5dbb77, 0xffb08bd9, 0xffd98ba8, 0xff8fb8b0];
const HERE_EVERY = 10_000, GONE_AFTER = 35_000, ASK_AGAIN = 4_000, MARK_LIFE = 30_000, MARK_FADE = 8_000, MAX_MARKS = 80;

export interface Member { id: string; name: string; colour: number; title: string | null; thumb: Blob | null; share: string | null; rev: number; watch: string | null; show: boolean; seen: number }
export interface Mark { from: string; line: Ink; born: number }

/** 1 when new, 0 when gone. */
export const strength = (m: Mark, now: number) => Math.min(1, Math.max(0, (MARK_LIFE - (now - m.born)) / MARK_FADE));

export function cleanName(name: string): string {
  const s = name.replace(/\p{Cc}/gu, "").trim().slice(0, MAX_NAME).trimEnd();
  return s || "Friend";
}

/**
 * A browser's seat at a study table: the same rules as TableRoom in the app, without a page of its own to share.
 * It answers people who want to join when it has been there longest. Call tick about four times a second.
 */
export class Room {
  state: State = "joining";
  members: Member[] = [];
  starter: string | null = null;
  watching: string | null = null;
  page: WatchedPage | null = null;
  marks: Mark[] = [];
  readonly goal = new Goal();
  changed: () => void = () => {};
  readonly me: string;

  private version = 0;
  private byHand = 0;
  private showCount = false;
  private readonly name: string;
  private readonly inbox: unknown[] = [];
  private fast: string[] = [];
  private packing: Promise<void> = Promise.resolve();
  private goodbye: string[] = [];
  private spoken = 0;
  private busy = false;
  private wasOnline = false;
  private heard = false;
  private unreadable = false;
  private sendHere = false;
  private tries = 0;
  private lastHello = -Infinity;
  private lastHere = -Infinity;
  private lastReply = -Infinity;
  private lastWant = -Infinity;
  private behindSince: number | null = null;
  private readonly removed = new Set<string>();
  private readonly muted = new Set<string>();

  constructor(private readonly wire: Wire, private readonly line: Line, name: string, private readonly now: () => number = () => Date.now()) {
    this.me = wire.me;
    this.name = cleanName(name);
    line.received = f => { if (this.inbox.length < 5000) this.inbox.push(f); };
    this.prepareGoodbye();
  }

  get live(): boolean { return this.state === "joining" || this.state === "open" || this.state === "paused"; }
  get progress(): Progress | null { return this.goal.progress(this.members.map(m => m.id)); }
  get mine(): number { return this.byHand; }
  get showMine(): boolean { return this.showCount; }
  set showMine(on: boolean) { this.showCount = on; this.sendHere = true; }
  member(id: string | null): Member | undefined { return this.members.find(m => m.id === id); }

  watch(id: string | null): void {
    this.watching = id === this.me ? null : id;
    this.page = null;
    this.marks = [];
    this.sendHere = true;
    this.followWatched();
    this.changed();
  }

  mute(id: string, on: boolean): void {
    if (on) this.muted.add(id); else this.muted.delete(id);
    if (on) this.marks = this.marks.filter(m => m.from !== id);
    if (on && this.watching === id) this.watch(null);
    this.changed();
  }

  isMuted(id: string): boolean { return this.muted.has(id); }

  /** Draws one line with my marker on the page I look at. */
  mark(points: Point[]): void {
    const me = this.member(this.me);
    if (!this.page?.arrived || !points.length || this.state !== "open" || !me) return;
    const s = { id: newId(), q: 0, c: COLOURS[me.colour], w: 3, h: false, p: packPoints(points) };
    this.addMark({ from: this.me, line: lineFrom(s), born: this.now() });
    this.say({ t: "mark", owner: this.page.owner, share: this.page.share, s });
  }

  /** Problems I finished: one more, or one back. */
  count(n: number): void {
    if (!this.goal.open) return;
    this.byHand = Math.max(0, this.byHand + n);
    this.goal.put(this.me, { c: 0, h: this.byHand });
    this.sendHere = true;
    this.changed();
  }

  /** What someone did, or null when they keep it to themselves. */
  countOf(id: string): number | null {
    if (!this.goal.open || (id !== this.me && !this.member(id)?.show)) return null;
    const p = this.goal.parts.get(id);
    return p ? p.c + p.h : 0;
  }

  leave(): void { this.end("left"); }

  private end(state: State): void {
    if (!this.live) return;
    if (state === "left" && this.state !== "joining") for (const f of this.goodbye) this.line.send(f);
    [this.state, this.page, this.watching, this.members, this.marks, this.fast] = [state, null, null, [], [], []];
    this.line.close();
    this.changed();
  }

  // ------------------------------------------------------------ the beat

  async tick(): Promise<void> {
    if (!this.live || this.busy) return;
    this.busy = true;
    try {
      const now = this.now();
      if (this.line.online !== this.wasOnline) this.lineChanged(now);
      for (let frame = this.inbox.shift(); frame !== undefined && this.live; frame = this.inbox.shift()) {
        const got = await this.wire.unpack(frame, now);
        if (got.unreadable) this.cantRead(now);
        else if (got.message && !this.removed.has(got.from)) {
          try { this.hear(got.from, got.message, now); } catch (e) { console.warn("Table message skipped", e); } // one odd message must not stop the table
        }
      }
      if (!this.live || !this.line.online) return;
      if (this.state === "joining") this.keepAsking(now);
      else {
        for (const m of this.members.filter(m => m.id !== this.me && now - m.seen > GONE_AFTER)) {
          const answering = this.first;
          this.drop(m.id);
          if (this.first || answering) this.sendTable();
        }
        if (this.marks.length) this.marks = this.marks.filter(m => now - m.born < MARK_LIFE);
        this.askForPage(now);
        if (this.sendHere || now - this.lastHere >= HERE_EVERY) {
          [this.sendHere, this.lastHere] = [false, now];
          this.say({
            t: "here", name: this.name, rev: 0, watch: this.watching ?? undefined, goal: this.goal.info ?? undefined,
            parts: this.goal.open ? Object.fromEntries(this.goal.parts) : undefined, show: this.showCount,
          });
        }
      }
      await this.packing;
      for (const f of this.fast.splice(0, 4)) this.line.send(f);
    } finally { this.busy = false; }
  }

  private say(m: Message): void {
    const packed = this.wire.pack(m);
    this.packing = this.packing.then(async () => { this.fast.push(...await packed); });
    if (++this.spoken % 400 === 0) this.prepareGoodbye();
  }

  /** Sealed ahead of time: a page that is closing has no time to wait for the cipher. */
  private prepareGoodbye(): void {
    void this.wire.pack({ t: "bye" }).then(f => { this.goodbye = f; });
  }

  private lineChanged(now: number): void {
    this.wasOnline = this.line.online;
    if (!this.wasOnline) {
      if (this.state === "open") this.state = "paused";
      this.fast = [];
    } else if (this.state === "paused") {
      this.state = "open";
      for (const m of this.members) m.seen = now; // nobody could be heard meanwhile
      this.sendHere = true;
      if (this.page) this.want(now);
    }
    this.changed();
  }

  private get first(): boolean { return this.members[0]?.id === this.me; }

  private keepAsking(now: number): void {
    if (now - this.lastHello < 1500) return;
    if (this.tries > 0 && this.unreadable && !this.heard) { this.end("wrongcode"); return; }
    if (this.tries >= 6) { this.end("notfound"); return; }
    this.lastHello = now;
    this.say({ t: "hello", name: this.name, try: this.tries++ });
  }

  private cantRead(now: number): void {
    this.unreadable = true;
    if (this.state !== "open" || !this.first || now - this.lastReply < 1000) return;
    this.lastReply = now;
    this.sendHere = true;
  }

  // ------------------------------------------------------------ people

  private hear(from: string, m: Message, now: number): void {
    this.heard = true;
    const who = this.member(from);
    if (who) who.seen = now;
    const shown = this.page && this.page.owner === from ? this.page : null;
    switch (m.t) {
      case "hello": this.seat(from, m.name, m.try ?? 0, now); break;
      case "table": this.hearTable(from, m, now); break;
      case "here":
        if (!who) { if (this.state === "open" && this.first) this.seat(from, m.name, 0, now); break; }
        if (who.share !== (m.share ?? null)) who.thumb = null;
        Object.assign(who, { share: m.share ?? null, title: m.share ? m.title ?? "" : null, rev: m.rev ?? 0, watch: m.watch ?? null, show: !!m.show });
        this.hearGoal(from, m.goal, m.parts);
        if (from === this.watching) this.followWatched();
        this.changed();
        break;
      case "bye": {
        if (!who) break;
        const first = this.first;
        this.drop(from);
        if (this.starter === from) this.starter = null;
        if (first || this.first) this.sendTable();
        break;
      }
      case "remove":
        if (from !== this.starter) break;
        if (m.who === this.me) this.end("removed"); else this.drop(m.who, true);
        break;
      case "page": if (shown?.share === m.share) { shown.page(m); this.changed(); } break;
      case "ink": if (shown?.share === m.share) shown.ink(m); break;
      case "sheet": if (shown?.share === m.share) shown.sheet(m); break;
      case "mark":
        if (who && !this.muted.has(from) && this.page?.owner === m.owner && this.page.share === m.share && m.s.p.length < 30_000)
          this.addMark({ from, line: { ...lineFrom(m.s), colour: COLOURS[who.colour], width: 3, highlighter: false }, born: now });
        break;
      case "thumb":
        if (who && who.share === m.share && /^image\/(png|jpeg)$/.test(m.type)) {
          who.thumb = new Blob([fromBase64(m.data)], { type: m.type });
          this.changed();
        }
        break;
    }
  }

  private addMark(m: Mark): void {
    this.marks.push(m);
    if (this.marks.filter(x => x.from === m.from).length > MAX_MARKS) this.marks.splice(this.marks.findIndex(x => x.from === m.from), 1);
  }

  private hearGoal(from: string, info: GoalInfo | undefined, parts: Parameters<Goal["merge"]>[1]): void {
    if (!info) return;
    if (this.goal.hear(info)) {
      this.byHand = 0;
      this.goal.merge(from, parts, id => id === this.me); // new to me: take the whole list as it is told
      if (this.goal.open) this.goal.put(this.me, { c: 0, h: 0 });
    }
    if (info.id === this.goal.info?.id) this.goal.merge(from, parts, id => !!this.member(id));
  }

  private newMember(id: string, name: string, colour: number, now: number): Member {
    return { id, name: cleanName(name), colour, title: null, thumb: null, share: null, rev: 0, watch: null, show: false, seen: now };
  }

  /** Gives someone a seat if one is free. The first in line answers, or the next when they stay silent. */
  private seat(id: string, name: string, tries: number, now: number): void {
    if (this.state !== "open" || this.members.findIndex(m => m.id === this.me) > tries) return;
    if (!this.member(id)) {
      if (this.members.length >= MAX_PEOPLE) { this.sendTable(id); return; }
      const colour = [0, 1, 2, 3, 4].find(c => this.members.every(m => m.colour !== c)) ?? 0;
      this.members.push(this.newMember(id, name, colour, now));
      this.version++;
      this.changed();
    }
    this.sendTable();
    this.sendHere = true;
  }

  private sendTable(full?: string): void {
    if (this.state !== "open") return;
    this.say({ t: "table", version: this.version, starter: this.starter ?? undefined, seats: this.members.map(({ id, name, colour }) => ({ id, name, colour })), full });
  }

  private hearTable(from: string, m: Extract<Message, { t: "table" }>, now: number): void {
    const mine = m.seats.some(s => s.id === this.me);
    if (m.full === this.me) { if (this.state === "joining" || this.members.length > MAX_PEOPLE || !mine) this.end("full"); return; }
    if (m.seats.length > MAX_PEOPLE || new Set(m.seats.map(s => s.id)).size !== m.seats.length) return;
    const place = (id: string) => this.members.findIndex(x => x.id === id);
    if (this.state === "joining") { if (!mine) return; }
    else if (m.version < this.version || (m.version === this.version && place(from) > place(this.me))) return;
    if (!mine) { this.sendHere = true; return; } // they lost sight of me; my "here" gets the seat back

    const before = this.members.map(x => x.id).join();
    this.members = m.seats.filter(s => !this.removed.has(s.id)).map(s => {
      const member = this.member(s.id) ?? this.newMember(s.id, s.name, 0, now);
      member.colour = Math.min(MAX_PEOPLE - 1, Math.max(0, Math.trunc(s.colour)));
      return member;
    });
    [this.version, this.starter] = [m.version, m.starter ?? null];
    if (this.state === "joining") [this.state, this.sendHere] = ["open", true];
    if (this.watching && !this.member(this.watching)) [this.watching, this.page] = [null, null];
    if (before !== this.members.map(x => x.id).join()) { this.sendHere = true; this.changed(); }
  }

  private drop(id: string, removed = false): void {
    if (removed) this.removed.add(id);
    if (!this.member(id)) return;
    this.members = this.members.filter(m => m.id !== id);
    this.version++;
    if (this.watching === id) [this.watching, this.page] = [null, null];
    this.changed();
  }

  // ------------------------------------------------------------ their page

  private followWatched(): void {
    const who = this.member(this.watching);
    if (!who?.share) { if (this.page) { this.page = null; this.marks = []; this.changed(); } return; }
    if (this.page?.share === who.share) return;
    this.marks = [];
    this.page = new WatchedPage(who.id, who.share);
    this.want(this.now());
    this.changed();
  }

  private want(now: number): void {
    [this.lastWant, this.behindSince] = [now, null];
    this.say({ t: "want", owner: this.page!.owner, share: this.page!.share });
  }

  private askForPage(now: number): void {
    const page = this.page, owner = this.member(page?.owner ?? null);
    if (!page || !owner) return;
    if (!page.arrived) { if (now - this.lastWant >= ASK_AGAIN) this.want(now); return; }
    // A gap can be a message that is only late, so it gets a moment before the whole page is asked for again.
    if (!page.missing && page.rev >= owner.rev) this.behindSince = null;
    else if (this.behindSince === null) this.behindSince = now;
    else if (now - this.behindSince > 2000 && now - this.lastWant >= ASK_AGAIN) this.want(now);
    const sheets = page.takeWanted(now);
    if (sheets.length) this.say({ t: "ask", owner: page.owner, share: page.share, sheets });
  }
}
