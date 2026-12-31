// Disctop's three machines, from its own pictures (art/, painted by tools/make-analog-art.ps1).
// The pictures only ever turn or scale, so the phone's graphics chip does the moving.
import { needleAngle, reelRadii } from "./lib.js";

// Places are Disctop's: the housing is 302 x 268 units; the turning parts lie on a deck inside it.
const W = 302, H = 268;
export const MACHINES = [["vinyl", "Vinyl"], ["cd", "CD"], ["cassette", "Cassette"]];
// Disctop's turntable finishes and record colours (Customise.cs); the first of each has no suffix in art/.
export const FINISHES = [["", "Walnut"], ["oak", "Oak"], ["black", "Black"], ["white", "White"], ["silver", "Silver"]];
export const RECORDS = [["", "Black"], ["red", "Red"], ["blue", "Blue"], ["green", "Green"], ["amber", "Amber"], ["ivory", "Ivory"]];
const variant = (list, id) => (id && list.some(([v]) => v === id) ? `-${id}` : "");

const pct = (el, x, y, w, h) => Object.assign(el.style, { left: `${(x / W) * 100}%`, top: `${(y / H) * 100}%`, width: `${(w / W) * 100}%`, height: `${(h / H) * 100}%` });
const make = (tag, className) => Object.assign(document.createElement(tag), { className });

export function createDeck(stage, keys) {
  let playing = false, playKey = null, spinRaf = 0, bounceTimer = 0;
  let look = null, arm = [], packs = [], label = null, names = [], sharpie = null, accent = null, dressed = "", suffix = { body: "", platter: "" };

  function draw(next) {
    look = next;
    stage.replaceChildren();
    stage.dataset.look = look;
    arm = []; packs = []; label = null; names = []; sharpie = null; accent = null; playKey = null;
    const [dx, dy, ds] = look === "cassette" ? [36, 4, 0.8] : look === "cd" ? [6, 10, 1] : [14, 10, 1];
    // a part in the deck's units
    const at = (el, x, y, w, h) => { pct(el, dx + x * ds, dy + y * ds, w * ds, h * ds); stage.append(el); return el; };
    const media = el => ((el.dataset.media = ""), el); // what comes out of the sleeve
    const part = (file, x, y, w, h, className = "") => at(Object.assign(make("img", className), { src: `art/${file}.png`, alt: "" }), x, y, w, h);
    const body = file => { const el = Object.assign(make("img"), { src: `art/${file}.png`, alt: "" }); pct(el, 0, 0, W, H); stage.append(el); };
    const round = (cx, cy, r, className) => at(Object.assign(make("img", className), { alt: "" }), cx - r, cy - r, r * 2, r * 2);

    if (look === "vinyl") {
      body("vinyl-body" + suffix.body);
      part("vinyl-platter" + suffix.platter, 3, 3, 246, 246);
      media(part("vinyl-turning", 19, 19, 212, 212, "spin"));
      media(at(make("div", "groove-sheen spin"), 19, 19, 212, 212));
      label = media(round(125, 125, 38.5, "spin label"));
      at(make("div", "spindle"), 122.4, 122.4, 5.2, 5.2);
      const shadow = part("vinyl-shadow", 231 + 4, -3 + 5, 52, 220, "arm arm-shadow");
      shadow.style.transformOrigin = "50% 18.2%";
      const needle = part("vinyl-arm", 235, 1, 44, 212, "arm");
      needle.style.transformOrigin = "50% 17%";
      arm = [shadow, needle];
    } else if (look === "cd") {
      body("cd-body");
      part("cd-well", 26, 6, 238, 238);
      media(part("cd-turning", 39, 19, 212, 212, "spin"));
      media(at(make("div", "cd-sheen spin"), 39, 19, 212, 212));
      label = media(round(145, 125, 46, "spin label"));
      sharpie = media(at(make("div", "cdr-sharpie spin"), 39, 19, 212, 212));
      part("cd-hub", 123, 103, 44, 44, "spin");
    } else {
      body("tape-body");
      accent = at(make("div", "accent"), 17, 42, 256, 126);
      part("tape-inside", 44, 87, 202, 72);
      const windowEl = at(make("div", "window"), 46, 89, 198, 68);
      // the tape packs, cut off at the window's edge
      packs = [90, 200].map(x => {
        const pack = Object.assign(make("img"), { src: "art/tape-pack.png", alt: "" });
        Object.assign(pack.style, { left: `${((x - 47 - 46) / 198) * 100}%`, top: `${((123 - 47 - 89) / 68) * 100}%`, width: `${(94 / 198) * 100}%`, height: `${(94 / 68) * 100}%` });
        windowEl.append(pack);
        return pack;
      });
      part("tape-glass", 44, 87, 202, 72);
      part("tape-shell", 0, 0, 290, 250);
      names = [[57, "title"], [70, "artist"], [81, "meta"]].map(([middle, kind]) => at(make("div", "written " + kind), 35, middle - 8, 220, 16));
      for (const x of [90, 200]) part("tape-hub", x - 22, 123 - 22, 44, 44, "spin reel");
      // the big keys under the door, placed in the machine's own units
      for (const [name, x, width, label, press] of [["prev", 30, 74, "Previous", keys.prev], ["play", 108, 86, "Play", keys.toggle], ["next", 198, 74, "Next", keys.next]]) {
        const button = Object.assign(make("button", "key"), { type: "button", onclick: press });
        button.setAttribute("aria-label", label);
        const image = Object.assign(make("img"), { src: `art/tape-${name}.png`, alt: "" });
        button.append(image);
        pct(button, x - 5, 201, width + 10, 50);
        stage.append(button);
        if (name === "play") playKey = button;
      }
      for (const el of stage.children) if (el !== stage.firstChild && !el.classList.contains("key")) media(el);
      drawPlayKey();
    }
  }

  function progress(value) {
    const angle = `${needleAngle(value)}deg`;
    for (const el of arm) el.style.setProperty("--arm-angle", angle);
    reelRadii(value).forEach((r, i) => { if (packs[i]) packs[i].style.transform = `scale(${r / 46})`; });
  }

  const isComplex = () => stage.closest("#player")?.dataset.look === "complex";

  function rampSpin(on) {
    cancelAnimationFrame(spinRaf);
    const anims = [...stage.querySelectorAll(".spin")].flatMap(el => el.getAnimations?.() || []);
    if (!anims.length) {
      stage.classList.toggle("spindle-on", on);
      return;
    }
    const complex = isComplex();
    const target = on ? 1 : 0;
    const duration = complex ? (on ? 540 : 960) : (on ? 320 : 480);
    const starts = anims.map(a => {
      if (on && a.playState === "paused") a.play();
      return a.playbackRate ?? (on ? 0 : 1);
    });
    if (!on) stage.classList.add("coasting");
    else stage.classList.remove("coasting");
    const t0 = performance.now();
    const step = now => {
      const p = Math.min(1, (now - t0) / duration);
      const ease = complex && !on ? 1 - (1 - p) ** 4 : 1 - (1 - p) ** 3;
      anims.forEach((a, i) => { a.playbackRate = starts[i] + (target - starts[i]) * ease; });
      if (p < 1) {
        spinRaf = requestAnimationFrame(step);
      } else {
        stage.classList.remove("coasting");
        if (!on) anims.forEach(a => { a.playbackRate = 1; a.pause(); });
      }
    };
    spinRaf = requestAnimationFrame(step);
  }

  // The cover's average colour, for the CD without art and the cassette's insert.
  function colourOf(image) {
    try {
      const canvas = Object.assign(document.createElement("canvas"), { width: 1, height: 1 });
      const ctx = canvas.getContext("2d", { willReadFrequently: true });
      ctx.drawImage(image, 0, 0, 1, 1);
      const [r, g, b] = ctx.getImageData(0, 0, 1, 1).data;
      return `rgb(${r}, ${g}, ${b})`;
    } catch { return ""; }
  }

  function drawPlayKey() {
    if (!playKey) return;
    playKey.firstChild.src = `art/tape-${playing ? "pause" : "play"}.png`;
    playKey.setAttribute("aria-label", playing ? "Pause" : "Play");
  }

  return {
    show(next, song, coverUrl, dress = {}) {
      const wanted = { body: variant(FINISHES, dress.finish), platter: variant(RECORDS, dress.record) };
      const key = wanted.body + wanted.platter;
      if (next !== look || key !== dressed) {
        const at = arm[1]?.style.getPropertyValue("--arm-angle");
        suffix = wanted;
        dressed = key;
        draw(next);
        if (at) for (const el of arm) el.style.setProperty("--arm-angle", at);
        stage.classList.toggle("playing", playing);
      }
      stage.dataset.burned = dress.burned ? "true" : "false";
      if (names[0]) {
        names[0].textContent = song?.title || "";
        names[1].textContent = song?.artist || "";
        if (names[2]) names[2].textContent = ["SIDE A", song?.album, song?.year > 0 ? song.year : ""].filter(Boolean).join(" · ");
      }
      if (sharpie) sharpie.textContent = dress.burned ? (song?.album || song?.title || "Mixtape") : "";
      const target = label, tint = accent;
      if (target) { if (target.getAttribute("src") !== coverUrl) target.src = coverUrl; }
      else if (tint) {
        const image = new Image();
        image.onload = () => (tint.style.backgroundColor = colourOf(image));
        image.src = coverUrl;
      }
    },
    progress,
    /** Smooth GPU-composited directional swap for song changes. */
    swap(dir = 1) {
      const x = (dir || 1) * 28;
      const timing = { duration: 420, easing: "cubic-bezier(0.22, 1, 0.36, 1)", fill: "backwards" };
      for (const el of stage.querySelectorAll("[data-media]")) {
        el.animate([{ translate: `${x}px 0px`, opacity: 0 }, { translate: "0px 0px", opacity: 1 }], timing);
      }
    },
    /** The record or CD comes out of its sleeve from the left; a tape drops in from above. */
    load(coverUrl) {
      const tape = look === "cassette", complex = isComplex();
      const x = tape ? 0 : -0.4 * stage.clientWidth, y = tape ? -0.6 * stage.clientHeight : 0;
      const timing = {
        duration: complex ? 680 : 500,
        delay: complex ? 180 : 250,
        easing: complex ? "cubic-bezier(0.16, 1, 0.3, 1)" : "cubic-bezier(.3, 0, .2, 1)",
        fill: "backwards",
      };
      // `translate`, so that the turning (a transform) carries on
      for (const el of stage.querySelectorAll("[data-media]")) {
        const frames = complex && !tape
          ? [{ translate: `${x}px ${y}px`, scale: "0.94", opacity: 0.7 }, { translate: "0px 0px", scale: "1", opacity: 1 }]
          : [{ translate: `${x}px ${y}px` }, { translate: "0px 0px" }];
        el.animate(frames, timing);
      }
      stage.querySelector(".sleeve")?.remove();
      if (tape) return;
      const sleeve = Object.assign(make("img", "sleeve"), { src: coverUrl, alt: "" });
      stage.append(sleeve);
      sleeve.animate([{ translate: "0% 0", opacity: 1 }, { translate: "-12% 0", opacity: 1, offset: 0.7 }, { translate: "-40% 0", opacity: 0 }], { ...timing, duration: complex ? 880 : 750, fill: "both" })
        .finished.finally(() => sleeve.remove()).catch(() => {});
    },
    playing: on => {
      const was = playing;
      playing = on;
      stage.classList.toggle("playing", on);
      if (on && !was && look === "cassette") {
        clearTimeout(bounceTimer);
        stage.classList.remove("deck-bounce");
        void stage.offsetWidth;
        stage.classList.add("deck-bounce");
        bounceTimer = setTimeout(() => stage.classList.remove("deck-bounce"), 280);
      }
      rampSpin(on);
      drawPlayKey();
    },
  };
}
