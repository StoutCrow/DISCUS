// The short feature tour: a ring around a real control and one sentence beside it. The first part runs on Home the first time
// the app opens, the second when the player is first opened with a song. Skip ends both for good; Settings plays them again.
// The same words, in the same order, as the other Discus apps (Disctop's FeatureTour.cs).

export const PARTS = {
  home: [
    ["library", "Library", "Your songs, and your albums as records, CDs and tapes."],
    ["settings", "Settings", "Everything else is here, and so is this tour."],
    ["play", "Play something", "Open the player with a song in it, and the tour goes on there."],
  ],
  player: [
    ["modes", "Simple and Complex", "Simple is the plain player. Complex adds the visualizer and Analog."],
    ["lyrics", "Lyrics", "The words follow the song as it plays."],
    ["labels", "Labels", "Tells a single from an album, and a remaster from the original."],
  ],
};

/** The part due next, from what was kept: nothing kept is a first start, and "done" is skipped or finished. */
export const due = kept => (kept === "done" ? null : kept === "player" ? "player" : "home");
/** What to keep once a part closes. */
export const after = (part, skipped) => (part === "home" && !skipped ? "player" : "done");

/** Where the label goes: below its control, else above, else beside it, and always on the screen. */
export function place(at, card, room, gap = 12) {
  const within = (v, size, all) => Math.max(gap, Math.min(v, all - size - gap));
  const x = within(at.x + at.width / 2 - card.width / 2, card.width, room.width);
  if (at.y + at.height + gap + card.height + gap <= room.height) return { x, y: at.y + at.height + gap };
  if (at.y - gap - card.height >= gap) return { x, y: at.y - gap - card.height };
  const right = at.x + at.width + 2 * gap + card.width <= room.width;
  return { x: within(right ? at.x + at.width + gap : at.x - gap - card.width, card.width, room.width), y: within(at.y + at.height / 2 - card.height / 2, card.height, room.height) };
}

/** `find(key)` gives the control of a step; one that is not on the screen is left out. */
export function createTour(h, store, find) {
  const seen = key => { const el = find(key), r = el?.getBoundingClientRect(); return r?.width && r.height ? r : null; };
  let open = false;

  return function tour(where) {
    if (open || due(store.get("tour")) !== where) return;
    const steps = PARTS[where].filter(([key]) => seen(key));
    if (!steps.length) return;
    open = true;
    let at = 0, skipped = true;
    const ring = h("div", { className: "ring" });
    const title = h("h2", { id: "tourTitle" }), text = h("p", { id: "tourText" }), count = h("small");
    const skip = h("button", { type: "button", onclick: () => box.close() }, "Skip");
    const back = h("button", { type: "button", onclick: () => show(at - 1) }, "Back");
    const next = h("button", { type: "button", className: "primary", onclick: () => show(at + 1) });
    const card = h("div", { className: "card" }, title, text, h("div", { className: "moves" }, count, skip, back, next));
    const box = h("dialog", { id: "tour" }, ring, card);
    box.setAttribute("aria-labelledby", "tourTitle");
    box.setAttribute("aria-describedby", "tourText");

    function put() {
      const r = seen(steps[at][0]);
      if (!r) return;
      Object.assign(ring.style, { left: `${r.x - 4}px`, top: `${r.y - 4}px`, width: `${r.width + 8}px`, height: `${r.height + 8}px` });
      const p = place(r, card.getBoundingClientRect(), { width: innerWidth, height: innerHeight });
      Object.assign(card.style, { left: `${p.x}px`, top: `${p.y}px` });
    }
    function show(to) {
      if (to >= steps.length) { skipped = false; return box.close(); }
      at = Math.max(0, to);
      [, title.textContent, text.textContent] = steps[at];
      count.textContent = `${at + 1} of ${steps.length}`;
      back.hidden = !at;
      next.textContent = at === steps.length - 1 ? "Done" : "Next";
      put();
      next.focus();
    }
    box.addEventListener("keydown", e => {
      if (e.key === "ArrowRight") show(at + 1);
      else if (e.key === "ArrowLeft") show(at - 1);
      e.stopPropagation(); // Esc is Skip here, and must not close the player under it
    });
    const follow = setInterval(put, 250); // covers still load and the phone can be turned
    box.addEventListener("close", () => {
      clearInterval(follow);
      box.remove();
      open = false;
      store.set("tour", after(where, skipped));
    });
    document.body.append(box);
    box.showModal();
    show(0);
  };
}
