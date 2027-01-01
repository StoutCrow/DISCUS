// This phone's lines of every shared file, and other devices'. Used by the collection, the diary, the saved copy
// and the stats.
import * as s from "./shelf.js";

export function lineStore(store) {
  function device() {
    let id = store.get("device");
    if (!id) store.set("device", (id = crypto.randomUUID()));
    return id;
  }

  function own(kind) {
    const kept = localStorage.getItem("discus.lines." + kind);
    if (!kept) return [];
    try {
      const lines = JSON.parse(kept);
      if (Array.isArray(lines)) return lines;
    } catch {}
    throw new Error("Your saved collection could not be read, so it was left as it is.");
  }

  // The one way in for other devices' files: app.js fills it from shelves/server.mjs, where that is set up.
  const others = kind => (store.get("shared")?.[kind] || []).map(text => s.parseFile(kind, text)).filter(f => f && f.device !== device());

  const winning = kind => s.winners(kind, own(kind), others(kind), device());
  const current = kind => [...winning(kind).values()].filter(l => !l.removed);

  /** Throws when it was not kept, so nothing looks saved that is not. */
  function save(kind, lines) {
    if (!lines.length) return;
    try { localStorage.setItem("discus.lines." + kind, JSON.stringify(s.put(kind, own(kind), lines))); }
    catch (e) { throw e.name === "QuotaExceededError" ? new Error("The phone has no room left, so this was not saved.") : e; }
    globalThis.dispatchEvent?.(new Event("discus-saved")); // app.js sends it on, where the shelves are shared
  }

  return { device, own, others, winning, current, save };
}
