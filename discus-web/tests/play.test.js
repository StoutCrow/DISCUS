import test from "node:test";
import assert from "node:assert/strict";
import { CLIENT, handoffOffer, handoffSave, parseLrc, fromLrclib, lessLike, listening, plainBio } from "../public/play.js";
import { lyricLines } from "../public/lib.js";

const s = (id, more) => ({ id, title: id, artist: "A", ...more });
const left = { entry: [s("a"), s("b")], current: "b", position: 42000, changed: "2026-12-31T10:00:00Z", changedBy: "DiscusDesktop" };

test("another device's queue is offered at its song and place", () => {
  const offer = handoffOffer(left, { answered: null, song: null, position: 0 });
  assert.equal(offer.index, 1);
  assert.equal(offer.position, 42);
  assert.equal(offer.from, "DiscusDesktop");
});

test("nothing is offered twice, from this app, from an empty queue, or when it is already here", () => {
  assert.equal(handoffOffer(left, { answered: left.changed, song: null, position: 0 }), null);
  assert.equal(handoffOffer({ ...left, changedBy: CLIENT }, { song: null, position: 0 }), null);
  assert.equal(handoffOffer({ changedBy: "x" }, { song: null, position: 0 }), null);
  assert.equal(handoffOffer(undefined, { song: null, position: 0 }), null);
  assert.equal(handoffOffer(left, { song: s("b"), position: 40 }), null);
  assert.ok(handoffOffer(left, { song: s("b"), position: 10 }));
});

test("the queue is saved without radio, around the current song", () => {
  assert.deepEqual(handoffSave([s("a"), s("b")], 1, 3.2), { ids: ["a", "b"], index: 1, position: 3200 });
  assert.deepEqual(handoffSave([s("r", { radio: "https://x" }), s("b")], 0, 9), { ids: ["b"], index: 0, position: 0 });
  assert.equal(handoffSave([s("r", { radio: "https://x" })], 0, 9), null);
  const long = Array.from({ length: 1000 }, (_, i) => s(String(i)));
  const kept = handoffSave(long, 500, 0);
  assert.equal(kept.ids.length, 300);
  assert.equal(kept.ids[kept.index], "500");
});

test("an .lrc file shows like the server's lyrics, in order of time", () => {
  const { synced, lines } = lyricLines(parseLrc("[ar:x]\n[00:05.50]Second\n[00:01.00]<00:01.00>First <00:02.00>line\n"));
  assert.ok(synced);
  assert.deepEqual(lines.map(l => [l.start, l.text]), [[1, "First line"], [5.5, "Second"]]);
  assert.deepEqual(parseLrc("no times"), []);
  assert.equal(lyricLines(fromLrclib({ plainLyrics: "a\nb" })).lines.length, 2);
  assert.deepEqual(fromLrclib(null), []);
});

test("Less like this takes out the artist and close genres, and keeps the rest", () => {
  const song = s("x", { artist: "Loud", genre: "Metal" });
  const coming = [s("1", { artist: "loud" }), s("2", { artist: "B", genre: "Metal" }), s("3", { artist: "C", genre: "Folk" }), s("4", { artist: "D" })];
  assert.deepEqual(lessLike(coming, song).map(x => x.id), ["3", "4"]);
});

test("listening adds up the server's play counts", () => {
  const got = listening([{ name: "One", artist: "A", artistId: "a", playCount: 5 }, { name: "Two", artist: "A", artistId: "a", playCount: 2 }, { name: "Never", artist: "B" }],
    [{ title: "x", playCount: 1 }, { title: "y", playCount: 4 }, { title: "z" }]);
  assert.equal(got.plays, 7);
  assert.equal(got.heard, 2);
  assert.deepEqual(got.artists, [{ name: "A", id: "a", plays: 7 }]);
  assert.deepEqual(got.songs.map(x => x.title), ["y", "x"]);
});

test("a biography is shown as text", () => {
  assert.equal(plainBio('Born &amp; raised. <b>Loud</b>. <a href="https://last.fm/x">Read more on Last.fm</a>.'), "Born & raised. Loud.");
});
