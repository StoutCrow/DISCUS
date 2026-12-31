import test from "node:test";
import assert from "node:assert/strict";
import { orphans, fmt, shuffled, nextIndex, lyricLines, lineAt, sweep, shelves, needleAngle, reelRadii, eraMachine, isBurnedMix, originalReleaseOrder, detectEdition, classifyRelease } from "../public/lib.js";
import { progressState, formatEpisode, farText, changed, yearInMedia } from "../public/shelf.js";

test("times", () => {
  assert.equal(fmt(0), "0:00");
  assert.equal(fmt(125.9), "2:05");
  assert.equal(fmt(undefined), "0:00");
});

test("queue end, repeat all, repeat one", () => {
  assert.equal(nextIndex(0, 3, "off", true), 1);
  assert.equal(nextIndex(2, 3, "off", true), -1);
  assert.equal(nextIndex(2, 3, "all", false), 0);
  assert.equal(nextIndex(1, 3, "one", true), 1);
  assert.equal(nextIndex(1, 3, "one", false), 2, "the Next button leaves a repeated song");
});

test("disliked songs go to the end of a shuffle and none are lost", () => {
  const state = s => (s === "b" ? "disliked" : s === "c" ? "hearted" : "none");
  for (let i = 0; i < 50; i++) {
    const out = shuffled(["a", "b", "c", "d"], state);
    assert.equal(out.at(-1), "b");
    assert.deepEqual([...out].sort(), ["a", "b", "c", "d"]);
  }
});

test("word times are used, and estimated when missing", () => {
  const { synced, lines } = lyricLines([{
    kind: "main", synced: true,
    line: [{ start: 1000, value: "Word by" }, { start: 6000, value: "no times here" }],
    cueLine: [{ index: 0, cue: [{ start: 1000, end: 2000, value: "Word " }, { start: 2000, value: "by" }] }],
  }]);
  assert.equal(synced, true);
  assert.deepEqual(lines[0].words.map(w => [w.start, w.end]), [[1, 2], [2, 6]]);
  assert.equal(lines[1].words.length, 3);
  assert.ok(lines[1].words.at(-1).end <= 6 + 13 * 0.13 + 1e-9);
  assert.equal(lineAt(lines, 0.5), -1);
  assert.equal(lineAt(lines, 5.9), 0);
  assert.equal(lineAt(lines, 60), 1);
  assert.equal(sweep(lines[0].words[0], 1.5), 0.5);
});

test("no lyrics and unsynced lyrics", () => {
  assert.deepEqual(lyricLines(undefined), { synced: false, lines: [] });
  assert.equal(lyricLines([{ synced: false, line: [{ value: "a" }] }]).lines[0].text, "a");
});

test("removing a saved set keeps songs another set holds", () => {
  const sets = [{ key: "a", songIds: ["1", "2"] }, { key: "b", songIds: ["2", "3"] }];
  assert.deepEqual(orphans(sets, "a"), ["1"]);
  assert.deepEqual(orphans(sets, "missing"), []);
});

test("disc shelves group by decade and genre, unknown last", () => {
  const albums = [{ name: "B", year: 1994, genre: "Rock" }, { name: "A", genre: "" }, { name: "C", year: 1971, genre: "rock " }, { name: "D", year: 1990, genre: "Ambient" }];
  const read = sort => shelves(albums, sort).map(s => [s.heading, s.albums.map(a => a.name).join("")]);
  assert.deepEqual(read("name"), [[null, "ABCD"]]);
  assert.deepEqual(read("year"), [["1970s", "C"], ["1990s", "DB"], ["Year unknown", "A"]]);
  assert.deepEqual(read("genre"), [["Ambient", "D"], ["Rock", "BC"], ["No genre", "A"]]);
});

test("the needle goes inward and the tape moves from one reel to the other", () => {
  assert.ok(needleAngle(1) > needleAngle(0) && needleAngle(0) > 0 && needleAngle(1) < 60);
  assert.deepEqual(reelRadii(0).map(Math.round), [46, 22]);
  assert.deepEqual(reelRadii(1).map(Math.round), [22, 46]);
});

test("era-dependent analog selects vinyl pre-1982, cassette 1982-1992, CD 1993+, and CD-R/cassette for mixtapes", () => {
  assert.deepEqual(eraMachine({ year: 1977 }), { machine: "vinyl", burned: false, eraLabel: "Vinyl · 1977" });
  assert.deepEqual(eraMachine({ year: 1982 }), { machine: "cassette", burned: false, eraLabel: "Cassette · 1982" });
  assert.deepEqual(eraMachine({ year: 1992 }), { machine: "cassette", burned: false, eraLabel: "Cassette · 1992" });
  assert.deepEqual(eraMachine({ year: 1993 }), { machine: "cd", burned: false, eraLabel: "CD · 1993" });
  assert.deepEqual(eraMachine({}), { machine: "vinyl", burned: false, eraLabel: "Vinyl" });
  assert.deepEqual(eraMachine({ year: 2001 }, { isMix: true }), { machine: "cd", burned: true, eraLabel: "Mixtape · CD-R" });
  assert.deepEqual(eraMachine({ year: 1987 }, { isMix: true }), { machine: "cassette", burned: false, eraLabel: "Mixtape · Cassette" });
});

test("isBurnedMix detects burned CD-R and mixtape discs", () => {
  assert.equal(isBurnedMix({ format: "cdr" }), true);
  assert.equal(isBurnedMix({ burned: true }), true);
  assert.equal(isBurnedMix({ genre: "Summer Mixtape" }), true);
  assert.equal(isBurnedMix({ notes: "Burned CD-R for road trip" }), true);
  assert.equal(isBurnedMix({ genre: "Indie Rock", notes: "First pressing" }), false);
});

test("originalReleaseOrder sorts by discNumber and track, preserving ties", () => {
  const tracks = [
    { id: "b2", discNumber: 2, track: 2 },
    { id: "a2", discNumber: 1, track: 2 },
    { id: "a1", discNumber: 1, track: 1 },
    { id: "b1", discNumber: 2, track: 1 },
  ];
  assert.deepEqual(originalReleaseOrder(tracks).map(t => t.id), ["a1", "a2", "b1", "b2"]);
});

test("detectEdition identifies Original, Remaster, Live, and Vinyl Rip", () => {
  assert.equal(detectEdition({ title: "Track (2014 Remaster)" }), "Remaster");
  assert.equal(detectEdition({ title: "Track (Live at Budokan)" }), "Live");
  assert.equal(detectEdition({ comment: "24-bit Vinyl Rip" }), "Vinyl Rip");
  assert.equal(detectEdition({ edition: "Original" }), "Original");
  assert.equal(detectEdition({ title: "Plain Track" }), "");
  assert.equal(detectEdition({ title: "Plain Track" }, { defaultOriginal: true }), "Original");
});

test("classifyRelease distinguishes Album, EP, and Single and respects explicit tags", () => {
  assert.equal(classifyRelease({ songCount: 1 }), "Single");
  assert.equal(classifyRelease({ songCount: 2 }), "Single");
  assert.equal(classifyRelease({ songCount: 4, duration: 900 }), "EP");
  assert.equal(classifyRelease({ songCount: 5 }), "EP");
  assert.equal(classifyRelease({ songCount: 4, duration: 2400 }), "Album");
  assert.equal(classifyRelease({ songCount: 10, duration: 1500 }), "Album");
  assert.equal(classifyRelease({ duration: 1200 }), "EP");
  assert.equal(classifyRelease({ songCount: 8, releaseType: "ep" }), "EP");
  assert.equal(classifyRelease({ songCount: 1, releaseTypes: ["album"] }), "Album");
  assert.equal(classifyRelease({ songCount: 5, name: "Midnight (Single)" }), "Single");
  assert.equal(classifyRelease({ songCount: 7, name: "Summer [EP]" }), "EP");
});

test("non-music shelf helpers: progressState, formatEpisode, farText, changed fields, and yearInMedia", () => {
  assert.equal(progressState(""), "Not started");
  assert.equal(progressState("planned"), "Not started");
  assert.equal(progressState("started"), "In progress");
  assert.equal(progressState("finished"), "Finished");
  assert.equal(progressState("stopped"), "Stopped");

  assert.equal(formatEpisode(2, 4), "S02E04");
  assert.equal(formatEpisode(1, 0), "S01");
  assert.equal(farText({ what: "progress", unit: "episode", of: 2, value: 4 }), "S02E04");

  const device = changed(null, { kind: "console", format: "accessory", title: "DualSense", paired: "PS5", battery: "Good", warranty: "2027-01" }, { now: 1000 });
  assert.equal(device.paired, "PS5");
  assert.equal(device.battery, "Good");
  assert.equal(device.warranty, "2027-01");

  const summary = yearInMedia([
    { kind: "movie", title: "Film", status: "finished", date: "2026-03-10", tv: false },
    { kind: "movie", title: "Show", status: "finished", date: "2026-04-02", tv: true },
    { kind: "game", key: "game|hades|", title: "Hades", status: "finished", date: "2026-05-01", minutes: 900 },
    { kind: "book", title: "Dune", status: "finished", date: "2026-06-15", pages: 412 },
  ], "2026");
  assert.equal(summary.movies, 2);
  assert.equal(summary.tvShows, 1);
  assert.equal(summary.games, 1);
  assert.equal(summary.gameMinutes, 900);
  assert.equal(summary.books, 1);
  assert.equal(summary.pages, 412);
  assert.equal(summary.totalFinished, 4);
});