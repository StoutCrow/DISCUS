import { test } from "node:test";
import assert from "node:assert/strict";
import { buildMix, songKey, genreWords, normalize } from "../public/mix.js";

let n = 0;
const song = (title, artist, genre, more = {}) => ({ id: String(++n), title, artist, genre, ...more });
const titles = list => list.map(s => s.title);
const flat = () => 0; // no luck in the order

test("words and keys", () => {
  assert.equal(normalize("The Beach Boys!"), "thebeachboys");
  assert.deepEqual([...genreWords("Alt. Rock / Music")], ["alt", "rock"]);
  assert.equal(songKey(song("Hey", "A", "")), songKey(song("hey!", "a", "")));
});

test("genre, artist and similar songs qualify; year and luck do not", () => {
  const seed = song("Seed", "A", "Rock", { year: 1990 });
  const picks = buildMix({
    seeds: [seed], exclude: new Set([songKey(seed)]), random: flat,
    similar: new Set([songKey(song("Told", "D", "Ambient"))]),
    candidates: [seed, song("Same genre", "B", "Rock"), song("Own", "A", "Jazz"), song("Told", "D", "Ambient"), song("Year only", "C", "Jazz", { year: 1990 })],
  });
  assert.deepEqual(titles(picks).sort(), ["Own", "Same genre", "Told"]);
});

test("disliked songs stay out, one copy of a song is enough", () => {
  const picks = buildMix({
    seeds: [song("Seed", "A", "Rock")], taste: s => (s.title === "No" ? 0 : 1),
    candidates: [song("No", "B", "Rock"), song("Twice", "C", "Rock"), song("twice", "c", "Rock")],
  });
  assert.equal(picks.length, 1);
});

test("a seed without a genre borrows its artist's", () => {
  const picks = buildMix({ seeds: [song("Seed", "A", "")], random: flat, candidates: [song("Theirs", "A", "Jazz"), song("Other", "B", "Jazz"), song("Far", "C", "Rock")] });
  assert.deepEqual(titles(picks).sort(), ["Other", "Theirs"]);
});

test("one artist does not take over, and their songs are spaced", () => {
  const candidates = [...Array.from({ length: 30 }, (_, i) => song(`a${i}`, "A", "Rock")), ...Array.from({ length: 40 }, (_, i) => song(`o${i}`, `B${i}`, "Rock"))];
  const picks = buildMix({ seeds: [song("Seed", "Z", "Rock")], candidates, count: 30 });
  assert.equal(picks.length, 30);
  assert.ok(picks.filter(s => s.artist === "A").length <= 4);
  assert.ok(picks.every((s, i) => !i || s.artist !== picks[i - 1].artist));
});

test("nothing close gives nothing", () => {
  assert.deepEqual(buildMix({ seeds: [song("Seed", "A", "Rock")], candidates: [song("Far", "B", "Jazz")] }), []);
});
