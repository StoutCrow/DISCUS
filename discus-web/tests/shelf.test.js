import { test } from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import * as s from "../public/shelf.js";

// the samples of DiscusDesktop's docs, copied into tests/samples
const sample = (kind, name) => s.parseFile(kind, readFileSync(new URL(`./samples/${name}.jsonl`, import.meta.url), "utf8"));
const current = (kind, ...args) => [...s.winners(kind, ...args).values()].filter(l => !l.removed);

test("the doc samples are read", () => {
  assert.deepEqual(current("discs", [], [sample("discs", "owned-discs-sample")]).map(d => d.album), ["Rumours"]); // the other one was removed
  assert.ok(current("wishes", [], [sample("wishes", "wishes-sample")]).length >= 1);
  const titles = current("titles", [], [sample("titles", "owned-titles-sample")]);
  assert.deepEqual(titles.map(t => t.title).sort(), ["Blade Runner", "Dune", "Dune", "Fargo, season 1", "Ico"]);
  const steam = s.steamGames([sample("steam", "steam-games-sample")]);
  assert.equal(steam.length, 2);
  const book = s.titleBook(titles, steam, [...s.winners("notes", [], [sample("notes", "title-notes-sample")]).values()]);
  const runner = book.of("movie", "Blade Runner", 1982);
  assert.deepEqual([runner.rating, runner.status, runner.date], [9, "finished", "2026-12-20"]);
  assert.equal(book.of("game", "Portal 2").minutes, 800); // Playnite's 800 holds Steam's 754
  assert.equal(book.of("game", "Celeste").minutes, 750);
  assert.equal(book.of("game", "Ico", 2001).rating, 0);
  assert.equal(s.parseFile("discs", '{"type":"discus-titles","version":1}\n'), null);
  assert.equal(s.parseFile("discs", '{"type":"discus-discs","version":2}\n'), null);
});

test("play time is counted once (the table of owned-discs.md)", () => {
  const t = (source, minutes, ...includes) => ({ source, minutes, includes });
  const cases = [
    [[t("Steam", 754), t("Switch", 100)], 854],
    [[t("Steam", 754), t("Playnite", 800, "Steam")], 800],
    [[t("Steam", 754), t("Playnite", 700, "Steam")], 754],
    [[t("Steam", 754), t("Playnite", 800, "Steam"), t("Galaxy", 900, "Steam")], 946],
    [[t("Steam", 754), t("Galaxy", 900, "Steam"), t("Playnite", 1000, "Galaxy", "Steam")], 1000],
    [[t("A", 50, "B"), t("B", 80, "A")], 80],
  ];
  for (const [times, total] of cases) assert.equal(s.totalMinutes(times), total, JSON.stringify(times));
});

const disc = (more = {}) => ({ format: "cd", artist: "Björk", album: "Post", ...more });

test("keys, ties and what wins", () => {
  assert.equal(s.discKey(disc({ album: " Post! " })), "cd|björk|post");
  assert.equal(s.discKey(disc({ artist: "Ed", album: "÷" })), "cd|ed|÷");
  const a = disc({ changedAt: 5 }), gone = disc({ changedAt: 5, removed: true });
  assert.equal(s.winners("discs", [gone], [{ device: "a", lines: [a] }], "z").values().next().value, a); // a tie keeps it
  const theirs = disc({ changedAt: 5, year: 1 });
  assert.equal(s.winners("discs", [a], [{ device: "z", lines: [theirs] }], "a").values().next().value, theirs); // then the larger id
});

test("changes keep what is known, a correction does not, and unknown fields stay", () => {
  const before = disc({ year: 1995, barcode: "075", shelf: "top", addedAt: 3, changedAt: 9 });
  const again = s.changed(before, disc(), { now: 5 });
  assert.deepEqual([again.year, again.barcode, again.shelf, again.addedAt, again.changedAt], [1995, "075", "top", 3, 10]);
  const fixed = s.changed(before, disc(), { exact: true, now: 20 });
  assert.deepEqual(["year" in fixed, "barcode" in fixed, fixed.shelf], [false, false, "top"]);
  const gone = s.changed(before, disc(), { removed: true, now: 20 });
  assert.equal(gone.removed, true);
  assert.equal(s.changed(gone, disc(), { now: 30 }).addedAt, 30);
  assert.equal(s.put("discs", [before, { junk: 1 }], [gone]).length, 2); // a line this version cannot read stays
});

test("a wish ends when the disc is bought and does not return", () => {
  const wish = disc({ changedAt: 10 });
  assert.equal(s.wanted(wish, undefined), true);
  assert.equal(s.wanted(wish, disc({ changedAt: 1 })), false); // owned
  assert.equal(s.wanted(wish, disc({ changedAt: 20, removed: true })), false); // bought and sold since
  assert.equal(s.wanted(wish, disc({ changedAt: 5, removed: true })), true); // sold before it was wished for
});

test("old marks become lines once, and never over a removal", () => {
  const marks = { "björk|post": ["cd", "record"] }, albums = [{ artist: "Björk", name: "Post", year: 1995 }];
  const lines = s.adopted(marks, albums, new Map());
  assert.deepEqual(lines.map(l => [l.format, l.year, l.changedAt]), [["cd", 1995, s.OLD_MARK], ["record", 1995, s.OLD_MARK]]);
  const known = s.winners("discs", [disc({ changedAt: 2, removed: true })]);
  assert.deepEqual(s.adopted(marks, albums, known).map(l => l.format), ["record"]);
});

const note = (title, what, more) => ({ kind: "movie", title, what, changedAt: 1, ...more });
const film = (year, format = "dvd") => ({ kind: "movie", format, title: "Dune", ...(year && { year }) });

test("facts belong to a title by name and year", () => {
  const notes = [note("Dune", "rating", { value: 4, year: 1984 }), note("Dune", "rating", { value: 9, year: 2021 }), note("Dune", "status", { value: "planned" })];
  const one = s.titleBook([film(1984)], [], notes.slice(0, 1).concat(notes[2]));
  assert.deepEqual([one.of("movie", "Dune", 1984).rating, one.of("movie", "Dune", 1984).status], [4, "planned"]);
  assert.equal(one.of("movie", "Dune").rating, 4); // the title without a year means the one there is
  const two = s.titleBook([film(1984), film(2021), film()], [], notes);
  assert.deepEqual([1984, 2021, undefined].map(y => [two.of("movie", "Dune", y).rating, two.of("movie", "Dune", y).status]), [[4, ""], [9, ""], [0, "planned"]]);
});

test("saving and taking away facts, and moving them with a corrected title", () => {
  const old = note("Dune", "rating", { value: 4, mood: "good" });
  const book = s.titleBook([film(1984)], [], [old]);
  const work = book.of("movie", "Dune", 1984);
  const [line] = s.factLines(work, [{ what: "rating", value: 8 }], 100);
  assert.deepEqual(line, { kind: "movie", title: "Dune", year: 1984, what: "rating", value: 8, mood: "good", changedAt: 100 });
  const gone = s.factLines(work, [{ what: "rating", removed: true }], 100);
  assert.deepEqual(gone.map(l => [l.removed, "year" in l]), [[true, false]]); // the line it belongs to, as it was
  const [time] = s.factLines(work, [{ what: "time", source: "PC", minutes: 5, includes: [] }], 100);
  assert.equal("includes" in time, false);

  const after = s.titleBook([{ kind: "movie", format: "dvd", title: "Dune Part One", year: 2021 }], [], [old]);
  const moved = s.movedFacts(work, after.of("movie", "Dune Part One", 2021), after, 200);
  assert.deepEqual(moved.map(l => [l.title, l.year, !!l.removed]), [["Dune Part One", 2021, false], ["Dune", undefined, true]]);
});

test("sorting movies and games", () => {
  const items = [{ name: "B", format: "DVD", year: 1999, rating: 0, minutes: 90 }, { name: "A", format: "Steam", steam: true, rating: 7, minutes: 0 }];
  assert.deepEqual(s.titleShelves(items, "name")[0].items.map(i => i.name), ["A", "B"]);
  assert.deepEqual(s.titleShelves(items, "year").map(x => x.heading), ["1990s", "Year unknown"]);
  assert.deepEqual(s.titleShelves(items, "genre").map(x => x.heading), ["DVD", "Steam"]);
  assert.deepEqual(s.titleShelves(items, "rating").map(x => x.heading), [null, "Not rated"]);
  assert.deepEqual(s.titleShelves(items, "played").map(x => x.items[0].name), ["B", "A"]);
  assert.deepEqual([s.stars(9), s.playText(754), s.playText(120), s.playText(5)], ["★★★★½", "12 h 34 min", "2 h", "5 min"]);
});
