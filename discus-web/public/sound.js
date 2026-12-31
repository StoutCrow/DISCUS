// What a song sounds like, read from a small copy of it (32 kbps) instead of from the player. The player's own sound is
// never routed through the page: an iPhone stops that when it locks. Pure parts are tested without a browser.

export const FPS = 20, BANDS = 16, RATE = 16000, BARS = 160;
const SIZE = 512;
const EDGES = Array.from({ length: BANDS + 1 }, (_, i) => 45 * (7200 / 45) ** (i / BANDS)); // Hz

/** In-place FFT of real input: power for the first half of the bins. */
export function power(re) {
  const n = re.length, im = new Float32Array(n);
  for (let i = 1, j = 0; i < n; i++) {
    let bit = n >> 1;
    for (; j & bit; bit >>= 1) j ^= bit;
    j ^= bit;
    if (i < j) { const t = re[i]; re[i] = re[j]; re[j] = t; }
  }
  for (let len = 2; len <= n; len <<= 1) {
    const a = (-2 * Math.PI) / len, half = len >> 1;
    for (let k = 0; k < half; k++) {
      const wr = Math.cos(a * k), wi = Math.sin(a * k);
      for (let i = k; i < n; i += len) {
        const j = i + half;
        const xr = re[j] * wr - im[j] * wi, xi = re[j] * wi + im[j] * wr;
        re[j] = re[i] - xr; im[j] = im[i] - xi;
        re[i] += xr; im[i] += xi;
      }
    }
  }
  const out = new Float32Array(n / 2);
  for (let i = 0; i < out.length; i++) out[i] = re[i] * re[i] + im[i] * im[i];
  return out;
}

const top = (values, part) => Float32Array.from(values).sort()[Math.floor((values.length - 1) * part)] || 0;

/** One loudness bar for each of `count` slices, 0..1, the loudest being 1. */
export function peaks(samples, count = BARS) {
  const out = new Float32Array(count), step = samples.length / count;
  for (let b = 0; b < count; b++) {
    const from = Math.floor(b * step), to = Math.floor((b + 1) * step);
    let sum = 0;
    for (let i = from; i < to; i++) sum += samples[i] * samples[i];
    out[b] = Math.sqrt(sum / Math.max(1, to - from));
  }
  const most = Math.max(...out);
  return most ? out.map(v => v / most) : out;
}

/**
 * The song's loudness in 16 bands, 20 times a second, each 0..255 against that band's own loud moments, so quiet
 * treble moves as much as heavy bass. `pause` is awaited now and then so the page stays quick.
 */
export async function analyse(samples, rate = RATE, pause = async () => {}) {
  const frames = Math.max(1, Math.floor((samples.length / rate) * FPS));
  const raw = Array.from({ length: BANDS }, () => new Float32Array(frames));
  const window = Float32Array.from({ length: SIZE }, (_, i) => 0.5 - 0.5 * Math.cos((2 * Math.PI * i) / (SIZE - 1)));
  const bins = EDGES.map(hz => Math.round((hz * SIZE) / rate));
  for (let f = 0; f < frames; f++) {
    const at = Math.floor((f * rate) / FPS), part = new Float32Array(SIZE);
    for (let i = 0; i < SIZE; i++) part[i] = (samples[at + i] || 0) * window[i];
    const p = power(part);
    for (let b = 0; b < BANDS; b++) {
      const from = Math.min(bins[b], p.length - 1), to = Math.max(from + 1, Math.min(bins[b + 1], p.length));
      let sum = 0;
      for (let i = from; i < to; i++) sum += p[i];
      raw[b][f] = Math.sqrt(sum / (to - from));
    }
    if (f % 300 === 299) await pause();
  }
  const levels = new Uint8Array(frames * BANDS);
  const loudest = Math.max(...raw.map(r => top(r, 0.98)));
  raw.forEach((r, b) => {
    const full = Math.max(top(r, 0.98), loudest * 0.02); // a band with nothing in it stays still
    for (let f = 0; f < frames; f++) levels[f * BANDS + b] = full ? Math.min(255, 255 * (r[f] / full) ** 0.8) : 0;
  });
  return { frames, levels, peaks: peaks(samples) };
}

/** What sounds at `time`: 16 bands 0..1, and bass, mid, treble and energy made from them. Null past the end or with no sound. */
export function levelsAt(sound, time) {
  const f = Math.floor(time * FPS);
  if (!sound || f < 0 || f >= sound.frames) return null;
  const bands = Array.from(sound.levels.subarray(f * BANDS, (f + 1) * BANDS), v => v / 255);
  const mean = (a, b) => bands.slice(a, b).reduce((x, y) => x + y, 0) / (b - a);
  const bass = mean(0, 5), mid = mean(5, 12), treble = mean(12, 16);
  return { bands, bass, mid, treble, energy: bass * 0.45 + mid * 0.35 + treble * 0.2 };
}

/** A fixed, made-up shape for the seek bar until the song's own is known; the same for the same song. */
export function placeholder(id, count = BARS) {
  let seed = 7;
  for (const c of String(id)) seed = (seed * 31 + c.charCodeAt(0)) >>> 0;
  return Float32Array.from({ length: count }, (_, i) => {
    seed = (seed * 1103515245 + 12345) >>> 0;
    return 0.35 + 0.2 * Math.sin(i * 0.19 + (seed % 7) * 0.1) + 0.3 * ((seed >>> 16) % 100) / 100;
  });
}

const LONGEST = 15 * 60; // seconds: a whole mix or a book would not fit in a phone's memory

/** Reads songs one at a time and keeps the last few. `address(song)` is where the small copy is. */
export function createSound(address) {
  const kept = new Map();
  let running = null;

  async function decode(bytes) {
    const Offline = window.OfflineAudioContext || window.webkitOfflineAudioContext;
    let context;
    try { context = new Offline(1, 1, RATE); } catch { context = new Offline(1, 1, 44100); }
    const buffer = await new Promise((yes, no) => context.decodeAudioData(bytes, yes, no)?.then?.(yes, no));
    return { samples: buffer.getChannelData(0), rate: buffer.sampleRate };
  }

  return {
    /** The song's sound, once it is read; null when it can't be. */
    async read(song) {
      if (!song?.id || (song.duration || 0) > LONGEST) return null;
      if (kept.has(song.id)) return kept.get(song.id);
      if (running?.id === song.id) return running.work;
      running?.stop.abort();
      const stop = new AbortController();
      const work = (async () => {
        try {
          const res = await fetch(address(song), { signal: stop.signal });
          if (!res.ok) return null;
          const { samples, rate } = await decode(await res.arrayBuffer());
          if (stop.signal.aborted) return null;
          const sound = await analyse(samples, rate, () => new Promise(r => setTimeout(r)));
          kept.set(song.id, sound);
          if (kept.size > 4) kept.delete(kept.keys().next().value);
          return sound;
        } catch { return null; }
        finally { if (running?.id === song.id) running = null; }
      })();
      running = { id: song.id, stop, work };
      return work;
    },
    of: id => kept.get(id) || null,
  };
}
