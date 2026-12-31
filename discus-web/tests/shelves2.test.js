import { test } from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import * as s from "../public/shelf.js";

const read = name => readFileSync(new URL(`samples/${name}.jsonl`, import.meta.url), "utf8");

test("every line of the doc's shelves samples is read", () => {
  for (const [kind, name] of [["titles", "shelves-titles-sample"], ["notes", "shelves-notes-sample"]]) {
    assert.equal(s.parseFile(kind, read(name)).lines.length, read(name).trim().split("\n").length - 1);
  }
});

test("the same name in two collections keeps its own facts", () => {
  const things = ["Stamps", "Coins"].map(format => ({ kind: "item", format, title: "1990", addedAt: 1, changedAt: 1 }));
  let lines = [];
  const of = format => s.titleBook(things, [], lines).of("item", "1990", undefined, format);
  lines = s.put("notes", lines, s.factLines(of("Stamps"), [{ what: "rating", value: 8 }], 10));
  assert.equal(lines[0].format, "Stamps");
  assert.equal(of("stamps").rating, 8);
  assert.equal(of("Coins").rating, 0);
});

test("renaming a collection takes its things and their facts along", () => {
  const thing = { kind: "item", format: "Stamps", title: "1990", addedAt: 1, changedAt: 1 };
  const note = { kind: "item", format: "Stamps", title: "1990", what: "rating", value: 8, changedAt: 1 };
  const out = s.renamed(new Map([[s.titleKey(thing), thing]]), new Map([[s.noteKey(note), note]]), "Stamps", "Post", 5);
  assert.deepEqual(out.titles.map(l => [l.format, !!l.removed]), [["Post", false], ["Stamps", true]]);
  assert.deepEqual(out.notes.map(l => [l.format, !!l.removed]), [["Post", false], ["Stamps", true]]);
});

test("pages to percent leaves no last page behind", () => {
  const dune = { kind: "book", format: "paperback", title: "Dune", year: 1965, addedAt: 1, changedAt: 1 };
  let lines = [];
  const of = () => s.titleBook([dune], [], lines).of("book", "Dune", 1965);
  lines = s.put("notes", lines, s.factLines(of(), [{ what: "progress", value: 120, of: 400 }], 10));
  assert.equal(s.farText(of().far), "p. 120 of 400");
  lines = s.put("notes", lines, s.factLines(of(), [{ what: "progress", value: 40, unit: "percent" }], 20));
  assert.equal(lines.length, 1);
  assert.equal(lines[0].of, undefined);
  assert.equal(s.farText(of().far), "40%");
});
