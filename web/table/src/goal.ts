import type { GoalInfo, GoalPart } from "./messages.js";

export interface Progress { done: number; target: number; checked: number; byHand: number; added: number; people: number }

const clamp = (n: unknown) => Math.min(999, Math.max(0, Math.trunc(Number(n) || 0)));
const clean = (p: GoalPart): GoalPart => ({ c: clamp(p.c), h: clamp(p.h) });
const key = (g: GoalInfo) => `${g.id} ${g.target} ${g.each ? "True" : "False"} ${g.topic}`; // the app compares the same words

/** The table's shared goal, kept the way SessionGoal does in the app. A browser counts only what its person marks. */
export class Goal {
  info: GoalInfo | null = null;
  parts = new Map<string, GoalPart>();

  get open(): GoalInfo | null { return this.info && this.info.target > 0 ? this.info : null; }

  /** Takes over a newer goal. True when it is another goal, so counting starts again. */
  hear(other: GoalInfo | undefined): boolean {
    if (!other || typeof other.id !== "string" || typeof other.topic !== "string" || other.topic.length > 60
      || !Number.isInteger(other.ver) || !Number.isInteger(other.target) || other.target < 0 || other.target > 200) return false;
    const mine = this.info;
    if (mine && (other.ver < mine.ver || (other.ver === mine.ver && key(other) <= key(mine)))) return false;
    const another = mine?.id !== other.id;
    this.info = other;
    if (another) this.parts.clear();
    return another;
  }

  put(id: string, part: GoalPart): void { this.parts.set(id, clean(part)); }

  merge(from: string, parts: Record<string, GoalPart> | undefined, here: (id: string) => boolean): void {
    for (const [id, p] of Object.entries(parts ?? {}).slice(0, 50)) {
      if (!p) continue;
      if (id === from) this.put(id, p);
      else if (!here(id) && this.parts.size < 50) {
        const old = this.parts.get(id) ?? { c: 0, h: 0 }, now = clean(p);
        this.put(id, { c: Math.max(old.c, now.c), h: Math.max(old.h, now.h) });
      }
    }
  }

  progress(here: string[]): Progress | null {
    const goal = this.open;
    if (!goal) return null;
    const r: Progress = { done: 0, target: goal.each ? 0 : goal.target, checked: 0, byHand: 0, added: 0, people: 0 };
    for (const id of new Set([...here, ...this.parts.keys()])) {
      let { c, h } = this.parts.get(id) ?? { c: 0, h: 0 };
      const seated = here.includes(id);
      if (goal.each) { c = Math.min(c, goal.target); h = Math.min(h, goal.target - c); }
      if (c + h > 0) r.added++;
      else if (!seated) continue;
      r.people++;
      if (goal.each) r.target += seated ? goal.target : c + h;
      r.checked += c;
      r.byHand += h;
    }
    r.done = r.checked + r.byHand;
    return r;
  }
}
