import assert from "node:assert/strict";
import { test } from "node:test";
import { cleanDone, doneWords, pageWords } from "../js/done.js";
import { Room, strength } from "../js/room.js";
import { Wire, parseCode } from "../js/wire.js";

const code = { room: "ABC234", secret: "ABCDEFGHJKMN" };

/** A relay in memory with a clock of its own. */
class Table {
  now = 1_000_000;
  lines = [];
  rooms = [];
  async add(name, { starting = false, secret = code.secret } = {}) {
    const lines = this.lines, line = {
      online: true, received: () => {}, open() {}, close() { this.online = false; lines.splice(lines.indexOf(this), 1); },
      send(f) { if (this.online) for (const l of [...lines]) if (l !== this && l.online) l.received(JSON.parse(f)); },
    };
    const room = new Room(await Wire.open({ ...code, secret }), line, name, () => this.now);
    lines.push(line);
    this.rooms.push(room);
    if (starting) { room.state = "open"; room.members = [room.newMember(room.me, name, 0, this.now)]; room.starter = room.me; room.version = 1; }
    return room;
  }
  async run(seconds) {
    for (let i = 0; i < seconds * 4; i++) { this.now += 250; for (const r of this.rooms) await r.tick(); }
  }
}

test("codes read from a link or typed by hand", () => {
  assert.deepEqual(parseCode("https://x.test/table/#ABC234-ABCDEFGHJKMN"), code);
  assert.deepEqual(parseCode("abc234 abcd-efgh-jkmn"), code);
  assert.equal(parseCode("ABC234 ABCD-EFGH"), null);
  assert.equal(parseCode("ABC230 ABCDEFGHJKMN"), null);
});

test("five fit, the sixth is told, and a seat frees up", async () => {
  const t = new Table();
  await t.add("Maya", { starting: true });
  for (const n of ["Jonas", "Priya", "Sam", "Lea"]) { await t.add(n); await t.run(2); }
  assert.ok(t.rooms.every(r => r.members.length === 5));
  assert.equal(new Set(t.rooms[0].members.map(m => m.colour)).size, 5);
  const late = await t.add("Late");
  await t.run(3);
  assert.equal(late.state, "full");
  t.rooms[0].leave(); // the first in line leaves, and the next one answers
  await t.run(2);
  const next = await t.add("Next");
  await t.run(4);
  assert.equal(next.state, "open");
  assert.equal(next.members.length, 5);
});

test("a wrong second code and an empty room are told apart", async () => {
  const t = new Table();
  const nobody = await t.add("Early");
  await t.run(12);
  assert.equal(nobody.state, "notfound");
  await t.add("Maya", { starting: true });
  const wrong = await t.add("Sam", { secret: "ZZZZZZZZZZZZ" });
  await t.run(6);
  assert.equal(wrong.state, "wrongcode");
});

test("what I finish shows to the others until I hide it or leave", async () => {
  const t = new Table();
  const maya = await t.add("Maya", { starting: true });
  const jonas = await t.add("Jonas");
  await t.run(3);
  const seen = () => maya.member(jonas.me)?.done;
  jonas.count(-1); jonas.count(1); jonas.count(1); jonas.count(1); jonas.count(-1);
  await t.run(1);
  assert.deepEqual(seen(), [{ p: "", n: 2 }]);
  jonas.showDone = false;
  await t.run(0.5);
  assert.deepEqual(seen(), []);
  assert.equal(jonas.mine, 2);
  jonas.showDone = true;
  await t.run(0.5);
  assert.equal(seen().length, 1);
  jonas.leave();
  await t.run(1);
  assert.equal(seen(), undefined);
});

test("a strange list is cut down, and the words are plain", () => {
  assert.deepEqual(cleanDone("x"), []);
  assert.deepEqual(cleanDone([null, { p: "a", n: 0 }, { p: "a", n: "3" }, { n: 5000 }, { p: "  4.12\n", n: 1 }]), [{ p: "", n: 999 }, { p: "4.12", n: 1 }]);
  assert.equal(cleanDone(Array(500).fill({ p: "x".repeat(500), n: 1 })).length, 30);
  assert.equal(doneWords([]), "");
  assert.equal(doneWords([{ p: "4.12", n: 1 }, { p: "", n: 2 }]), "3 done");
  assert.deepEqual([{ p: "4.12", n: 1 }, { p: "Dams", n: 2 }, { p: "", n: 1 }].map(pageWords), ["4.12", "Dams, 2 problems", "1 without a name"]);
});

test("marks fade in their last seconds", () => {
  const m = { from: "x", line: null, born: 0 };
  assert.deepEqual([strength(m, 0), strength(m, 21_000), strength(m, 26_000), strength(m, 30_000)], [1, 1, 0.5, 0]);
});
