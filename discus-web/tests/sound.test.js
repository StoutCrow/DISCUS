import test from "node:test";
import assert from "node:assert/strict";
import { analyse, levelsAt, peaks, placeholder, power, BANDS, FPS, RATE } from "../public/sound.js";

const tone = (hz, seconds, loud = () => 1) => Float32Array.from({ length: seconds * RATE }, (_, i) => loud(i / RATE) * Math.sin((2 * Math.PI * hz * i) / RATE));

test("the FFT finds a tone in its own bin", () => {
  const p = power(tone(1000, 1).slice(0, 512));
  assert.equal(p.indexOf(Math.max(...p)), 32); // 1000 Hz at 31.25 Hz a bin
});

test("a low tone moves the bass and a high one the treble", async () => {
  const low = levelsAt(await analyse(tone(80, 2)), 1), high = levelsAt(await analyse(tone(5000, 2)), 1);
  assert.ok(low.bass > 0.15 && low.treble < 0.05, JSON.stringify(low));
  assert.ok(high.treble > 0.2 && high.bass < 0.05, JSON.stringify(high));
  assert.equal(low.bands.length, BANDS);
});

test("the picture follows the song: quiet where it is quiet", async () => {
  const sound = await analyse(tone(100, 4, t => (t < 2 ? 0.02 : 1)));
  assert.equal(sound.frames, 4 * FPS);
  assert.ok(levelsAt(sound, 1).energy < levelsAt(sound, 3).energy / 4);
});

test("nothing is made up: silence is still and past the end there is nothing", async () => {
  const sound = await analyse(new Float32Array(RATE));
  assert.equal(levelsAt(sound, 0.5).energy, 0);
  assert.equal(levelsAt(sound, 5), null);
  assert.equal(levelsAt(null, 0), null);
});

test("the seek bar's bars follow loudness, and the stand-in is the same for the same song", () => {
  const bars = peaks(tone(100, 2, t => (t < 1 ? 0.5 : 1)), 4);
  assert.equal(bars[3], 1);
  assert.ok(Math.abs(bars[0] - 0.5) < 0.02);
  assert.deepEqual(placeholder("a", 8), placeholder("a", 8));
  assert.ok(placeholder("b", 50).every(v => v > 0 && v <= 1));
});
