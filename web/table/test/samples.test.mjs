// The same files are read by TableSampleTests in the app's tests, so the two can't drift apart.
import assert from "node:assert/strict";
import { readFileSync, writeFileSync } from "node:fs";
import { test } from "node:test";
import { packPoints, readMessage, unpackPoints } from "../js/messages.js";
import { Wire } from "../js/wire.js";

const file = name => new URL("../../../tests/table-samples/" + name, import.meta.url);
const read = name => JSON.parse(readFileSync(file(name), "utf8"));
const messages = read("messages.json");

test("every kind of message is known here", () => {
  for (const m of messages) assert.deepEqual(readMessage(m), m, m.t);
  assert.equal(new Set(messages.map(m => m.t)).size, 12);
  assert.equal(readMessage({ t: "from-a-newer-version" }), null);
  assert.equal(readMessage({ t: "ink", share: "x" }), null);
});

test("pen points unpack and pack to the same numbers", () => {
  const p = messages.find(m => m.t === "mark").s.p;
  assert.deepEqual(packPoints(unpackPoints(p)), p);
});

test("frames sealed by the app open here", async () => {
  const s = read("frames-app.json");
  const wire = await Wire.open(s.code, "me000000");
  const got = [];
  for (const f of s.frames) { const u = await wire.unpack(f, 0); if (u.message) got.push(u.message); }
  assert.deepEqual(got, messages);
  assert.equal((await wire.unpack(s.frames[0], 0)).message, null, "a frame played again does nothing");
  const other = await Wire.open({ ...s.code, secret: "ZZZZZZZZZZZZ" }, "me000000");
  assert.equal((await other.unpack(s.frames[0], 0)).unreadable, true);
});

test("frames sealed here are the ones the app's tests open", async () => {
  if (process.env.WRITE_SAMPLES) {
    const code = { room: "ABC234", secret: "ABCDEFGHJKMN" }, wire = await Wire.open(code, "web00000"), frames = [];
    for (const m of messages) frames.push(...await wire.pack(m));
    writeFileSync(file("frames-web.json"), JSON.stringify({ code, frames: frames.map(f => JSON.parse(f)) }, null, 1) + "\n");
  }
  const s = read("frames-web.json"), wire = await Wire.open(s.code, "me000000"), got = [];
  for (const f of s.frames) { const u = await wire.unpack(f, 0); if (u.message) got.push(u.message); }
  assert.deepEqual(got, messages);
});

test("a big message goes in pieces and comes back whole in any order", async () => {
  const code = { room: "ABC234", secret: "ABCDEFGHJKMN" }, a = await Wire.open(code, "aaaaaaaa"), b = await Wire.open(code, "bbbbbbbb");
  const noise = Buffer.from(crypto.getRandomValues(new Uint8Array(60_000))).toString("base64").repeat(1) + Buffer.from(Array.from({ length: 5 }, () => crypto.getRandomValues(new Uint8Array(60_000))).flatMap(x => [...x])).toString("base64");
  const m = { t: "sheet", share: "s", index: 0, version: 1, type: "image/png", data: noise };
  const frames = await a.pack(m);
  assert.ok(frames.length > 1 && frames.every(f => f.length < 200_000));
  let got = null;
  for (const f of frames.reverse()) got = (await b.unpack(f, 0)).message ?? got;
  assert.deepEqual(got, m);
});
