import { test } from "node:test";
import assert from "node:assert/strict";
import { collectionStats, gamesByYear, shelfTitles } from "../public/shelf.js";

const title = (kind, name, format, more) => ({ kind, title: name, format, addedAt: 1, ...more });
const note = (kind, name, what, more) => ({ kind, title: name, what, changedAt: 1, ...more });

test("a game owned twice counts once, finished board games are not listed, and no date comes last", () => {
  const all = shelfTitles(
    [title("game", "Portal", "PC"), title("game", "Portal", "PlayStation 3"), title("movie", "Heat", "dvd"),
      title("book", "Dune", "paperback"), title("boardgame", "Catan", "game")],
    [], [note("game", "Portal", "time", { source: "PC", minutes: 90 }), note("movie", "Heat", "rating", { value: 9 }),
      note("game", "Portal", "status", { value: "finished", date: "2026-03-02" }),
      note("book", "Dune", "status", { value: "finished" }), note("boardgame", "Catan", "status", { value: "finished", date: "2026-03-01" })]);
  const out = collectionStats(all);
  assert.deepEqual(out.played.map(t => [t.name, t.minutes]), [["Portal", 90]]);
  assert.deepEqual(out.rated.map(t => t.name), ["Heat"]);
  assert.deepEqual(out.months.map(([m, list]) => [m, list.map(t => t.name)]), [["2026-03", ["Portal"]], ["", ["Dune"]]]);
  assert.deepEqual(gamesByYear(all).map(([y, list]) => [y, list.length]), [["2026", 1]]);
});
