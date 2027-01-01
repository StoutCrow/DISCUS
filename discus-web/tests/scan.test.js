import test from "node:test";
import assert from "node:assert/strict";
import { decodeRow, checks } from "../public/scan.js";

const L = ["3211", "2221", "2122", "1411", "1132", "1231", "1114", "1312", "1213", "3112"];
const FIRST = ["LLLLLL", "LLGLGG", "LLGGLG", "LLGGGL", "LGLLGG", "LGGLLG", "LGGGLL", "LGLGLG", "LGLGGL", "LGGLGL"];
const flip = s => [...s].reverse().join("");

/** The bars and gaps of a code, as a row of grey pixels [px] wide for each module. */
function row(code, px, { blur = 0, noise = 0, shade = false } = {}) {
  const eight = code.length === 8;
  const full = code.length === 12 ? "0" + code : code;
  const half = eight ? 4 : 6;
  const left = eight ? full.slice(0, 4) : full.slice(1, 7);
  const sides = eight ? "LLLL" : FIRST[+full[0]];
  let widths = "111";
  [...left].forEach((d, i) => (widths += sides[i] === "G" ? flip(L[+d]) : L[+d]));
  widths += "11111" + [...full.slice(-half)].map(d => L[+d]).join("") + "111";
  const quiet = 10;
  const modules = [...Array(quiet).fill(0)];
  [...widths].forEach((w, i) => modules.push(...Array(+w).fill(i % 2 ? 0 : 1)));
  modules.push(...Array(quiet).fill(0));
  const n = Math.round(modules.length * px);
  let grey = Array.from({ length: n }, (_, x) => {
    // how much of this pixel is covered by dark modules
    let dark = 0;
    for (let s = 0; s < 8; s++) dark += modules[Math.min(modules.length - 1, Math.floor((x + (s + 0.5) / 8) / px))];
    return 220 - 190 * dark / 8;
  });
  for (let b = 0; b < blur; b++) grey = grey.map((v, i) => (v + (grey[i - 1] ?? v) + (grey[i + 1] ?? v)) / 3);
  let seed = 7;
  return Uint8Array.from(grey, (v, i) => {
    seed = (seed * 1103515245 + 12345) % 2147483648;
    const lit = shade ? 0.5 + 0.5 * i / n : 1;
    return Math.max(0, Math.min(255, v * lit + (seed / 2147483648 - 0.5) * noise));
  });
}

test("reads EAN-13, UPC-A and EAN-8, at several sizes", () => {
  for (const code of ["9780306406157", "5012394144777", "036000291452", "96385074"]) {
    for (const px of [2, 2.4, 3.7, 6]) assert.equal(decodeRow(row(code, px)), code, `${code} at ${px}`);
  }
});

test("reads a barcode held upside down, blurred, noisy or half in shadow", () => {
  assert.equal(decodeRow(row("9780306406157", 3).reverse()), "9780306406157");
  assert.equal(decodeRow(row("5012394144777", 3, { blur: 1, noise: 30 })), "5012394144777");
  assert.equal(decodeRow(row("036000291452", 4, { shade: true })), "036000291452");
});

test("reads nothing from a wrong check digit or a picture without bars", () => {
  assert.equal(decodeRow(row("9780306406158", 3)), null);
  assert.equal(decodeRow(new Uint8Array(800).fill(128)), null);
  assert.equal(decodeRow(Uint8Array.from({ length: 800 }, (_, i) => (i * 37) % 251)), null);
  assert.ok(checks("4006381333931"));
  assert.ok(!checks("4006381333932"));
});
