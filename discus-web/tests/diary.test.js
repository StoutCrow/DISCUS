import { test } from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import * as s from "../public/shelf.js";
import { events, diaryLine } from "../public/diary.js";

test("the doc's diary: newest first, with its songs and pictures", () => {
  const file = s.parseFile("diary", readFileSync(new URL("samples/diary-sample.jsonl", import.meta.url), "utf8"));
  const all = events(s.winners("diary", [], [file]));
  assert.deepEqual(all.map(e => e.name), ["Sample Tour", "Summer Weekend"]);
  assert.equal(all[0].songs.length, 3);
  assert.equal(all[0].pictures.length, 2);
});

test("an event taken away hides, and its songs wait for it", () => {
  const id = "11111111-2222-4333-8444-555555555555";
  let lines = s.put("diary", [], [diaryLine(undefined, "event", id, { artist: "X" }, 1), diaryLine(undefined, "songs", id, { songs: [{ title: "A" }] }, 1)]);
  const shown = () => events(s.winners("diary", lines));
  lines = s.put("diary", lines, [diaryLine(s.winners("diary", lines).get(`event|${id}|`), "event", id, null, 2)]);
  assert.equal(shown().length, 0);
  assert.equal(lines.filter(l => l.what === "songs").length, 1);
});
