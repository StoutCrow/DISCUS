// Concerts and events (Disctop's diary, docs/diary.md): what and where, tickets and photos, and the songs played.
// Lines are in the shared format and stay on this phone. Its pictures have a database of their own, so that
// turning Offline songs off or signing out does not take them away.
import * as s from "./shelf.js";
import { lineStore } from "./store.js";
import { normalize } from "./mix.js";

export const EVENT_KINDS = [["concert", "Concert"], ["festival", "Festival"], ["show", "Show"], ["sport", "Sport"], ["other", "Other"]];
const FIELDS = ["kind", "title", "artist", "date", "endDate", "venue", "city", "seat", "price", "with", "rating", "notes"];
const DATE = /^\d{4}(-\d\d(-\d\d)?)?$/;
export const PICTURE = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\.jpg$/;

/** The events that show, newest first, those without a date last; each with its songs and pictures. */
export function events(lines) {
  const all = [...lines.values()];
  return all.filter(l => l.what === "event" && !l.removed && (l.title?.trim() || l.artist?.trim()))
    .map(e => ({
      ...e,
      name: e.title?.trim() || e.artist,
      songs: all.find(l => l.what === "songs" && l.event === e.event && !l.removed)?.songs || [],
      pictures: all.filter(l => l.what === "picture" && l.event === e.event && !l.removed && PICTURE.test(l.picture)).sort((a, b) => (a.addedAt || 0) - (b.addedAt || 0)),
    }))
    .sort((a, b) => !!b.date - !!a.date || (b.date || "").localeCompare(a.date || "") || (b.addedAt || 0) - (a.addedAt || 0));
}

/** A line of the diary written after `before`; a field not given is taken away. */
export function diaryLine(before, what, event, fields, now = Date.now()) {
  const line = { ...before, what, event };
  delete line.removed;
  for (const [field, value] of Object.entries(fields || {})) {
    if (value === "" || value == null) delete line[field];
    else line[field] = value;
  }
  if (!fields) line.removed = true;
  line.changedAt = Math.max(now, (before?.changedAt || 0) + 1);
  return line;
}

/* ---------- pictures ---------- */

function inStore(mode, run) {
  return new Promise((resolve, reject) => {
    const opening = indexedDB.open("discus-diary", 1);
    opening.onupgradeneeded = () => opening.result.createObjectStore("pictures");
    opening.onerror = () => reject(opening.error);
    opening.onsuccess = () => {
      const db = opening.result, tx = db.transaction("pictures", mode), request = run(tx.objectStore("pictures"));
      tx.oncomplete = () => { db.close(); resolve(request.result); };
      tx.onabort = tx.onerror = () => { db.close(); reject(tx.error); };
    };
  });
}
export const pictures = {
  get: name => inStore("readonly", p => p.get(name)),
  put: (name, blob) => inStore("readwrite", p => p.put(blob, name)),
  delete: name => inStore("readwrite", p => p.delete(name)),
};

/** A small upright copy without any metadata: at most 2048 px, JPEG. */
async function shrink(file) {
  const img = new Image(), url = URL.createObjectURL(file);
  try {
    img.src = url;
    await img.decode();
    const scale = Math.min(1, 2048 / Math.max(img.naturalWidth, img.naturalHeight));
    const canvas = document.createElement("canvas");
    canvas.width = Math.max(1, Math.round(img.naturalWidth * scale));
    canvas.height = Math.max(1, Math.round(img.naturalHeight * scale));
    const g = canvas.getContext("2d");
    g.fillStyle = "#fff";
    g.fillRect(0, 0, canvas.width, canvas.height);
    g.drawImage(img, 0, 0, canvas.width, canvas.height);
    const blob = await new Promise(done => canvas.toBlob(done, "image/jpeg", 0.85));
    if (!blob) throw new Error("no picture");
    return blob;
  } catch {
    throw new Error("That picture could not be read.");
  } finally {
    URL.revokeObjectURL(url);
  }
}

/* ---------- the pages ---------- */

export function diary(ui) {
  const { h, store, toast } = ui;
  const { device, winning, save } = lineStore(store);
  const field = (label, control) => h("label", { className: "field" }, h("span", {}, label), control);
  const today = () => { const d = new Date(), two = n => String(n).padStart(2, "0"); return `${d.getFullYear()}-${two(d.getMonth() + 1)}-${two(d.getDate())}`; };
  const kindName = k => EVENT_KINDS.find(([v]) => v === k)?.[1] || k || "";
  const key = l => s.KEY.diary(l);

  function attempt(change) {
    try { change(); return true; }
    catch (e) { toast(e.message); return false; }
  }

  async function list() {
    const all = events(winning("diary"));
    const row = e => h("a", { className: "row event", href: `#event/${encodeURIComponent(e.event)}` }, h("b", {}, e.name),
      h("small", {}, [e.date, kindName(e.kind), e.venue, e.city, e.rating ? `★ ${e.rating / 2}` : ""].filter(Boolean).join(" · ")));
    const coming = all.filter(e => e.date && e.date > today()).reverse(), past = all.filter(e => !coming.includes(e));
    return ["Concerts and events", [h("div", { className: "page" }, ...[
      h("a", { className: "quiet button", href: "#event/new" }, "Add an event…"),
      !all.length && h("p", { className: "muted" }, "Concerts, shows and games you went to, or are going to, with tickets, photos and the songs played."),
      coming.length && h("h2", {}, "Coming up"), ...coming.map(row),
      coming.length && past.length && h("h2", {}, "Been to"), ...past.map(row),
    ].filter(Boolean))]];
  }

  async function page(id) {
    const fresh = id === "new";
    const eventId = fresh ? crypto.randomUUID() : id;
    const found = () => events(winning("diary")).find(e => e.event === eventId);
    const was = fresh ? null : found();
    if (!fresh && !was) return ["Not here", [h("p", { className: "empty" }, "This event is no longer in your diary.")]];

    const input = (value, more) => h("input", { value: value || "", autocomplete: "off", maxLength: 200, oninput: () => check(), ...more });
    const known = EVENT_KINDS.some(([v]) => v === was?.kind) || !was?.kind ? EVENT_KINDS : [...EVENT_KINDS, [was.kind, was.kind]];
    const choose = (options, value) => h("select", { onchange: () => check() }, options.map(([v, text]) => h("option", { value: v, selected: v === value }, text)));
    const boxes = {
      kind: choose(known, was?.kind || "concert"),
      title: input(was?.title), artist: input(was?.artist),
      date: input(was?.date, { placeholder: "2026-05-17, or just 2026", maxLength: 10 }),
      endDate: input(was?.endDate, { placeholder: "For more than one day", maxLength: 10 }),
      venue: input(was?.venue), city: input(was?.city), seat: input(was?.seat), price: input(was?.price), with: input(was?.with),
      rating: choose([["0", "Not rated"], ...Array.from({ length: 10 }, (_, i) => [String(10 - i), s.stars(10 - i)])], String(was?.rating || 0)),
      notes: h("textarea", { value: was?.notes || "", rows: 4, maxLength: 5000 }),
    };
    const message = h("p", { className: "muted", role: "status" });
    const saveButton = h("button", { type: "submit", className: "primary" }, was ? "Save changes" : "Add");
    const read = name => name === "rating" ? +boxes.rating.value || "" : boxes[name].value.trim();
    function check() {
      const wrong = [read("date"), read("endDate")].some(d => d && !DATE.test(d)) ? "A date is 2026-05-17, 2026-05 or 2026." : "";
      saveButton.disabled = !!wrong || !(read("title") || read("artist"));
      message.textContent = wrong;
    }
    function put() {
      const before = winning("diary").get(key({ what: "event", event: eventId }));
      const fields = Object.fromEntries(FIELDS.map(f => [f, read(f)]));
      // only what was changed here, so what another device changed meanwhile stays
      if (before && was) for (const f of FIELDS) if ((fields[f] || "") === (was[f] || "")) delete fields[f];
      if (before && !Object.keys(fields).length) return history.back();
      if (!attempt(() => save("diary", [diaryLine(before, "event", eventId, { ...fields, addedAt: before?.addedAt || Date.now() })]))) return;
      if (fresh) location.replace(`#event/${eventId}`); // on to its songs and pictures
      else history.back();
    }
    const form = h("form", { className: "page", onsubmit: e => { e.preventDefault(); if (!saveButton.disabled) put(); } });
    form.append(
      field("Kind", boxes.kind), field("Name of the event or tour", boxes.title), field("Main artist", boxes.artist),
      field("Date", boxes.date), field("Last day", boxes.endDate), field("Venue", boxes.venue), field("City", boxes.city),
      field("Seat", boxes.seat), field("Price", boxes.price), field("Went with", boxes.with), field("My rating", boxes.rating),
      field("Notes", boxes.notes), message, saveButton,
      h("p", { className: "muted" }, "Kept on this phone. If your server shares shelves, your other devices get it too."));
    check();
    if (fresh) return ["Add an event", [form]];

    const remove = h("button", { type: "button", className: "quiet wide", onclick: async () => {
      if (!confirm(`Remove ${was.name} from your diary, with its tickets and photos?`)) return;
      const lines = winning("diary"), mine = found().pictures;
      const gone = [lines.get(key({ what: "event", event: eventId })), ...mine].map(l => diaryLine(l, l.what, eventId, null));
      if (!attempt(() => save("diary", gone))) return;
      for (const p of mine) await pictures.delete(p.picture).catch(() => {});
      history.back();
    } }, "Remove event");
    return [was.name, [form, h("div", { className: "page" }, songList(eventId, found), pictureList(eventId, found), remove)]];
  }

  /* --- the songs played --- */

  function songList(eventId, found) {
    const box = h("div"), results = h("div");
    const title = h("input", { placeholder: "Title", ariaLabel: "Song title", maxLength: 200 });
    const artist = h("input", { placeholder: "Artist, if not the main one", ariaLabel: "Song artist", maxLength: 200 });

    /** The whole list is one line. Songs not touched keep every field they came with. */
    function write(songs) {
      const before = winning("diary").get(s.KEY.diary({ what: "songs", event: eventId }));
      if (attempt(() => save("diary", [diaryLine(before, "songs", eventId, { songs })]))) draw();
    }

    async function play(song) {
      try {
        const byId = song.trackId && (await ui.api("getSong", { id: song.trackId }).catch(() => null))?.song;
        let hit = byId && byId.title.trim().toLowerCase() === song.title.trim().toLowerCase() ? byId : null;
        const by = song.artist || found().artist;
        if (!hit && by) {
          const hits = (await ui.api("search3", { query: song.title, songCount: 30, artistCount: 0, albumCount: 0 })).searchResult3?.song || [];
          const same = hits.filter(x => normalize(x.title) === normalize(song.title) && normalize(x.artist) === normalize(by));
          hit = same.find(x => normalize(x.album) === normalize(song.album)) || same[0];
        }
        if (hit) ui.playSongs([hit]);
        else toast("This song is not in your library.");
      } catch (e) { toast(e.message); }
    }

    function draw() {
      const songs = found()?.songs || [];
      const small = (text, label, run, off) => h("button", { type: "button", className: "quiet", ariaLabel: label, disabled: off, onclick: run }, text);
      box.replaceChildren(...songs.map((song, i) => h("div", { className: "played" },
        h("button", { type: "button", className: "row", onclick: () => play(song) },
          h("b", {}, `${i + 1}. ${song.title}`), h("small", {}, [song.artist, song.encore && "Encore"].filter(Boolean).join(" · "))),
        small("↑", `Move ${song.title} up`, () => write(songs.map((x, n) => (n === i - 1 ? song : n === i ? songs[i - 1] : x))), !i),
        small("Encore", `Encore: ${song.title}`, () => write(songs.map((x, n) => (n !== i ? x : x.encore ? (({ encore, ...rest }) => rest)(x) : { ...x, encore: true })))),
        small("✕", `Remove ${song.title}`, () => write(songs.filter((_, n) => n !== i))))));
    }

    async function search() {
      if (!title.value.trim()) return toast("Type a title to look for.");
      try {
        const hits = (await ui.api("search3", { query: title.value.trim(), songCount: 8, artistCount: 0, albumCount: 0 })).searchResult3?.song || [];
        results.replaceChildren(...(hits.length ? hits.map(x => h("button", { type: "button", className: "row", onclick: () => {
          write([...found().songs, { title: x.title, artist: x.artist, album: x.album, durationSec: x.duration || 0, trackId: x.id }]);
          title.value = "";
          results.replaceChildren();
        } }, h("b", {}, x.title), h("small", {}, [x.artist, x.album].filter(Boolean).join(" · ")))) : [h("p", { className: "muted" }, "Nothing in your library. Add it as typed.")]));
      } catch (e) { toast(e.message); }
    }

    const form = h("form", { onsubmit: e => {
      e.preventDefault();
      const song = { title: title.value.trim(), ...(artist.value.trim() && { artist: artist.value.trim() }) };
      if (!song.title) return;
      write([...found().songs, song]);
      title.value = artist.value = "";
      results.replaceChildren();
    } }, title, artist, h("div", { className: "line" },
      h("button", { type: "submit", className: "quiet" }, "Add as typed"),
      h("button", { type: "button", className: "quiet", onclick: search }, "Find in library")));
    draw();
    return h("section", {}, h("h2", {}, "Songs played"), box, form, results);
  }

  /* --- tickets and photos --- */

  function pictureList(eventId, found) {
    const box = h("div"), message = h("p", { className: "muted", role: "status" });
    const line = name => winning("diary").get(s.KEY.diary({ what: "picture", event: eventId, picture: name }));
    const change = (p, fields) => attempt(() => save("diary", [diaryLine(line(p.picture), "picture", eventId, fields)]));

    function draw() {
      box.replaceChildren(...(found()?.pictures || []).map(p => {
        const img = h("img", { alt: p.caption || p.role || "Picture" });
        const missing = h("p", { className: "muted" }, "This picture is not on this phone.");
        missing.hidden = true;
        pictures.get(p.picture).then(blob => {
          if (!blob) { missing.hidden = false; img.hidden = true; return; }
          img.src = URL.createObjectURL(blob);
          img.onload = () => URL.revokeObjectURL(img.src);
        }, () => { missing.hidden = false; });
        return h("figure", {}, img, missing,
          h("input", { value: p.caption || "", placeholder: "Caption", ariaLabel: "Caption", maxLength: 200, onchange: e => change(p, { caption: e.target.value.trim() }) }),
          h("div", { className: "line" }, h("span", { className: "muted" }, p.role === "ticket" ? "Ticket" : "Photo"),
            h("button", { type: "button", className: "quiet", onclick: async () => {
              if (!confirm("Remove this picture?") || !change(p, null)) return;
              await pictures.delete(p.picture).catch(() => {});
              draw();
            } }, "Remove")));
      }));
    }

    const adder = (role, label) => {
      const file = h("input", { type: "file", accept: "image/*", multiple: true, onchange: async () => {
        const chosen = [...file.files];
        file.value = "";
        message.textContent = "Adding…";
        try {
          for (const one of chosen) {
            const picture = `${crypto.randomUUID()}.jpg`;
            await pictures.put(picture, await shrink(one)).catch(e => { throw e?.name === "QuotaExceededError" ? new Error("The phone has no room left, so this was not saved.") : e; });
            save("diary", [diaryLine(undefined, "picture", eventId, { picture, role, from: device(), addedAt: Date.now() })]);
          }
          message.textContent = "";
        } catch (e) { message.textContent = e?.message || "That picture could not be saved."; }
        draw();
      } });
      return h("label", { className: "quiet button file" }, label, file);
    };
    draw();
    return h("section", {}, h("h2", {}, "Tickets and photos"), box, h("div", { className: "line" }, adder("ticket", "Add a ticket"), adder("photo", "Add photos")), message);
  }

  return { list, page };
}
