import test from "node:test";
import assert from "node:assert/strict";
import { extractBands, lerpColor, mixPalette, VISUALIZERS, ACCENTS, DECK_STYLES, INTENSITIES, VIZ_QUALITIES } from "../public/visualizer.js";

test("extractBands separates bass, mid, and treble energy", () => {
  const empty = extractBands(new Uint8Array(0));
  assert.deepEqual(empty, { bass: 0, mid: 0, treble: 0, energy: 0 });

  // 256 FFT at 48000 Hz => 187.5 Hz per bin: bin 0..1 are bass (<250 Hz), bin 2..13 are mid, bin 14..64 are treble
  const bins = new Uint8Array(128);
  bins[0] = 255;
  bins[1] = 255;
  const bassHeavy = extractBands(bins, 48000, 256);
  assert.equal(bassHeavy.bass, 1);
  assert.equal(bassHeavy.mid, 0);
  assert.equal(bassHeavy.treble, 0);
  assert.ok(bassHeavy.energy > 0.4);

  const trebleBins = new Uint8Array(128);
  for (let i = 14; i <= 64; i++) trebleBins[i] = 255;
  const trebleHeavy = extractBands(trebleBins, 48000, 256);
  assert.equal(trebleHeavy.bass, 0);
  assert.equal(trebleHeavy.mid, 0);
  assert.equal(trebleHeavy.treble, 1);
});

test("lerpColor and mixPalette interpolate RGB colors cleanly", () => {
  assert.deepEqual(lerpColor([0, 100, 200], [100, 200, 0], 0.5), [50, 150, 100]);
  assert.deepEqual(lerpColor([10, 20, 30], [110, 120, 130], 2), [110, 120, 130]);

  const mixed = mixPalette([[0, 0, 0], [200, 100, 50]], [[100, 200, 100], [0, 0, 50]], 0.25);
  assert.deepEqual(mixed, [[25, 50, 25], [150, 75, 50]]);
});

test("visualizer and look option lists include expected modes", () => {
  assert.deepEqual(VISUALIZERS.map(([id]) => id), ["grooves", "landscape", "ink", "aurora", "ripples", "off"]);
  assert.ok(ACCENTS.some(([id]) => id === "album"));
  assert.ok(ACCENTS.some(([id, label]) => id === "ultrasonic" && label === "Ultrasonic 2009"));
  assert.ok(DECK_STYLES.some(([id]) => id === "glass"));
  assert.ok(INTENSITIES.some(([id]) => id === "balanced"));
  assert.deepEqual(VIZ_QUALITIES.map(([id]) => id), ["rich", "eco"]);
});
