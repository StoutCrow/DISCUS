import test from "node:test";
import assert from "node:assert/strict";
import { chosen, lerpColor, mixPalette, VISUALIZERS, ACCENTS, COVER_STYLES, DECK_STYLES, INTENSITIES, VIZ_QUALITIES } from "../public/visualizer.js";

test("lerpColor and mixPalette interpolate RGB colors cleanly", () => {
  assert.deepEqual(lerpColor([0, 100, 200], [100, 200, 0], 0.5), [50, 150, 100]);
  assert.deepEqual(lerpColor([10, 20, 30], [110, 120, 130], 2), [110, 120, 130]);

  const mixed = mixPalette([[0, 0, 0], [200, 100, 50]], [[100, 200, 100], [0, 0, 50]], 0.25);
  assert.deepEqual(mixed, [[25, 50, 25], [150, 75, 50]]);
});

test("visualizer and look option lists include expected modes", () => {
  assert.deepEqual(VISUALIZERS.map(([id]) => id), ["grooves", "orbit", "landscape", "ink", "aurora", "ripples", "pixels", "particles", "bars", "off"]);
  assert.ok(ACCENTS.some(([id]) => id === "album"));
  assert.ok(ACCENTS.some(([id, label]) => id === "ultrasonic" && label === "Ultrasonic 2009"));
  assert.ok(DECK_STYLES.some(([id]) => id === "glass"));
  assert.ok(INTENSITIES.some(([id]) => id === "balanced"));
  assert.deepEqual(VIZ_QUALITIES.map(([id]) => id), ["rich", "eco"]);
});

test("choices kept by an earlier version still count, and unknown ones do not", () => {
  assert.equal(chosen(INTENSITIES, "subtle", "balanced"), "calm");
  assert.equal(chosen(ACCENTS, "cobalt", "album"), "blue");
  assert.equal(chosen(ACCENTS, null, "album"), "album");
  assert.equal(chosen(COVER_STYLES, "nonsense", "glow"), "glow");
});
