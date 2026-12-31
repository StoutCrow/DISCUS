// Audio-reactive visualizers for Complex mode: Canvas 2D with Web Audio FFT analysis
// and a graceful harmonic fallback when audio analysis is unavailable or silent.

// The same names and the same order on every device.
export const VISUALIZERS = [
  ["grooves", "Grooves"],
  ["orbit", "Orbital Grooves"],
  ["landscape", "Landscape"],
  ["ink", "Ink"],
  ["aurora", "Aurora"],
  ["ripples", "Ripples"],
  ["pixels", "LCD Pixels"],
  ["particles", "Particles"],
  ["bars", "Bars"],
  ["off", "Off"],
];

/** The accent colours of Disctop's Customize page. "copper" is Disc UI's own; "album" is Complex mode's only. */
export const ACCENTS = [
  ["album", "From the cover"],
  ["copper", "Copper"],
  ["red", "Red", "#C0392B"],
  ["amber", "Amber", "#C77F0A"],
  ["green", "Green", "#2E8B57"],
  ["teal", "Teal", "#12868C"],
  ["blue", "Blue", "#2868C7"],
  ["ultrasonic", "Ultrasonic 2009", "#1E78B4"],
  ["violet", "Violet", "#7C55C4"],
  ["rose", "Rose", "#C2447A"],
];

/** How the cover is shown in Complex mode; the TV app's three. */
export const COVER_STYLES = [
  ["framed", "Framed"],
  ["glow", "Ambient glow"],
  ["disc", "Spinning disc"],
];

export const DECK_STYLES = [
  ["glass", "Glass"],
  ["sleek", "Sleek"],
  ["classic", "Classic"],
];

export const INTENSITIES = [
  ["calm", "Calm"],
  ["balanced", "Balanced"],
  ["vivid", "Vivid"],
];

export const VIZ_QUALITIES = [
  ["rich", "Rich"],
  ["eco", "Eco"],
];

// names used by earlier versions
const OLD = { subtle: "calm", theme: "copper", crimson: "red", emerald: "green", cobalt: "blue" };
export const chosen = (options, value, otherwise) => {
  const v = OLD[value] || value;
  return options.some(([id]) => id === v) ? v : otherwise;
};

const DEFAULT_PALETTE = [
  [227, 160, 107],
  [184, 118, 72],
  [136, 94, 152],
  [92, 134, 168],
];

const clamp01 = v => Math.min(1, Math.max(0, v || 0));

export function lerpColor(a, b, t) {
  const k = clamp01(t);
  return [
    Math.round(a[0] + (b[0] - a[0]) * k),
    Math.round(a[1] + (b[1] - a[1]) * k),
    Math.round(a[2] + (b[2] - a[2]) * k),
  ];
}

export function mixPalette(from, to, t) {
  return from.map((c, i) => lerpColor(c, to[i] || c, t));
}

const rgba = (c, a) => `rgba(${c[0]}, ${c[1]}, ${c[2]}, ${a})`;

/** Nothing sounds, or it is not known yet: the pictures drift and nothing beats. */
const STILL = { bass: 0, mid: 0, treble: 0, energy: 0, bands: null };

/** `heard()` gives what sounds now (sound.js `levelsAt`), or null. */
export function createVisualizer(canvas, audio, heard = () => null) {
  const ctx = canvas.getContext("2d", { alpha: true });
  let mode = "grooves";
  let intensity = "balanced";
  let quality = "rich";
  let theme = "dark";
  let active = false;
  let playing = false;
  let frame = 0;
  let lastTime = 0;
  let phase = 0;

  let currentPalette = DEFAULT_PALETTE.map(c => [...c]);
  let targetPalette = DEFAULT_PALETTE.map(c => [...c]);

  const smooth = { bass: 0, mid: 0, treble: 0, energy: 0, bands: new Float32Array(16) };
  let prevBass = 0;
  const ripples = [];
  const particles = Array.from({ length: 36 }, (_, i) => ({
    x: ((i * 73) % 100) / 100,
    y: ((i * 41) % 100) / 100,
    r: 1 + (i % 3) * 0.8,
    speed: 0.3 + (i % 5) * 0.14,
    phase: i * 0.7,
  }));

  function resize() {
    if (!canvas.isConnected) return;
    const dpr = quality === "eco" ? 1 : Math.min(window.devicePixelRatio || 1, 2);
    const w = Math.max(1, Math.floor(canvas.clientWidth * dpr));
    const h = Math.max(1, Math.floor(canvas.clientHeight * dpr));
    if (canvas.width !== w || canvas.height !== h) {
      canvas.width = w;
      canvas.height = h;
    }
  }

  const ro = typeof ResizeObserver !== "undefined" ? new ResizeObserver(resize) : null;
  ro?.observe(canvas);

  function gain() {
    return intensity === "calm" ? 0.6 : intensity === "vivid" ? 1.45 : 1.0;
  }

  function readAudio(dt) {
    const raw = (playing && heard()) || STILL;
    const g = gain();
    const rate = playing ? Math.min(1, dt * 10) : Math.min(1, dt * 4);
    smooth.bass += (clamp01(raw.bass * g) - smooth.bass) * rate;
    smooth.mid += (clamp01(raw.mid * g) - smooth.mid) * rate;
    smooth.treble += (clamp01(raw.treble * g) - smooth.treble) * rate;
    smooth.energy += (clamp01(raw.energy * g) - smooth.energy) * rate;
    for (let i = 0; i < 16; i++) smooth.bands[i] += (clamp01((raw.bands?.[i] || 0) * g) - smooth.bands[i]) * rate;
  }

  function drawBloom(w, h, alphaScale) {
    const cx = w * (0.5 + 0.06 * Math.sin(phase * 0.27));
    const cy = h * (0.42 + 0.05 * Math.cos(phase * 0.21));
    const r1 = Math.min(w, h) * (0.48 + smooth.bass * 0.16 * gain());
    const g1 = ctx.createRadialGradient(cx, cy, r1 * 0.04, cx, cy, r1);
    g1.addColorStop(0, rgba(currentPalette[0], (0.16 + smooth.energy * 0.18) * alphaScale));
    g1.addColorStop(0.5, rgba(currentPalette[1], (0.08 + smooth.mid * 0.1) * alphaScale));
    g1.addColorStop(1, rgba(currentPalette[0], 0));
    ctx.fillStyle = g1;
    ctx.beginPath();
    ctx.arc(cx, cy, r1, 0, Math.PI * 2);
    ctx.fill();

    const cx2 = w * (0.5 - 0.1 * Math.cos(phase * 0.19));
    const cy2 = h * (0.48 + 0.08 * Math.sin(phase * 0.24));
    const r2 = Math.min(w, h) * (0.38 + smooth.treble * 0.14 * gain());
    const g2 = ctx.createRadialGradient(cx2, cy2, 0, cx2, cy2, r2);
    g2.addColorStop(0, rgba(currentPalette[2], (0.12 + smooth.treble * 0.14) * alphaScale));
    g2.addColorStop(1, rgba(currentPalette[2], 0));
    ctx.fillStyle = g2;
    ctx.beginPath();
    ctx.arc(cx2, cy2, r2, 0, Math.PI * 2);
    ctx.fill();
  }

  function drawGrooves(w, h, alphaScale) {
    const rich = quality === "rich";
    const cx = w * 0.5, cy = h * 0.44;
    const maxR = Math.min(w, h) * 0.58;
    const rings = rich ? 20 : 14;
    const scaleW = w / 420;
    for (let i = 1; i <= rings; i++) {
      const t = i / rings;
      const baseR = maxR * (0.16 + t * 0.84);
      const pulse = (i % 3 === 0 ? smooth.bass : i % 3 === 1 ? smooth.mid : smooth.treble) * (18 * gain());
      const r = baseR + pulse;
      const c = currentPalette[i % currentPalette.length];
      ctx.beginPath();
      ctx.arc(cx, cy, r, 0, Math.PI * 2);
      ctx.strokeStyle = rgba(c, (0.11 + (1 - t) * 0.22 + smooth.energy * 0.18) * alphaScale);
      ctx.lineWidth = (1.1 + smooth.bass * 2.1) * scaleW;
      ctx.stroke();

      // Rotating frequency arc
      const arcSpan = (0.35 + smooth.mid * 1.4) * Math.PI * 0.5;
      const start = phase * (i % 2 === 0 ? 0.35 : -0.25) + i * 0.85;
      const arcAlpha = (0.28 + smooth.treble * 0.35) * alphaScale;
      const arcWidth = (2.2 + smooth.treble * 3) * scaleW;
      if (rich) {
        ctx.beginPath();
        ctx.arc(cx, cy, r, start, start + arcSpan);
        ctx.strokeStyle = rgba(c, arcAlpha * 0.3);
        ctx.lineWidth = arcWidth * 2.6;
        ctx.stroke();
      }
      ctx.beginPath();
      ctx.arc(cx, cy, r, start, start + arcSpan);
      ctx.strokeStyle = rgba(c, arcAlpha);
      ctx.lineWidth = arcWidth;
      ctx.stroke();

      if (rich && i % 4 === 0) {
        const mx = cx + Math.cos(start + arcSpan) * r;
        const my = cy + Math.sin(start + arcSpan) * r;
        ctx.fillStyle = rgba(c, (0.45 + smooth.treble * 0.45) * alphaScale);
        ctx.beginPath();
        ctx.arc(mx, my, (2.2 + smooth.treble * 2) * scaleW, 0, Math.PI * 2);
        ctx.fill();
      }
    }
  }

  function drawLandscape(w, h, alphaScale) {
    const rich = quality === "rich";
    const layers = rich ? 6 : 5;
    const steps = rich ? 84 : 42;
    const baseY = h * 0.72;
    for (let l = 0; l < layers; l++) {
      const depth = l / (layers - 1);
      const c = currentPalette[l % currentPalette.length];
      const amp = (24 + depth * 56) * (0.35 + (l < 2 ? smooth.treble : l < 4 ? smooth.mid : smooth.bass) * 1.35) * gain();
      const yOff = baseY - (1 - depth) * h * 0.24;
      ctx.beginPath();
      ctx.moveTo(0, h);
      for (let s = 0; s <= steps; s++) {
        const nx = s / steps;
        const x = nx * w;
        const wave =
          Math.sin(nx * (4 + l * 1.5) + phase * (0.4 + l * 0.15) + l * 1.7) * 0.6 +
          Math.cos(nx * (9 - l) - phase * 0.3 + l) * 0.4;
        const y = yOff + wave * amp;
        ctx.lineTo(x, y);
      }
      ctx.lineTo(w, h);
      ctx.closePath();
      const grad = ctx.createLinearGradient(0, yOff - amp, 0, h);
      grad.addColorStop(0, rgba(c, (0.22 + depth * 0.22) * alphaScale));
      grad.addColorStop(1, rgba(c, 0.02 * alphaScale));
      ctx.fillStyle = grad;
      ctx.fill();
      if (rich) {
        ctx.strokeStyle = rgba(c, (0.14 + smooth.energy * 0.16) * alphaScale);
        ctx.lineWidth = 4.5 * (w / 420);
        ctx.stroke();
      }
      ctx.strokeStyle = rgba(c, (0.32 + smooth.energy * 0.3) * alphaScale);
      ctx.lineWidth = 1.5 * (w / 420);
      ctx.stroke();
    }
  }

  function drawInk(w, h, alphaScale) {
    const rich = quality === "rich";
    const blobs = rich ? 7 : 5;
    for (let i = 0; i < blobs; i++) {
      const c = currentPalette[i % currentPalette.length];
      const speed = 0.22 + i * 0.07;
      const bx = w * (0.5 + 0.28 * Math.sin(phase * speed + i * 1.9));
      const by = h * (0.42 + 0.22 * Math.cos(phase * speed * 0.8 + i * 2.3));
      const band = i % 2 === 0 ? smooth.bass : smooth.mid;
      const r = Math.min(w, h) * (0.24 + band * 0.28 * gain() + 0.05 * Math.sin(phase + i));
      const grad = ctx.createRadialGradient(bx, by, r * 0.06, bx, by, r);
      grad.addColorStop(0, rgba(c, (0.36 + smooth.energy * 0.26) * alphaScale));
      grad.addColorStop(0.38, rgba(c, (0.2 + smooth.mid * 0.16) * alphaScale));
      grad.addColorStop(0.72, rgba(c, (0.08 + smooth.treble * 0.08) * alphaScale));
      grad.addColorStop(1, rgba(c, 0));
      ctx.fillStyle = grad;
      ctx.beginPath();
      ctx.arc(bx, by, r, 0, Math.PI * 2);
      ctx.fill();
    }
  }

  function drawAurora(w, h, alphaScale) {
    const rich = quality === "rich";
    const ribbons = rich ? 5 : 4;
    const steps = rich ? 64 : 32;
    for (let r = 0; r < ribbons; r++) {
      const c = currentPalette[r % currentPalette.length];
      const yTop = h * (0.1 + r * 0.1);
      const yBot = h * (0.54 + r * 0.08);
      ctx.beginPath();
      for (let s = 0; s <= steps; s++) {
        const nx = s / steps;
        const x = nx * w;
        const sway = Math.sin(nx * 5 + phase * (0.45 + r * 0.12) + r * 1.4) * (28 + smooth.mid * 64 * gain());
        const y = yTop + sway;
        if (s === 0) ctx.moveTo(x, y);
        else ctx.lineTo(x, y);
      }
      for (let s = steps; s >= 0; s--) {
        const nx = s / steps;
        const x = nx * w;
        const sway = Math.cos(nx * 4 - phase * 0.35 + r) * (24 + smooth.bass * 54 * gain());
        ctx.lineTo(x, yBot + sway);
      }
      ctx.closePath();
      const grad = ctx.createLinearGradient(0, yTop, 0, yBot);
      grad.addColorStop(0, rgba(c, 0));
      grad.addColorStop(0.45, rgba(c, (0.24 + smooth.energy * 0.25) * alphaScale));
      grad.addColorStop(1, rgba(c, 0));
      ctx.fillStyle = grad;
      ctx.fill();
    }

    // Treble stardust with smooth particle trails in Rich GPU mode
    const scaleW = w / 420;
    for (let i = 0; i < particles.length; i++) {
      const p = particles[i];
      const c = currentPalette[i % currentPalette.length];
      const a = (0.18 + smooth.treble * 0.65) * (0.5 + 0.5 * Math.sin(phase * 2 + p.phase)) * alphaScale;
      const pr = p.r * (1 + smooth.treble * 1.4) * scaleW;
      const px = ((p.x + phase * 0.015 * p.speed) % 1) * w;
      const py = (p.y * 0.68 + 0.06 * Math.sin(phase * p.speed + p.phase)) * h;
      if (rich) {
        const trailSteps = 4;
        for (let t = trailSteps; t >= 1; t--) {
          const tp = phase - t * 0.08;
          const tx = ((p.x + tp * 0.015 * p.speed + 1) % 1) * w;
          const ty = (p.y * 0.68 + 0.06 * Math.sin(tp * p.speed + p.phase)) * h;
          const frac = (trailSteps - t + 1) / (trailSteps + 1);
          ctx.fillStyle = rgba(c, a * frac * 0.45);
          ctx.beginPath();
          ctx.arc(tx, ty, pr * frac * 0.85, 0, Math.PI * 2);
          ctx.fill();
        }
        ctx.fillStyle = rgba(c, a * 0.28);
        ctx.beginPath();
        ctx.arc(px, py, pr * 2.4, 0, Math.PI * 2);
        ctx.fill();
      }
      ctx.fillStyle = rgba(c, a);
      ctx.beginPath();
      ctx.arc(px, py, pr, 0, Math.PI * 2);
      ctx.fill();
    }
  }

  function drawRipples(w, h, dt, alphaScale) {
    const rich = quality === "rich";
    const cx = w * 0.5, cy = h * 0.44;
    const maxR = Math.hypot(w, h) * 0.62;
    const maxRipples = rich ? 20 : 14;
    const bassJump = smooth.bass - prevBass;
    if (playing && (bassJump > 0.055 || (!ripples.length && Math.sin(phase * 0.6) > 0.98))) {
      if (ripples.length < maxRipples) {
        ripples.push({
          r: Math.min(w, h) * 0.06,
          speed: 90 + smooth.bass * 180 * gain(),
          color: currentPalette[ripples.length % currentPalette.length],
          alpha: 0.45 + smooth.energy * 0.35,
          width: (1.5 + smooth.bass * 3) * (w / 420),
        });
      }
    }
    prevBass = smooth.bass;

    for (let i = ripples.length - 1; i >= 0; i--) {
      const rp = ripples[i];
      rp.r += rp.speed * dt;
      const life = 1 - rp.r / maxR;
      if (life <= 0) { ripples.splice(i, 1); continue; }
      const lw = rp.width * (0.6 + life * 0.6);
      if (rich) {
        ctx.beginPath();
        ctx.arc(cx, cy, rp.r, 0, Math.PI * 2);
        ctx.strokeStyle = rgba(rp.color, rp.alpha * life * alphaScale * 0.32);
        ctx.lineWidth = lw * 2.8;
        ctx.stroke();
      }
      ctx.beginPath();
      ctx.arc(cx, cy, rp.r, 0, Math.PI * 2);
      ctx.strokeStyle = rgba(rp.color, rp.alpha * life * alphaScale);
      ctx.lineWidth = lw;
      ctx.stroke();
    }

    // Center harmonic halo
    const haloR = Math.min(w, h) * (0.14 + smooth.mid * 0.14 * gain());
    const grad = ctx.createRadialGradient(cx, cy, 0, cx, cy, haloR);
    grad.addColorStop(0, rgba(currentPalette[0], (0.24 + smooth.bass * 0.28) * alphaScale));
    if (rich) grad.addColorStop(0.5, rgba(currentPalette[1], (0.1 + smooth.mid * 0.14) * alphaScale));
    grad.addColorStop(1, rgba(currentPalette[0], 0));
    ctx.fillStyle = grad;
    ctx.beginPath();
    ctx.arc(cx, cy, haloR, 0, Math.PI * 2);
    ctx.fill();
  }

  // rings of grooves on tilted orbits around the middle, each with the sound of its own band
  function drawOrbit(w, h, alphaScale) {
    const cx = w * 0.5, cy = h * 0.44, scaleW = w / 420, small = Math.min(w, h);
    const rings = quality === "rich" ? 14 : 9;
    for (let i = 0; i < rings; i++) {
      const band = smooth.bands[Math.floor((i / rings) * 16)];
      const c = currentPalette[i % currentPalette.length];
      const r = small * (0.13 + 0.034 * i) * (1 + band * 0.12);
      const tilt = phase * (0.12 + i * 0.006) * (i % 2 ? -1 : 1) + i * 0.42;
      ctx.beginPath();
      ctx.ellipse(cx, cy, r, r * (0.42 + 0.3 * Math.abs(Math.sin(phase * 0.1 + i * 0.3))), tilt, 0, Math.PI * 2);
      ctx.strokeStyle = rgba(c, (0.16 + band * 0.55) * alphaScale);
      ctx.lineWidth = (1 + band * 3.2) * scaleW;
      ctx.stroke();
      const a = phase * (0.7 - i * 0.03) + i * 1.3, flat = 0.42 + 0.3 * Math.abs(Math.sin(phase * 0.1 + i * 0.3));
      const ox = Math.cos(a) * r, oy = Math.sin(a) * r * flat;
      ctx.beginPath();
      ctx.arc(cx + ox * Math.cos(tilt) - oy * Math.sin(tilt), cy + ox * Math.sin(tilt) + oy * Math.cos(tilt), (2 + band * 5) * scaleW, 0, Math.PI * 2);
      ctx.fillStyle = rgba(c, (0.5 + band * 0.5) * alphaScale);
      ctx.fill();
    }
  }

  // an old display: 16 columns of small squares, with a mark that falls slowly from each column's peak
  const falling = new Float32Array(16);
  function drawPixels(w, h, alphaScale) {
    const cells = quality === "rich" ? 18 : 12, gap = w * 0.006;
    const left = w * 0.06, cw = (w * 0.88) / 16, ch = (h * 0.5) / cells, bottom = h * 0.72;
    for (let b = 0; b < 16; b++) {
      const lit = Math.round(smooth.bands[b] * cells);
      falling[b] = Math.max(lit, falling[b] - 0.12);
      for (let y = 0; y < cells; y++) {
        const on = y < lit, mark = Math.floor(falling[b]) === y && y > 0;
        const c = currentPalette[Math.min(3, Math.floor((y / cells) * 4))];
        ctx.fillStyle = rgba(c, (on ? 0.62 : mark ? 0.5 : 0.06) * alphaScale);
        ctx.fillRect(left + b * cw + gap, bottom - (y + 1) * ch + gap, cw - gap * 2, ch - gap * 2);
      }
    }
  }

  // dust thrown outwards from the middle, faster when it is loud
  const dust = Array.from({ length: 150 }, (_, i) => ({ a: i * 2.39996, r: (i % 50) / 50, band: i % 16, size: 0.8 + (i % 4) * 0.5 }));
  function drawParticles(w, h, dt, alphaScale) {
    const cx = w * 0.5, cy = h * 0.44, far = Math.hypot(w, h) * 0.55, scaleW = w / 420;
    const shown = quality === "rich" ? dust.length : 80;
    for (let i = 0; i < shown; i++) {
      const p = dust[i], band = smooth.bands[p.band];
      p.r += dt * (0.02 + band * 0.32) * (playing ? 1 : 0.3);
      if (p.r > 1) p.r -= 1;
      const a = p.a + phase * 0.05, r = far * (0.12 + p.r * 0.88);
      ctx.beginPath();
      ctx.arc(cx + Math.cos(a) * r, cy + Math.sin(a) * r, p.size * (1 + band * 2.6) * scaleW, 0, Math.PI * 2);
      ctx.fillStyle = rgba(currentPalette[i % 4], Math.sin(p.r * Math.PI) * (0.25 + band * 0.75) * alphaScale);
      ctx.fill();
    }
  }

  // bars standing around the cover, as on the phone
  function drawBars(w, h, alphaScale) {
    const cx = w * 0.5, cy = h * 0.44, inner = Math.min(w, h) * 0.4, long = Math.min(w, h) * 0.16;
    const count = quality === "rich" ? 96 : 64;
    ctx.lineCap = "round";
    ctx.lineWidth = ((Math.PI * 2 * inner) / count) * 0.45;
    for (let i = 0; i < count; i++) {
      // up one side and down the other, so the ring closes
      const at = (i < count / 2 ? i : count - 1 - i) / (count / 2 - 1) * 15, b = Math.floor(at), t = at - b;
      const v = smooth.bands[b] * (1 - t) + smooth.bands[Math.min(15, b + 1)] * t;
      const a = (i / count) * Math.PI * 2 - Math.PI / 2, r = inner + long * (0.03 + v);
      ctx.beginPath();
      ctx.moveTo(cx + Math.cos(a) * inner, cy + Math.sin(a) * inner);
      ctx.lineTo(cx + Math.cos(a) * r, cy + Math.sin(a) * r);
      ctx.strokeStyle = rgba(currentPalette[b % 4], (0.35 + v * 0.6) * alphaScale);
      ctx.stroke();
    }
  }

  function render(now) {
    frame = 0;
    if (!active || mode === "off" || document.hidden) return;
    const dt = lastTime ? Math.min(0.05, Math.max(0, (now - lastTime) / 1000)) : 0.016;
    lastTime = now;

    resize();
    const w = canvas.width, h = canvas.height;
    ctx.clearRect(0, 0, w, h);

    const calm = matchMedia("(prefers-reduced-motion: reduce)").matches;
    if (!calm) phase += dt * (playing ? 1 + smooth.energy * 0.65 : 0.18);
    readAudio(dt);
    currentPalette = mixPalette(currentPalette, targetPalette, Math.min(1, dt * 3));

    const alphaScale = theme === "light" ? 0.55 : 0.85;
    ctx.save();
    if (theme === "dark") ctx.globalCompositeOperation = "screen";

    if (quality === "rich") drawBloom(w, h, alphaScale);

    if (mode === "grooves") drawGrooves(w, h, alphaScale);
    else if (mode === "landscape") drawLandscape(w, h, alphaScale);
    else if (mode === "ink") drawInk(w, h, alphaScale);
    else if (mode === "aurora") drawAurora(w, h, alphaScale);
    else if (mode === "ripples") drawRipples(w, h, dt, alphaScale);
    else if (mode === "orbit") drawOrbit(w, h, alphaScale);
    else if (mode === "pixels") drawPixels(w, h, alphaScale);
    else if (mode === "particles") drawParticles(w, h, dt, alphaScale);
    else if (mode === "bars") drawBars(w, h, alphaScale);

    ctx.restore();

    if (!calm) frame = requestAnimationFrame(render);
  }

  function stopLoop() {
    cancelAnimationFrame(frame);
    frame = 0;
  }

  function startLoop() {
    stopLoop();
    if (!active || mode === "off" || document.hidden) return;
    lastTime = 0;
    frame = requestAnimationFrame(render);
  }

  function wake() {
    if (audio) playing = !audio.paused;
    if (!active || mode === "off" || document.hidden) return;
    startLoop();
  }

  if (typeof document !== "undefined") {
    document.addEventListener("visibilitychange", () => {
      if (document.hidden) stopLoop();
      else wake();
    });
  }
  if (typeof window !== "undefined") {
    window.addEventListener("pageshow", wake);
    window.addEventListener("focus", wake);
  }
  if (audio?.addEventListener) {
    audio.addEventListener("play", () => { playing = true; wake(); });
    audio.addEventListener("playing", () => { playing = true; wake(); });
    audio.addEventListener("pause", () => { playing = false; });
  }

  return {
    setMode(next) {
      mode = next || "grooves";
      if (active && mode !== "off") {
        startLoop();
      } else {
        stopLoop();
        ctx.clearRect(0, 0, canvas.width, canvas.height);
      }
    },
    setPalette(palette) {
      if (Array.isArray(palette) && palette.length >= 4) {
        targetPalette = palette.slice(0, 4).map(c => c.map(n => Math.max(0, Math.min(255, n | 0))));
      }
    },
    setIntensity(level) { intensity = level || "balanced"; },
    setQuality(next) {
      quality = next === "eco" ? "eco" : "rich";
      resize();
      if (active && mode !== "off") startLoop();
    },
    setTheme(next) { theme = next === "light" ? "light" : "dark"; },
    setPlaying(isPlaying) {
      playing = !!isPlaying;
      if (active && mode !== "off") startLoop();
    },
    setActive(isActive) {
      active = !!isActive;
      if (active && mode !== "off") {
        startLoop();
      } else {
        stopLoop();
        ctx.clearRect(0, 0, canvas.width, canvas.height);
      }
    },
    wake,
  };
}
