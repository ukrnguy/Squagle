import type { DonePage } from "./messages.js";

/** Someone else's list of what they finished, kept to a sensible size the way DoneList does in the app. */
export function cleanDone(pages: unknown): DonePage[] {
  if (!Array.isArray(pages)) return [];
  return pages.filter((d): d is DonePage => !!d && Number.isInteger(d.n) && d.n > 0).slice(0, 30).map(d => ({
    p: (typeof d.p === "string" ? d.p : "").replace(/\p{Cc}/gu, "").trim().slice(0, 60).trimEnd(),
    n: Math.min(d.n, 999),
  }));
}

/** "3 done", or nothing at all when there is nothing yet. */
export const doneWords = (pages: readonly DonePage[]): string => pages.length ? `${pages.reduce((n, d) => n + d.n, 0)} done` : "";

export const pageWords = (d: DonePage): string => !d.p ? `${d.n} without a name` : d.n === 1 ? d.p : `${d.p}, ${d.n} problems`;
