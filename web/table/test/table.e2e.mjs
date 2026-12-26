import { expect, test } from "@playwright/test";
import { readFileSync } from "node:fs";
import { SupabaseLine } from "../js/relay.js";
import { Room } from "../js/room.js";
import { Wire } from "../js/wire.js";
import { startRelay } from "./relay-server.mjs";

const code = { room: "ABC234", secret: "ABCDEFGHJKMN" };
const thumb = readFileSync(new URL("../../../src/Squagle/Assets/Squagle.png", import.meta.url)).toString("base64");
const stroke = (id, y, q = 1) => ({ id: id.repeat(32), q, c: 0xffff0000, w: 8, h: false, p: [1000, y * 10, 200, ...Array.from({ length: 30 }, () => [100, 0, 0]).flat()] });

/** Maya, who shares a page the way the app does. */
async function maya(port) {
  const line = new SupabaseLine(`http://127.0.0.1:${port}`, "test", 100);
  const wire = await Wire.open(code), room = new Room(wire, line, "Maya");
  Object.assign(room, { state: "paused", members: [room.newMember(room.me, "Maya", 0, Date.now())], starter: room.me, version: 1 });
  let rev = 1;
  const page = { sheets: [{ x: 0, y: 0, w: 816, h: 1056, v: 1 }], strokes: [stroke("a", 200)], covers: [{ id: "box", x: 100, y: 300, w: 200, h: 40 }] };
  const say = room.say.bind(room);
  room.say = m => say(m.t === "here" ? { ...m, share: "share1", title: "4.12 Cantilever beam", rev, done: [{ p: "4.12 Cantilever beam", n: 1 }, { p: "4.31 Sign on a post", n: 2 }] } : m);
  const seen = [];
  const hear = room.hear.bind(room);
  room.hear = (from, m, now) => {
    seen.push(m);
    if (m.t === "want") room.say({ t: "page", share: "share1", title: "4.12 Cantilever beam", rev, ...page });
    if (m.t === "ask") for (const i of m.sheets) room.say({ t: "sheet", share: "share1", index: i, version: 1, type: "image/png", data: thumb });
    hear(from, m, now);
  };
  line.open(code.room);
  const beat = setInterval(() => void room.tick(), 50);
  return {
    room, seen,
    write: s => { page.strokes.push(s); room.say({ t: "ink", share: "share1", rev: ++rev, add: [s], gone: [] }); },
    stop: () => { clearInterval(beat); line.close(); },
  };
}

/** The colour on the canvas at a point of Maya's page. */
const colourAt = (page, x, y) => page.locator("#page").evaluate((c, [x, y]) => {
  const w = c.clientWidth, scale = Math.min(1.25, (w - 32) / 816), dpr = c.width / w;
  return [...c.getContext("2d").getImageData(Math.round(((w - 816 * scale) / 2 + x * scale) * dpr), Math.round((16 + y * scale) * dpr), 1, 1).data.slice(0, 3)];
}, [x, y]);

let relay, friend;
test.beforeEach(async () => {
  relay = await startRelay();
  friend = await maya(relay.port);
});
test.afterEach(() => { friend.stop(); relay.close(); });

async function join(page) {
  const errors = [];
  page.on("pageerror", e => errors.push(String(e)));
  page.on("console", m => { if (m.type() === "error") errors.push(m.text()); });
  await page.goto(`http://127.0.0.1:${relay.port}/#${code.room}-${code.secret}`);
  await page.getByLabel("Your name").fill("Priya");
  await page.getByRole("button", { name: "Join" }).click();
  await expect(page.getByRole("heading", { name: "Maya's page: 4.12 Cantilever beam" })).toBeVisible({ timeout: 10_000 });
  return errors;
}

test("join, see a stroke arrive, mark it, and leave", async ({ page }, info) => {
  const errors = await join(page);
  await expect.poll(() => colourAt(page, 200, 200)).toEqual([255, 0, 0]); // the page as it was
  await expect.poll(() => colourAt(page, 200, 500)).not.toEqual([255, 0, 0]);
  friend.write(stroke("b", 500, 2));
  await expect.poll(() => colourAt(page, 200, 500)).toEqual([255, 0, 0]); // and what she writes now
  await expect.poll(() => friend.seen.some(m => m.t === "ask")).toBe(true);
  await page.screenshot({ path: info.outputPath("watching.png") });

  await page.getByRole("button", { name: "Marker" }).click();
  await expect(page.getByRole("button", { name: "Marker" })).toHaveAttribute("aria-pressed", "true");
  const box = await page.locator("#page").boundingBox();
  await page.mouse.move(box.x + 100, box.y + 100);
  await page.mouse.down();
  await page.mouse.move(box.x + 180, box.y + 130, { steps: 8 });
  await page.mouse.up();
  await expect.poll(() => friend.seen.filter(m => m.t === "mark").length).toBe(1);
  await page.locator("#page").press("m");
  await expect.poll(() => friend.seen.filter(m => m.t === "mark").length).toBe(2);
  const mark = friend.seen.find(m => m.t === "mark");
  expect(mark.owner).toBe(friend.room.me);
  expect(mark.s.p.length).toBeGreaterThan(9);

  await page.getByRole("button", { name: "Leave" }).click();
  await expect(page.getByText("You left the table.")).toBeVisible();
  await expect.poll(() => friend.room.members.length).toBe(1);
  expect(errors).toEqual([]);
});

test("two fingers zoom, one finger moves, and a pencil marks", async ({ page, browserName }) => {
  await join(page);
  const send = (type, id, kind, x, y) => page.locator("#page").evaluate((c, [type, id, kind, x, y]) => {
    c.setPointerCapture = () => {};
    const b = c.getBoundingClientRect();
    c.dispatchEvent(new PointerEvent(type, { pointerId: id, pointerType: kind, clientX: b.left + x, clientY: b.top + y, pressure: 0.6, bubbles: true }));
  }, [type, id, kind, x, y]);
  await expect.poll(() => colourAt(page, 200, 200)).toEqual([255, 0, 0]);
  await send("pointerdown", 1, "touch", 100, 100);
  await send("pointermove", 1, "touch", 100, 300);
  await send("pointerup", 1, "touch", 100, 300);
  await expect.poll(() => colourAt(page, 200, 200)).not.toEqual([255, 0, 0]);
  expect(friend.seen.some(m => m.t === "mark")).toBe(false);
  await page.locator("#page").press("Home");
  await expect.poll(() => colourAt(page, 200, 200)).toEqual([255, 0, 0]);
  await send("pointerdown", 1, "touch", 100, 100);
  await send("pointerdown", 2, "touch", 160, 160);
  await send("pointermove", 2, "touch", 300, 300);
  await send("pointerup", 2, "touch", 300, 300);
  await send("pointerup", 1, "touch", 100, 100);
  await expect.poll(() => colourAt(page, 200, 200)).not.toEqual([255, 0, 0]);
  expect(friend.seen.some(m => m.t === "mark")).toBe(false);
  await send("pointerdown", 3, "pen", 100, 100);
  await send("pointermove", 3, "pen", 140, 120);
  await send("pointerup", 3, "pen", 140, 120);
  await expect.poll(() => friend.seen.filter(m => m.t === "mark").length).toBe(1);
});

test("the line drops and comes back by itself", async ({ page }) => {
  await join(page);
  relay.drop();
  await expect(page.getByText("Table is paused. It comes back by itself.")).toBeVisible();
  await expect(page.getByText("Table is paused. It comes back by itself.")).toBeHidden({ timeout: 10_000 });
  await expect.poll(() => friend.room.state).toBe("open"); // her own line dropped too
  friend.write(stroke("c", 400, 3));
  await expect.poll(() => colourAt(page, 200, 400), { timeout: 10_000 }).toEqual([255, 0, 0]);
});

test("what a friend finished opens by name, and mine can be counted and hidden", async ({ page }, info) => {
  await join(page);
  const done = page.getByRole("button", { name: "Maya: 3 done" });
  await expect(page.getByText("4.31 Sign on a post, 2 problems")).toBeHidden();
  await done.press("Enter");
  await expect(page.getByText("4.31 Sign on a post, 2 problems")).toBeVisible();
  await expect(done).toBeFocused();
  const mine = () => friend.room.members.find(m => m.name === "Priya")?.done;
  await page.getByRole("button", { name: "I finished one" }).click();
  await expect(page.getByText("1 done", { exact: true })).toBeVisible();
  await expect.poll(mine).toEqual([{ p: "", n: 1 }]);
  await page.screenshot({ path: info.outputPath("done.png") });
  await page.getByLabel("Show what I finish").uncheck();
  await expect.poll(mine).toEqual([]);
});

test("a wrong code says so and lets you try again", async ({ page }, info) => {
  await page.goto(`http://127.0.0.1:${relay.port}/`);
  await page.screenshot({ path: info.outputPath("door.png"), fullPage: true });
  await page.getByLabel("Your name").fill("Sam");
  await page.getByLabel("Link, or both codes").fill("ABC234 ZZZZ-ZZZZ-ZZZZ");
  await page.getByRole("button", { name: "Join" }).click();
  await expect(page.getByText("the second one doesn't")).toBeVisible({ timeout: 10_000 });
  await expect(page.getByRole("button", { name: "Join" })).toBeEnabled();
});
