// Reads the barcode on a sleeve, case or book through the camera. Safari on iPhone has no barcode
// reader of its own, so the EAN-13, UPC-A and EAN-8 bars are read here, one line of pixels at a time.

// widths of the four bars and gaps of each digit, in modules
const L = ["3211", "2221", "2122", "1411", "1132", "1231", "1114", "1312", "1213", "3112"].map(p => [...p].map(Number));
const G = L.map(p => [...p].reverse());
// which of the six left digits are mirrored says what the thirteenth digit is
const FIRST = ["LLLLLL", "LLGLGG", "LLGGLG", "LLGGGL", "LGLLGG", "LGGLLG", "LGGGLL", "LGLGLG", "LGLGGL", "LGGLGL"];

export function checks(code) {
  const sum = [...code].reverse().reduce((n, d, i) => n + d * (i % 2 ? 3 : 1), 0);
  return sum % 10 === 0;
}

/** The widths of the dark and light runs of a line of grey pixels, and whether the first is dark. */
function runs(row) {
  const n = row.length, reach = Math.max(8, n >> 5);
  const level = new Float32Array(n);
  // halfway between the darkest and lightest pixel nearby, so a shadow across the label does not matter
  for (let i = 0; i < n; i++) {
    let low = 255, high = 0;
    for (let j = Math.max(0, i - reach); j < Math.min(n, i + reach); j += 2) {
      if (row[j] < low) low = row[j];
      if (row[j] > high) high = row[j];
    }
    level[i] = high - low < 30 ? low - 1 : (low + high) / 2;
  }
  const widths = [];
  let dark = row[0] < level[0], from = 0;
  const startsDark = dark;
  for (let i = 1; i < n; i++) {
    if ((row[i] < level[i]) === dark) continue;
    // the edge lies between two pixels: taking it from their greys reads thin bars far better
    const a = row[i - 1] - level[i - 1], b = row[i] - level[i];
    const edge = i - 1 + (a === b ? 0.5 : Math.min(1, Math.max(0, a / (a - b))));
    widths.push(edge - from);
    from = edge;
    dark = !dark;
  }
  widths.push(n - from);
  return { widths, startsDark };
}

function digit(widths, at, patterns) {
  const total = widths[at] + widths[at + 1] + widths[at + 2] + widths[at + 3];
  let best = -1, least = 1.3;
  for (let d = 0; d < patterns.length; d++) {
    let off = 0;
    for (let i = 0; i < 4; i++) off += Math.abs(widths[at + i] * 7 / total - patterns[d][i]);
    if (off < least) { least = off; best = d; }
  }
  return best;
}

/** [count] digits on each side of the middle guard, starting at the dark run [start]. */
function read(widths, start, count) {
  const length = 11 + count * 8;
  if (start + length > widths.length) return null;
  let total = 0;
  for (let i = start; i < start + length; i++) total += widths[i];
  const module = total / (11 + count * 14);
  // the blank margin at both ends: without it any row of stripes can pass for a code
  if (start === 0 || widths[start - 1] < module * 4 || !(widths[start + length] >= module * 4)) return null;
  const guard = (at, runsOf) => {
    for (let i = at; i < at + runsOf; i++) if (widths[i] < module * 0.35 || widths[i] > module * 1.9) return false;
    return true;
  };
  if (!guard(start, 3) || !guard(start + 3 + count * 4, 5) || !guard(start + length - 3, 3)) return null;
  let left = "", sides = "", right = "";
  for (let i = 0; i < count; i++) {
    const at = start + 3 + i * 4;
    let d = digit(widths, at, L), side = "L";
    if (count === 6) {
      const mirrored = digit(widths, at, G);
      if (mirrored >= 0 && (d < 0 || off(widths, at, G[mirrored]) < off(widths, at, L[d]))) { d = mirrored; side = "G"; }
    }
    const r = digit(widths, start + 8 + count * 4 + i * 4, L);
    if (d < 0 || r < 0) return null;
    left += d;
    sides += side;
    right += r;
  }
  if (count === 4) return checks(left + right) ? left + right : null;
  const first = FIRST.indexOf(sides);
  const code = first + left + right;
  if (first < 0 || !checks(code)) return null;
  return first === 0 ? code.slice(1) : code; // a UPC-A is written with its twelve digits
}

function off(widths, at, pattern) {
  const total = widths[at] + widths[at + 1] + widths[at + 2] + widths[at + 3];
  return pattern.reduce((sum, w, i) => sum + Math.abs(widths[at + i] * 7 / total - w), 0);
}

/** The barcode on a line of grey pixels, either way up, or null. */
export function decodeRow(row) {
  const { widths, startsDark } = runs(row);
  for (const [line, dark] of [[widths, startsDark], [[...widths].reverse(), widths.length % 2 ? startsDark : !startsDark]]) {
    for (const count of [6, 4]) {
      for (let i = dark ? 0 : 1; i < line.length; i += 2) {
        const code = read(line, i, count);
        if (code) return code;
      }
    }
  }
  return null;
}

/** The camera over the page until a barcode is read twice alike. Resolves with it, or null. */
export async function scanBarcode(h) {
  const stream = await navigator.mediaDevices.getUserMedia({ video: { facingMode: "environment", width: { ideal: 1920 } }, audio: false });
  const video = h("video", { muted: true, autoplay: true, playsInline: true });
  const cancel = h("button", { type: "button", className: "quiet" }, "Cancel");
  const box = h("dialog", { className: "disc-modal scan", ariaLabel: "Scan a barcode" },
    h("div", { className: "scan-view" }, video), h("p", {}, "Hold the barcode along the line."), cancel);
  document.body.append(box);
  video.srcObject = stream;
  box.showModal();
  video.play().catch(() => {});

  const canvas = document.createElement("canvas");
  const draw = canvas.getContext("2d", { willReadFrequently: true });
  return new Promise(resolve => {
    let last = null, timer = 0, found = null;
    const stop = () => box.close();
    cancel.onclick = stop;
    addEventListener("hashchange", stop, { once: true });
    box.addEventListener("close", () => {
      clearTimeout(timer);
      removeEventListener("hashchange", stop);
      stream.getTracks().forEach(t => t.stop());
      box.remove();
      resolve(found);
    }, { once: true });
    const look = () => {
      const width = video.videoWidth, height = video.videoHeight;
      if (width) {
        // the middle band, which is what the line on screen points at
        const band = Math.round(height * 0.3);
        canvas.width = width;
        canvas.height = band;
        draw.drawImage(video, 0, (height - band) / 2, width, band, 0, 0, width, band);
        const { data } = draw.getImageData(0, 0, width, band);
        const row = new Uint8Array(width);
        for (let line = 1; line <= 12; line++) {
          const y = Math.floor(band * line / 13);
          for (let x = 0; x < width; x++) {
            const p = (y * width + x) * 4;
            row[x] = (data[p] * 2 + data[p + 1] * 5 + data[p + 2]) >> 3;
          }
          const code = decodeRow(row);
          if (!code) continue;
          if (code === last) { found = code; return stop(); }
          last = code;
        }
      }
      timer = setTimeout(look, 120);
    };
    look();
  });
}
