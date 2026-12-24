import { SupabaseLine } from "./relay.js";
import { COLOURS, type Member, Room, type State, cleanName } from "./room.js";
import { PageView } from "./view.js";
import { Wire, parseCode } from "./wire.js";

interface Config { url: string; key: string; support: string }

const $ = <T extends HTMLElement>(id: string) => document.getElementById(id) as T;
const css = (n: number) => "#" + (COLOURS[n] & 0xffffff).toString(16).padStart(6, "0");
const door = $("door"), table = $("table"), note = $("note"), people = $("people"), live = $("live");
const name = $<HTMLInputElement>("name"), code = $<HTMLInputElement>("code"), join = $<HTMLButtonElement>("join");
const view = new PageView($<HTMLCanvasElement>("page"));

let config: Config | null = null;
let room: Room | null = null;
let line: SupabaseLine | null = null;
let beat: ReturnType<typeof setInterval> | undefined;
let dirty = false;
let faces = new Map<Blob, string>();

const ENDINGS: Partial<Record<State, string>> = {
  full: "That table is full. Five people fit.",
  notfound: "No table with that code is open right now.",
  wrongcode: "The first code fits a table, the second one doesn't. Check it and try again.",
  removed: "The person who started the table took you off it.",
  left: "You left the table.",
};

const remember = {
  get name() { try { return localStorage.getItem("name") ?? ""; } catch { return ""; } },
  set name(v: string) { try { localStorage.setItem("name", v); } catch { /* private window */ } },
};

function say(text: string): void { if (live.textContent !== text) live.textContent = text; }

async function start(): Promise<void> {
  name.value = remember.name;
  code.value = location.hash.length > 1 ? location.hash.slice(1) : "";
  try { config = await (await fetch("config.json", { cache: "no-cache" })).json(); } catch { config = null; }
  const ready = !!config?.url && !!window.CompressionStream && !!window.isSecureContext;
  join.disabled = !ready;
  if (!config?.url) note.textContent = "Study tables aren't open yet. Try again later.";
  else if (!ready) note.textContent = "This browser is too old for study tables. Update it, or use Safari 16.4 or newer, Chrome, Edge or Firefox.";
  (name.value ? join : name).focus();
}

async function sitDown(): Promise<void> {
  if (room || !config) return;
  const who = name.value.trim(), codes = parseCode(code.value);
  if (!who) { note.textContent = "Type your name first."; name.focus(); return; }
  if (!codes) { note.textContent = "Paste the whole link, or type both codes: 6 letters, then 12."; code.focus(); return; }
  remember.name = cleanName(who);
  history.replaceState(null, "", `#${codes.room}-${codes.secret}`); // a reload finds the table again
  note.textContent = "Looking for your table";
  join.disabled = true;
  const wire = await Wire.open(codes);
  line = new SupabaseLine(config.url, config.key);
  room = new Room(wire, line, who);
  room.changed = () => { dirty = true; };
  view.marks = () => room?.marks ?? [];
  view.marked = points => { room?.mark(points); view.draw(); };
  line.open(codes.room);
  dirty = true;
  beat = setInterval(() => void tick(), 250);
}

async function tick(): Promise<void> {
  const r = room;
  if (!r) return;
  const marks = r.marks.length;
  await r.tick();
  if (!r.live) { getUp(ENDINGS[r.state] ?? ""); return; }
  if (r.state !== "joining" && r.page === null && !r.watching) {
    // Someone who comes to look shouldn't have to look for the page first.
    const sharing = r.members.filter(m => m.title !== null && !r.isMuted(m.id));
    if (sharing.length === 1 && !chose) r.watch(sharing[0].id);
  }
  if (marks || r.marks.length) view.draw();
  view.show(r.page, r.member(r.watching)?.name ?? "");
  if (dirty) { dirty = false; show(r); }
}

let chose = false;

function getUp(words: string): void {
  clearInterval(beat);
  [room, line, chose] = [null, null, false];
  for (const url of faces.values()) URL.revokeObjectURL(url);
  faces = new Map();
  view.show(null, "");
  table.hidden = true;
  door.hidden = false;
  join.disabled = false;
  note.textContent = words;
  join.focus();
}

function button(text: string, click: () => void, label = text): HTMLButtonElement {
  const b = document.createElement("button");
  b.type = "button";
  b.textContent = text;
  if (label !== text) b.setAttribute("aria-label", label);
  b.onclick = click;
  return b;
}

function el<K extends keyof HTMLElementTagNameMap>(tag: K, cls = "", text = ""): HTMLElementTagNameMap[K] {
  const e = document.createElement(tag);
  if (cls) e.className = cls;
  if (text) e.textContent = text;
  return e;
}

function show(r: Room): void {
  if (r.state === "joining") return;
  if (table.hidden) { door.hidden = true; table.hidden = false; $("page").focus(); }
  const watched = r.member(r.watching);
  view.colour = COLOURS[r.member(r.me)?.colour ?? 0];
  $("title").textContent = watched ? `${watched.name}'s page${watched.title ? ": " + watched.title : ""}` : "Study table";
  $("chip").style.background = watched ? css(watched.colour) : "transparent";
  $("empty").hidden = !!watched;
  $("page").hidden = !watched;
  say(r.state === "paused" ? "Table is paused. It comes back by itself." : "");

  // Drawn again on every change, so the keyboard's place is put back.
  const focus = people.contains(document.activeElement) ? document.activeElement!.getAttribute("data-key") : null;
  const others = r.members.filter(m => m.id !== r.me);
  people.replaceChildren(...others.map(m => tile(r, m)));
  if (!others.length) people.append(el("p", "quiet", "Nobody else is here yet."));
  goal(r);
  if (focus) people.querySelector<HTMLElement>(`[data-key="${focus}"]`)?.focus();
}

function tile(r: Room, m: Member): HTMLElement {
  const muted = r.isMuted(m.id), open = m.title !== null && !muted;
  const box = el("li", "friend" + (r.watching === m.id ? " on" : ""));
  const look = button("", () => { chose = true; r.watch(m.id); $("page").hidden = false; $("page").focus(); });
  look.className = "look";
  look.disabled = !open;
  look.dataset.key = "look" + m.id;
  if (m.thumb && open) {
    let url = faces.get(m.thumb);
    if (!url) faces.set(m.thumb, url = URL.createObjectURL(m.thumb));
    const img = el("img");
    img.src = url;
    img.alt = "";
    look.append(img);
  }
  const who = el("span", "who");
  const dot = el("i");
  dot.style.background = css(m.colour);
  who.append(dot, el("b", "", m.name));
  const count = r.countOf(m.id);
  const state = (muted ? "Muted" : m.title === null ? "Not sharing" : m.title || "Sharing a page") + (count === null ? "" : `, ${count} done`);
  look.append(who, el("span", "quiet", state));
  look.setAttribute("aria-label", open ? `Look at ${m.name}'s page: ${state}` : `${m.name}: ${state}`);
  if (r.watching === m.id) look.setAttribute("aria-current", "true");
  const mute = button(muted ? "Unmute" : "Mute", () => r.mute(m.id, !muted), muted ? `Unmute ${m.name}` : `Mute ${m.name}, only for you`);
  mute.dataset.key = "mute" + m.id;
  box.append(look, mute);
  return box;
}

function goal(r: Room): void {
  const box = $("goal"), g = r.goal.open, p = r.progress;
  box.hidden = !g || !p;
  if (!g || !p) return;
  $("goal-title").textContent = `${g.target} ${g.target === 1 ? "problem" : "problems"} ${g.each ? "each" : "between us"}`;
  $("goal-topic").textContent = g.topic;
  const bar = $("goal-bar");
  const byApp = Math.min(p.checked, p.target), byHand = Math.min(p.byHand, p.target - byApp);
  bar.style.setProperty("--checked", `${100 * byApp / Math.max(1, p.target)}%`);
  bar.style.setProperty("--hand", `${100 * (byApp + byHand) / Math.max(1, p.target)}%`);
  bar.setAttribute("aria-label", `${p.done} of ${p.target} done, ${p.checked} checked, ${p.byHand} marked by hand`);
  $("goal-done").textContent = `${p.done} of ${p.target}`;
  $("goal-kinds").textContent = `${p.checked} checked, ${p.byHand} by hand`;
  $("goal-added").textContent = p.done >= p.target ? "Goal met." : `${p.added} of ${p.people} ${p.people === 1 ? "person" : "people"} added something.`;
  $<HTMLButtonElement>("goal-back").hidden = r.mine === 0;
}

$("form").addEventListener("submit", e => { e.preventDefault(); void sitDown(); });
$("leave").onclick = () => room?.leave(); // the next beat goes back to the door
$("marker").onclick = () => {
  view.markAll = !view.markAll;
  $("marker").setAttribute("aria-pressed", String(view.markAll));
};
$("goal-one").onclick = () => room?.count(1);
$("goal-back").onclick = () => { room?.count(-1); if (room?.mine === 0) $("goal-one").focus(); };
$<HTMLInputElement>("goal-show").onchange = e => { if (room) room.showMine = (e.target as HTMLInputElement).checked; };
for (const b of document.querySelectorAll<HTMLButtonElement>(".report")) b.onclick = () => {
  // Opens the person's own email app. Only the time is filled in: no names and nothing from a page.
  const time = new Date().toISOString().slice(0, 16).replace("T", " ");
  location.href = `mailto:${config?.support ?? ""}?subject=${encodeURIComponent("Squagle study table report")}&body=${encodeURIComponent(`Table time: ${time} UTC\r\nWeb page\r\n\r\nWhat happened:\r\n`)}`;
};
addEventListener("pagehide", e => { if (!e.persisted) room?.leave(); });
document.addEventListener("visibilitychange", () => { if (!document.hidden) line?.wake(); });
addEventListener("online", () => line?.wake());
void start();

declare global { interface Window { CompressionStream?: unknown } }
