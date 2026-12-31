import { test } from "node:test";
import assert from "node:assert/strict";
import * as s from "../public/shelf.js";

test("extended credit and provenance fields persist and clear on exact correction", () => {
  const base = {
    format: "record",
    artist: "Radiohead",
    album: "In Rainbows",
    producer: "Nigel Godrich",
    mastering: "Bob Ludwig",
    mixing: "Nigel Godrich",
    coverArtist: "Stanley Donwood",
    photographer: "Colin Greenwood",
    studio: "Halswell House",
    pressingPlant: "Optimal Media",
    matrix: "XLCD-324-A1",
    catalog: "XLCD 324",
    bookletUrls: ["https://example.com/p1.jpg", "https://example.com/p2.jpg"],
  };
  const updated = s.changed(base, { format: "record", artist: "Radiohead", album: "In Rainbows" }, { now: 100 });
  assert.equal(updated.producer, "Nigel Godrich");
  assert.equal(updated.pressingPlant, "Optimal Media");
  assert.deepEqual(updated.bookletUrls, ["https://example.com/p1.jpg", "https://example.com/p2.jpg"]);

  const cleared = s.changed(updated, { format: "record", artist: "Radiohead", album: "In Rainbows", bookletUrls: [] }, { exact: true, now: 200 });
  for (const k of ["producer", "mastering", "mixing", "coverArtist", "photographer", "studio", "pressingPlant", "matrix", "catalog", "bookletUrls"]) {
    assert.equal(k in cleared, false, `${k} should be cleared on exact correction`);
  }
});

test("parseCreditNames and parseBookletUrls normalize and deduplicate", () => {
  assert.deepEqual(s.parseCreditNames("Bob Ludwig, Emily Lazar; bob ludwig | Greg Calbi"), ["Bob Ludwig", "Emily Lazar", "Greg Calbi"]);
  assert.deepEqual(s.parseBookletUrls("https://a.test/1.jpg\n https://a.test/2.jpg , https://a.test/1.jpg\n"), ["https://a.test/1.jpg", "https://a.test/2.jpg"]);
});

test("creditsOfDisc merges record over album and handles legacy artwork/catalogNumber", () => {
  const c = s.creditsOfDisc(
    { mastering: "Emily Lazar", catalog: "CAT-1", bookletUrls: ["https://a.test/1.jpg"] },
    { producer: "Rick Rubin", artwork: "Storm Thorgerson", catalogNumber: "OLD-1" },
  );
  assert.equal(c.producer, "Rick Rubin");
  assert.equal(c.mastering, "Emily Lazar");
  assert.equal(c.coverArtist, "Storm Thorgerson");
  assert.equal(c.catalog, "CAT-1");
  assert.deepEqual(c.bookletUrls, ["https://a.test/1.jpg"]);
});

test("discsMatchingCredit builds clickable human credits graph across discs and albums", () => {
  const discs = [
    { format: "record", artist: "Daft Punk", album: "Random Access Memories", year: 2013, studio: "Conway Recording Studios", mastering: "Bob Ludwig, Chab" },
    { format: "cd", artist: "Radiohead", album: "In Rainbows", year: 2007, mastering: "Bob Ludwig", producer: "Nigel Godrich" },
    { format: "cd", artist: "Removed", album: "Gone", mastering: "Bob Ludwig", removed: true },
  ];
  const albums = [
    { id: "a1", artist: "Beck", name: "Sea Change", year: 2002, producer: "Nigel Godrich", mastering: "Bob Ludwig" },
  ];
  const ludwig = s.discsMatchingCredit("Bob Ludwig", discs, albums);
  assert.equal(ludwig.length, 3);
  assert.deepEqual(ludwig.map(m => m.name), ["Sea Change", "Random Access Memories", "In Rainbows"]);
  assert.deepEqual(ludwig[0].roles, ["Mastering"]);

  const godrich = s.discsMatchingCredit("nigel godrich", discs, albums);
  assert.equal(godrich.length, 2);
  assert.deepEqual(godrich.map(m => m.name), ["Sea Change", "In Rainbows"]);
});

test("buildPreservationManifest and buildCueSheet produce clean JSON and CUE outputs", () => {
  const item = { name: "Moon Safari", artist: "Air", year: 1998, genre: "Electronic" };
  const record = {
    format: "cd",
    artist: "Air",
    album: "Moon Safari",
    year: 1998,
    edition: "Original",
    producer: "Air",
    mastering: "Nilesh Patel",
    studio: "Abbey Road Studios",
    matrix: "7243-8-44978-2-8",
    catalog: "CDV 2848",
    bookletUrls: ["https://example.com/booklet-1.jpg", "https://example.com/booklet-2.jpg"],
  };
  const songs = [
    { title: "La femme d'argent", duration: 430 },
    { title: "Sexy Boy", duration: 298 },
  ];
  const manifest = s.buildPreservationManifest({ item, record, songs, format: "cd", exportedAt: "2026-12-31T00:00:00.000Z" });
  assert.equal(manifest.schema, "discus-preservation-manifest/v1");
  assert.equal(manifest.release.catalogNumber, "CDV 2848");
  assert.equal(manifest.credits.mastering, "Nilesh Patel");
  assert.equal(manifest.provenance.matrixRunout, "7243-8-44978-2-8");
  assert.equal(manifest.tracks.length, 2);
  assert.equal(manifest.tracks[1].durationSeconds, 298);

  const cue = s.buildCueSheet({ item, record, songs });
  assert.match(cue, /REM GENRE "Electronic"/);
  assert.match(cue, /REM DATE 1998/);
  assert.match(cue, /PERFORMER "Air"/);
  assert.match(cue, /TITLE "Moon Safari"/);
  assert.match(cue, /TRACK 01 AUDIO[\s\S]*INDEX 01 00:00:00/);
  assert.match(cue, /TRACK 02 AUDIO[\s\S]*INDEX 01 07:10:00/);
});
