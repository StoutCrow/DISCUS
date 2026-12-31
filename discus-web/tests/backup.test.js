import { test } from "node:test";
import assert from "node:assert/strict";
import { deflateRawSync } from "node:zlib";
import { makeCopy, readCopy, unzip, zip } from "../public/backup.js";

const kept = new Map();
globalThis.localStorage = { getItem: k => kept.get(k) ?? null, setItem: (k, v) => kept.set(k, String(v)), removeItem: k => kept.delete(k) };
const store = {
  get: k => JSON.parse(localStorage.getItem("discus." + k) ?? "null"),
  set: (k, v) => localStorage.setItem("discus." + k, JSON.stringify(v)),
};
const lines = kind => JSON.parse(localStorage.getItem("discus.lines." + kind) || "[]");
const set = (kind, value) => localStorage.setItem("discus.lines." + kind, JSON.stringify(value));
const disc = { format: "cd", artist: "A", album: "B", addedAt: 1, changedAt: 1 };
const loan = { what: "loan", kind: "disc", format: "cd", artist: "A", title: "B", who: "Sam", changedAt: 1 };

test("a copy puts back what was lost, and leaves what is here", async () => {
  set("discs", [disc]);
  set("belongings", [loan]);
  const copy = await (await makeCopy(store, new Date(2026, 11, 26, 13, 5))).arrayBuffer();
  kept.delete("discus.lines.discs");
  set("belongings", [{ ...loan, who: undefined, removed: true, changedAt: Date.now() + 1e9 }]); // returned since
  const read = await readCopy(store, copy);
  assert.equal(read.lines, 1);
  await read.apply();
  assert.deepEqual(lines("discs"), [disc]);
  assert.ok(lines("belongings")[0].removed);
  assert.equal((await readCopy(store, copy)).lines, 0);
});

test("a disc removed since comes back as a new change", async () => {
  set("discs", [disc]);
  const copy = await (await makeCopy(store)).arrayBuffer();
  set("discs", [{ ...disc, removed: true, changedAt: 5 }]);
  await (await readCopy(store, copy)).apply();
  assert.ok(!lines("discs")[0].removed && lines("discs")[0].changedAt > 5);
});

test("an unreadable kind is left out and named, never written empty", async () => {
  localStorage.setItem("discus.lines.discs", "{broken");
  const files = await unzip(await (await makeCopy(store)).arrayBuffer());
  assert.ok(!files.has("discs.jsonl"));
  assert.match(new TextDecoder().decode(files.get("backup.json")), /Discs: could not be read/);
});

test("a compressed zip is read, and another file is refused", async () => {
  // the same zip with its one entry deflated, as Disctop writes them
  const plain = new TextEncoder().encode("hello ".repeat(100)), packed = deflateRawSync(plain);
  const [head, name, data, central, , end] = zip([["a.txt", plain]]);
  for (const [part, at] of [[head, 8], [central, 10]]) new DataView(part.buffer).setUint16(at, 8, true);
  new DataView(head.buffer).setUint32(18, packed.length, true);
  new DataView(central.buffer).setUint32(20, packed.length, true);
  new DataView(end.buffer).setUint32(16, head.length + name.length + packed.length, true);
  const file = await new Blob([head, name, packed, central, name, end]).arrayBuffer();
  assert.deepEqual((await unzip(file)).get("a.txt"), new Uint8Array(plain));
  await assert.rejects(readCopy(store, new TextEncoder().encode("not a zip at all, much too plain").buffer), /not a Discus/);
});
