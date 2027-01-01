// The disc collection (Disctop's): records, CDs and tapes, movies and TV, and games, with ratings, statuses and
// play times. What is entered here is kept on this phone in the shared format; app.js sends it to the shelf service.
import { shelves, isBurnedMix, fmt } from "./lib.js";
import * as s from "./shelf.js";
import { lineStore } from "./store.js";
import { offerFile } from "./give.js";
import { scanBarcode } from "./scan.js";

const KINDS = [["record", "Records"], ["cd", "CDs"], ["tape", "Tapes"]];
const WORD = { record: "record", cd: "CD", tape: "tape" };
const KEPT = "Kept on this phone. If your server shares shelves, your other devices get it too.";
const SHELVES = [["music", "Music"], ["movie", "Movies & TV"], ["game", "Games"], ["book", "Books"]];
const MORE = [["boardgame", "Board games"], ["console", "Devices"], ["card", "Trading cards"]];
const SORTS = {
  music: [["name", "A to Z"], ["year", "Year"], ["genre", "Genre"]],
  movie: [["name", "A to Z"], ["year", "Year"], ["genre", "Format"], ["rating", "My rating"]],
  game: [["name", "A to Z"], ["year", "Year"], ["genre", "Machine"], ["rating", "My rating"], ["played", "Play time"]],
  book: [["name", "A to Z"], ["year", "Year"], ["genre", "Format"], ["rating", "My rating"]],
  boardgame: [["name", "A to Z"], ["year", "Year"], ["genre", "Kind"], ["rating", "My rating"]],
  console: [["name", "A to Z"], ["year", "Year"], ["genre", "Kind"]], // a device is not rated
  card: [["name", "A to Z"], ["year", "Year"], ["genre", "Game or sport"], ["rating", "My rating"]],
  item: [["name", "A to Z"], ["year", "Year"], ["rating", "My rating"]],
};
/** What differs between the shelves of things that are not discs of music. `formats` null: typed. */
const KIND = {
  movie: { formats: s.MOVIE_FORMATS, add: "Add a movie or show…", page: "Add movie or show", empty: "No movies or shows yet. Add each one you own on disc or tape.", words: ["movie", "movies"], shelf: "Movies & TV" },
  game: { formats: null, add: "Add a game…", page: "Add a game", empty: "No games yet. Add each one you own.", words: ["game", "games"], shelf: "Games" },
  book: { formats: s.BOOK_FORMATS, by: "Author", add: "Add a book…", page: "Add a book", empty: "No books yet. Add each one you own.", words: ["book", "books"], shelf: "Books" },
  boardgame: { formats: s.BOARD_FORMATS, by: "Made by", add: "Add a board game…", page: "Add a board game", empty: "No board games yet. Add each one you own.", words: ["board game", "board games"], shelf: "Board games" },
  console: { formats: [...s.CONSOLE_FORMATS, ...s.TECH_FORMATS], by: "Made by", add: "Add a device…", page: "Add a device", empty: "No devices yet. Add the consoles, phones, computers and players you own.", words: ["device", "devices"], shelf: "Devices" },
  card: { formats: null, add: "Add a card…", page: "Add a card", empty: "No cards yet. Add each one you own.", words: ["card", "cards"], shelf: "Trading cards" },
  item: { formats: null, add: "Add to this collection…", page: "Add to a collection", empty: "Nothing here yet. Add the first one, or it is not kept.", words: ["thing", "things"] },
};
KIND.tech = KIND.console;
const STATUSES = {
  movie: [["planned", "Want to watch"], ["started", "Watching"], ["finished", "Watched"], ["stopped", "Stopped"]],
  game: [["planned", "Want to play"], ["started", "Playing"], ["finished", "Finished"], ["stopped", "Stopped"]],
  book: [["planned", "Want to read"], ["started", "Reading"], ["finished", "Read"], ["stopped", "Stopped"]],
  boardgame: [["planned", "Want to play"], ["started", "Playing"], ["finished", "Played"], ["stopped", "Stopped"]],
};

/** `ui` gives what the app does: h, store, cover, count, segment, toast, allAlbums, showMenu, menuButton, the
 * song actions, and stale() for a shelf that has to be drawn again. */
export function collection(ui) {
  const { h, store, cover, count, segment, toast, showMenu, menuButton } = ui;

  /* ---------- this phone's lines, and other devices' ---------- */

  const { others, winning, current, save } = lineStore(store);

  function attempt(change) {
    try { change(); return true; }
    catch (e) { toast(e.message); return false; }
  }

  // a page that changed the shelf leaves it to be drawn again, whole, so that it comes back at the same place
  let changedElsewhere = false;
  const staleShelf = () => { changedElsewhere = true; ui.stale("#discs"); };
  /** A button that reads the barcode with the camera, where the browser lends one to a page. */
  const camera = (message, use) => navigator.mediaDevices?.getUserMedia && h("button", { type: "button", className: "quiet", onclick: async () => {
    let code;
    try { code = await scanBarcode(h); }
    catch { return void message.replaceChildren("The camera could not be opened. Allow it for this site, or type the number."); }
    if (code) await use(code);
  } }, "Scan with camera");

  const steam = () => s.steamGames(others("steam"));
  const today = () => { const d = new Date(), two = n => String(n).padStart(2, "0"); return `${d.getFullYear()}-${two(d.getMonth() + 1)}-${two(d.getDate())}`; };
  const lentTo = (belongings, thing) => { const l = belongings.get(s.belongKey({ ...thing, what: "loan" })); return l && !l.removed ? `Lent to ${l.who}` : ""; };
  const loanInfo = (belongings, thing) => {
    const l = belongings.get(s.belongKey({ ...thing, what: "loan" }));
    return l && !l.removed ? { who: l.who, due: l.due || "", overdue: !!(l.due && l.due < today()) } : null;
  };
  const lendHref = thing => `#lend/${encodeURIComponent(JSON.stringify(thing))}`;
  const moveBelongings = (from, to) => save("belongings", s.movedBelongings(winning("belongings"), from, to));
  const book = () => s.titleBook(current("titles"), steam(), [...winning("notes").values()]);

  const choices = () => {
    const kept = store.get("discs") || {};
    return { shelf: "music", kind: "record", sort: "name", spines: false, light: "warm", from: "", progress: "", format: "dvd", machine: "", ...kept, show: kept.show || (kept.mine ? "mine" : "all") };
  };

  const select = (label, options, value, onPick) => {
    const el = h("select", { ariaLabel: label, onchange: () => onPick(el.value) },
      options.map(([v, text]) => h("option", { value: v, selected: v === value }, text)));
    return el;
  };
  const empty = text => h("p", { className: "empty" }, text);

  /* ---------- the shelves ---------- */

  async function shelf() {
    const choice = choices();
    let marking = false, albums = null, problem = "", drawing = 0, atLeast = changedElsewhere ? Infinity : 0;
    changedElsewhere = false;
    const tools = h("div"), note = h("p", { className: "muted note" }), area = h("div"), add = h("a", { className: "quiet button" });
    const keep = () => store.set("discs", choice);
    const statsLink = h("a", { className: "quiet button", href: "#stats" }, "Collection stats");
    const kindOf = () => choice.shelf.split(":")[0];
    const collectionName = () => choice.shelf.slice(choice.shelf.indexOf(":") + 1);
    /** The person's own collections, named as the line changed last writes them. */
    function collections() {
      const names = new Map();
      for (const t of current("titles").filter(t => t.kind === "item").sort((a, b) => (a.changedAt || 0) - (b.changedAt || 0))) names.set(s.nameKey("item", "", t.format), t.format);
      const fresh = store.get("collection");
      if (fresh && !names.has(s.nameKey("item", "", fresh))) names.set(s.nameKey("item", "", fresh), fresh);
      return [...names.values()].sort((a, b) => a.localeCompare(b));
    }

    // a big collection goes up in pieces, so a tap answers at once on a phone
    function fill(todo, mine, from, size = 120) {
      if (mine !== drawing) return;
      for (const [plank, make] of todo.slice(from, from + size)) plank.append(make());
      if (from + size < todo.length) setTimeout(() => fill(todo, mine, from + size));
    }

    function planks(sections, make) {
      const todo = [];
      // as many at once as there were, so that the page does not shrink under the reader
      const size = Math.max(120, atLeast, area.querySelectorAll(".disc").length);
      if (choice.shelf !== "music" || albums || problem) atLeast = 0;
      area.replaceChildren(...sections.flatMap(section => {
        const plank = h("div", { className: "plank" });
        for (const item of section.items) todo.push([plank, () => make(item)]);
        return [section.heading && h("h2", {}, section.heading), plank].filter(Boolean);
      }));
      fill(todo, ++drawing, 0, size);
    }

    /* --- music --- */

    function music() {
      const owned = winning("discs"), wishes = winning("wishes"), belongings = winning("belongings");
      const mine = key => s.FORMATS.filter(f => owned.get(`${f}|${key}`) && !owned.get(`${f}|${key}`).removed);
      const wants = key => s.FORMATS.filter(f => s.wanted(wishes.get(`${f}|${key}`), owned.get(`${f}|${key}`)));
      const library = (albums || []).map(a => ({ key: s.albumKey(a.artist, a.name), name: a.name, artist: a.artist || "", year: a.year, genre: a.genre, album: a }));
      const have = new Set(library.map(i => i.key));
      // discs that are not in the library stand with the albums
      const missing = new Map();
      for (const d of [...(choice.show === "wish" ? wishes : owned).values()]) {
        const key = s.albumKey(d.artist, d.album);
        if (have.has(key) || missing.has(key) || !(choice.show === "wish" ? wants(key) : mine(key)).length) continue;
        missing.set(key, { key, name: d.album, artist: d.artist || "", year: d.year || 0 });
      }
      const all = [...library, ...missing.values()];
      const format = choice.kind;
      const show = marking ? "all" : choice.show; // marking needs them all
      const shown = all.filter(i => show === "wish" ? wants(i.key).includes(format)
        : show === "mine" || !i.album ? mine(i.key).includes(format) : true);

      const pulledToday = store.get("pulledToday") || {};
      const nowMs = Date.now();
      const PULLED_TTL = 24 * 60 * 60 * 1000;
      function disc(item) {
        const { album } = item;
        const art = h("img", { src: cover(album, choice.spines ? 80 : 300), alt: "", loading: "lazy", decoding: "async" });
        if (album) art.dataset.art = album.id;
        const have = mine(item.key), want = wants(item.key);
        const ownedRecord = have.includes(format) ? owned.get(`${format}|${item.key}`) : null;
        const burned = isBurnedMix({ ...item, ...ownedRecord, ...album });
        const pulledAt = (album?.id && pulledToday[album.id]) || pulledToday[item.key];
        const isPulledToday = typeof pulledAt === "number" && nowMs - pulledAt < PULLED_TTL;
        const loans = [...new Map(have.map(f => loanInfo(belongings, s.thingOfDisc({ format: f, artist: item.artist, album: item.name }))).filter(Boolean).map(l => [`${l.who}|${l.due}`, l])).values()];
        const out = loans.map(l => `Lent to ${l.who}${l.overdue ? " · Overdue" : ""}`);
        const lines = [
          have.length && `You own: ${have.map(f => WORD[f]).join(", ")}`,
          want.length && `Wanted: ${want.map(f => WORD[f]).join(", ")}`,
          !album && albums && "Not in library",
        ].filter(Boolean);
        const byline = choice.sort === "year" && item.year > 0 ? [item.year, item.artist].filter(Boolean).join(" · ") : item.artist;
        const hintText = [item.name, item.artist, item.year > 0 ? item.year : "", isPulledToday ? "Pulled today" : "", have.length ? `Owned (${have.map(f => WORD[f]).join(", ")})` : ""].filter(Boolean).join(" · ");
        const inside = [
          h("span", { className: "case" },
            format === "record" && !choice.spines && h("i"),
            art,
            burned && !choice.spines && h("span", { className: "cdr-sharpie-badge" }, item.name),
            choice.spines && h("em", {}, item.artist ? `${item.name} · ${item.artist}` : item.name)),
          !choice.spines && h("b", {}, item.name),
          !choice.spines && h("small", {}, byline),
          !choice.spines && isPulledToday && h("small", { className: "pulled-tag" }, "Pulled today"),
          !choice.spines && loans.map(l => h("span", { className: `lend-badge${l.overdue ? " overdue" : ""}` }, `Lent to ${l.who}${l.overdue ? " · Overdue" : ""}`)),
          !choice.spines && lines.map(line => h("small", { className: "yours" }, line)),
          h("span", { className: "disc-hint", ariaHidden: "true" }, hintText),
        ].flat();
        const el = album
          ? h("a", { href: `#album/${encodeURIComponent(album.id)}`, className: "disc" }, ...inside)
          : h("button", { className: "disc" }, ...inside);
        el.setAttribute("aria-label", [item.name, item.artist, item.year || "", isPulledToday ? "Pulled today" : "", ...out, ...lines].filter(Boolean).join(", "));
        el.classList.toggle("owned", have.includes(format));
        el.classList.toggle("cdr", burned);
        el.classList.toggle("pulled-today", isPulledToday);
        if (marking) el.setAttribute("aria-pressed", have.includes(format));
        el.menu = () => discMenu(item, have, want, el);
        el.addEventListener("click", e => {
          if (marking) {
            e.preventDefault();
            own_(item, format, !have.includes(format));
          } else if (choice.spines) {
            e.preventDefault();
            el.classList.add("pulled");
            inspectDisc(item, have, want, el);
          } else if (!album) el.menu();
        });
        return el;
      }

      area.className = `shelves ${format}${choice.spines ? " spines" : ""}${marking ? " marking" : ""}`;
      area.dataset.light = choice.light || "warm";
      if (shown.length) planks(shelves(shown.map(i => ({ ...i })), choice.sort).map(x => ({ heading: x.heading, items: x.albums })), disc);
      else {
        drawing++;
        area.replaceChildren(empty(!albums && !problem ? "Loading your albums…" : show === "wish" ? `No ${WORD[format]}s on your wish list. Hold an album, or use Add a disc.`
          : show === "mine" ? `Nothing marked on ${WORD[format]} yet. Turn on Mark owned and tap the albums you have.`
          : problem || "No albums on the server yet. Add music to it, or a disc of your own with Add a disc."));
      }
      const marked = all.filter(i => mine(i.key).includes(format)).length;
      note.textContent = marking ? `Tap an album you own on ${WORD[format]}, or to take the mark off. ${marked} marked. ${KEPT}`
        : !albums && !problem ? "Loading your albums…"
        : show === "wish" ? shown.length ? `${shown.length} on your wish list on ${WORD[format]}.` : ""
        : problem || `${count(library.length, "album")}${marked ? `, ${marked} you own on ${WORD[format]}` : ""}`;
    }

    const theDisc = (item, format) => ({ format, artist: item.artist, album: item.name, ...(item.year > 0 && { year: item.year }) });

    function own_(item, format, on) {
      const disc = theDisc(item, format), before = winning("discs").get(s.discKey(disc));
      if (attempt(() => save("discs", [s.changed(before, disc, { removed: !on })]))) redraw();
    }

    function want_(item, format, on) {
      const disc = theDisc(item, format), key = s.discKey(disc);
      const line = s.changed(winning("wishes").get(key), disc, { removed: !on, after: winning("discs").get(key)?.changedAt });
      if (attempt(() => save("wishes", [line]))) redraw();
    }

    function flyToPlayer(sourceEl, coverUrl, format) {
      if (window.matchMedia?.("(prefers-reduced-motion: reduce)")?.matches) return;
      const origin = sourceEl?.querySelector?.(".case img, .case, .modal-platter, img") || sourceEl;
      const from = origin?.getBoundingClientRect?.();
      if (!from || !from.width || !from.height) return;
      const mini = document.getElementById("mini");
      const miniCover = document.getElementById("miniCover");
      const bigCover = document.getElementById("bigCover");
      const playerStage = document.getElementById("stage");
      const pickTarget = () => {
        for (const [el, visible] of [[miniCover, mini && !mini.hidden], [playerStage, playerStage && !playerStage.hidden], [bigCover, bigCover && !bigCover.hidden]]) {
          if (!visible || !el) continue;
          const r = el.getBoundingClientRect();
          if (r.width > 0 && r.height > 0) return r;
        }
        return { left: window.innerWidth / 2 - 22, top: window.innerHeight - 76, width: 44, height: 44 };
      };
      const target = pickTarget();
      const dx = (target.left + target.width / 2) - (from.left + from.width / 2);
      const dy = (target.top + target.height / 2) - (from.top + from.height / 2);
      const scale = Math.max(0.24, Math.min(0.85, (target.width || 44) / from.width));
      const ghost = h("div", { className: `fly-disc ${format}` },
        h("img", { src: coverUrl, alt: "" }),
        h("span", { className: "fly-disc-ring", ariaHidden: "true" }));
      Object.assign(ghost.style, { left: `${from.left}px`, top: `${from.top}px`, width: `${from.width}px`, height: `${from.height}px` });
      sourceEl?.classList?.add("lifting");
      document.body.append(ghost);
      ghost.animate([
        { transform: "translate3d(0, 0, 0) scale(1) rotate(0deg)", opacity: 1 },
        { transform: "translate3d(0, -18px, 0) scale(1.08) rotate(-3deg)", opacity: 1, offset: 0.25 },
        { transform: `translate3d(${dx}px, ${dy}px, 0) scale(${scale}) rotate(8deg)`, opacity: 0 },
      ], { duration: 480, easing: "cubic-bezier(0.22, 1, 0.36, 1)", fill: "forwards" })
        .finished.finally(() => { ghost.remove(); sourceEl?.classList?.remove("lifting"); }).catch(() => {});
    }

    function inspectDisc(item, have, want, spineEl) {
      const { album } = item, format = choice.kind;
      const ownedRecord = have.includes(format) ? owned.get(`${format}|${item.key}`) : null;
      const burned = isBurnedMix({ ...item, ...ownedRecord, ...album });
      let modal = document.getElementById("discModal");
      if (!modal) {
        modal = h("dialog", { id: "discModal", className: "disc-modal" });
        modal.addEventListener("click", e => { if (e.target === modal) modal.close(); });
        document.body.append(modal);
      }
      modal.onclose = () => { if (spineEl) spineEl.classList.remove("pulled"); };

      let side = "front";
      let prevSide = null;
      let flipAnim = null;
      const isCassette = format === "tape" || format === "cassette";
      const isVinyl = format === "record";
      const discTabLabel = isVinyl ? "Vinyl" : isCassette ? "Cassette" : "Disc";
      const tabs = [["front", "Front"], ["inside", isVinyl ? "Sleeve" : "Inside"], ["back", "Back"], ["disc", discTabLabel], ["notes", "Liner notes"]];
      const tabBar = h("div", { className: "seg", role: "tablist" });
      const flipInner = h("div", { className: "flip-inner" });
      const stage = h("div", { className: "flip-stage" }, flipInner);
      stage.addEventListener("pointermove", e => {
        if (e.pointerType !== "mouse") return;
        const r = stage.getBoundingClientRect();
        if (!r.width || !r.height) return;
        const nx = (e.clientX - r.left) / r.width - 0.5;
        const ny = (e.clientY - r.top) / r.height - 0.5;
        stage.style.setProperty("--ry", `${(nx * 10).toFixed(2)}deg`);
        stage.style.setProperty("--rx", `${(-ny * 8).toFixed(2)}deg`);
      });
      stage.addEventListener("pointerleave", () => {
        stage.style.setProperty("--rx", "0deg");
        stage.style.setProperty("--ry", "0deg");
      });
      let loadedSongs = [];
      let songsLoaded = !album;
      const trackList = h("ol", { className: "modal-tracks" }, album ? h("li", { className: "muted" }, "Loading tracks…") : h("li", { className: "muted" }, "Not in streaming library."));
      if (album) {
        ui.albumSongs(album.id, songs => {
          loadedSongs = songs || [];
          songsLoaded = true;
          if (!loadedSongs.length) return trackList.replaceChildren(h("li", { className: "muted" }, "No tracks listed."));
          trackList.replaceChildren(...loadedSongs.map((song, i) =>
            h("li", {}, h("span", {}, `${i + 1}. ${song.title}`), h("time", {}, fmt(song.duration)))));
        });
      }

      const discFace = h("div", { className: `modal-disc-face ${burned ? "cdr" : isCassette ? "cassette" : format}` },
        isCassette
          ? h("div", { className: "modal-jcard" },
              h("div", { className: "jcard-label" },
                h("b", {}, item.name),
                h("small", {}, [item.artist, item.year > 0 ? item.year : ""].filter(Boolean).join(" · ")),
                h("small", { className: "muted" }, "SIDE A · C-60")),
              h("div", { className: "jcard-window" }, h("span"), h("span")))
          : h("div", { className: "modal-platter" },
              h("img", { src: cover(album, 300), alt: "" }),
              burned && h("span", { className: "cdr-sharpie-label" }, item.name),
              h("span", { className: "modal-spindle" })));

      const out = [...new Set(have.map(f => lentTo(belongings, s.thingOfDisc({ format: f, artist: item.artist, album: item.name }))).filter(Boolean))];
      const record = have.includes(format) && s.discKey(theDisc(item, format));
      const credits = s.creditsOfDisc(ownedRecord, album, item);
      let bookletPage = 0;

      function triggerDownload(filename, content, type) {
        const url = URL.createObjectURL(new Blob([content], { type }));
        const a = document.createElement("a");
        a.href = url;
        a.download = filename;
        document.body.append(a);
        a.click();
        a.remove();
        setTimeout(() => URL.revokeObjectURL(url), 4000);
      }

      async function exportPreservationManifest() {
        if (album && !songsLoaded) {
          await new Promise(resolve => ui.albumSongs(album.id, songs => {
            loadedSongs = songs || [];
            songsLoaded = true;
            resolve();
          }));
        }
        const manifest = s.buildPreservationManifest({ item, record: ownedRecord, album, songs: loadedSongs, format });
        const cue = s.buildCueSheet({ item, record: ownedRecord, album, songs: loadedSongs });
        const base = `${item.artist ? `${item.artist} - ` : ""}${item.name}`.replace(/[\\/:*?"<>|]+/g, "_").trim() || "disc";
        triggerDownload(`${base}.preservation.json`, `${JSON.stringify(manifest, null, 2)}\n`, "application/json");
        setTimeout(() => triggerDownload(`${base}.cue`, cue, "application/x-cue"), 150);
        toast("Exported preservation manifest (.json + .cue)");
      }

      function openCreditGraph(creditName) {
        const matches = s.discsMatchingCredit(creditName, current("discs"), albums || []);
        modal.replaceChildren(
          h("div", { className: "modal-head" },
            h("button", { type: "button", className: "quiet", onclick: () => renderMainModal() }, "← Back"),
            h("div", { className: "credit-graph-title" },
              h("b", {}, creditName),
              h("small", { className: "muted" }, `${matches.length} ${matches.length === 1 ? "release" : "releases"} in collection`)),
            h("button", { type: "button", className: "quiet", onclick: () => modal.close() }, "Done")),
          matches.length
            ? h("div", { className: "credit-graph-list" },
                matches.map(m => {
                  const nextItem = { key: m.key, name: m.name, artist: m.artist, year: m.year, genre: m.album?.genre, album: m.album };
                  const mHave = mine(m.key), mWant = wants(m.key);
                  return h("button", {
                    type: "button",
                    className: "credit-graph-row",
                    onclick: () => inspectDisc(nextItem, mHave, mWant, null),
                  },
                  m.album
                    ? h("img", { src: cover(m.album, 80), alt: "", className: "credit-graph-thumb" })
                    : h("span", { className: "credit-graph-thumb placeholder", ariaHidden: "true" }, "♪"),
                  h("span", { className: "credit-graph-meta" },
                    h("b", {}, m.name),
                    h("small", { className: "muted" }, [m.artist, m.year > 0 ? m.year : "", m.formats.map(f => WORD[f]).join(", ")].filter(Boolean).join(" · ")),
                    h("small", { className: "credit-graph-roles" }, m.roles.join(" · "))));
                }))
            : h("p", { className: "muted" }, "No matching releases found in collection."),
        );
      }

      const creditValue = (raw, clickable = true) => {
        if (!raw) return "—";
        if (!clickable) return raw;
        const names = s.parseCreditNames(raw);
        if (!names.length) return raw;
        return h("span", { className: "credit-links" },
          ...names.map(name => h("button", { type: "button", className: "credit-link", onclick: () => openCreditGraph(name) }, name)));
      };

      const creditRows = [
        ["Producer", credits.producer, true],
        ["Mastering", credits.mastering, true],
        ["Mixing", credits.mixing, true],
        ["Cover Artist", credits.coverArtist, true],
        ["Photographer", credits.photographer, true],
        ["Studio", credits.studio, true],
        ["Pressing Plant", credits.pressingPlant, true],
        ["Matrix / Runout", credits.matrix, false],
        ["Catalog #", credits.catalog, false],
      ];
      const backCreditRows = creditRows.filter(([, v]) => !!v);
      const notesLines = [
        item.artist && ["Artist", item.artist, false],
        item.year > 0 && ["Year", String(item.year), false],
        album?.genre && ["Genre", album.genre, false],
        have.length && ["Owned on", have.map(f => WORD[f]).join(", "), false],
        want.length && ["Wanted on", want.map(f => WORD[f]).join(", "), false],
        ...out.map(l => ["Status", l, false]),
        ownedRecord?.edition && ["Edition", ownedRecord.edition, false],
        ...backCreditRows,
        credits.bookletUrls.length && ["Booklet pages", `${credits.bookletUrls.length}`, false],
        ownedRecord?.notes && ["Notes", ownedRecord.notes, false],
      ].filter(Boolean);

      function buildCard(targetSide) {
        if (targetSide === "front") {
          return h("div", { className: `flip-card front ${burned ? "cdr" : isCassette ? "cassette" : format}` },
            h("div", { className: "front-case-wrap" },
              !isCassette && h("div", { className: `case-disc-peek ${burned ? "cdr" : format}`, ariaHidden: "true" },
                h("img", { src: cover(album, 300), alt: "" }),
                h("span", { className: "modal-spindle" })),
              h("img", { className: "front-cover", src: cover(album, 600), alt: item.name }),
              burned && h("span", { className: "cdr-sharpie-badge" }, item.name)));
        }
        if (targetSide === "inside") {
          const pages = credits.bookletUrls;
          if (bookletPage >= pages.length) bookletPage = Math.max(0, pages.length - 1);
          const imgError = h("p", { className: "muted booklet-error", hidden: true }, "Could not load booklet image.");
          const viewer = pages.length ? h("div", { className: "booklet-viewer" },
            h("div", { className: "booklet-frame" },
              h("img", {
                src: pages[bookletPage],
                alt: `Booklet page ${bookletPage + 1} of ${pages.length}`,
                loading: "eager",
                onerror: e => { e.target.hidden = true; imgError.hidden = false; },
              }),
              imgError),
            h("div", { className: "booklet-nav" },
              h("button", {
                type: "button",
                className: "quiet",
                disabled: bookletPage <= 0,
                onclick: () => { bookletPage = Math.max(0, bookletPage - 1); flipInner.replaceChildren(buildCard("inside")); },
              }, "‹ Prev"),
              h("span", { className: "booklet-pager muted" }, `Page ${bookletPage + 1} of ${pages.length}`),
              h("button", {
                type: "button",
                className: "quiet",
                disabled: bookletPage >= pages.length - 1,
                onclick: () => { bookletPage = Math.min(pages.length - 1, bookletPage + 1); flipInner.replaceChildren(buildCard("inside")); },
              }, "Next ›"))) : null;

          return h("div", { className: `flip-card inside${isVinyl ? " record-sleeve" : ""}` },
            h("div", { className: "booklet-head" },
              h("b", {}, item.name),
              h("small", { className: "muted" }, [item.artist, item.year > 0 ? item.year : "", ownedRecord?.edition].filter(Boolean).join(" · "))),
            viewer,
            h("dl", { className: "liner-dl credits-dl" },
              creditRows.flatMap(([k, v, clickable]) => [h("dt", {}, k), h("dd", {}, creditValue(v, clickable))])),
            ownedRecord?.notes && h("p", { className: "booklet-notes" }, ownedRecord.notes),
            h("div", { className: "tools" },
              record && h("button", { type: "button", className: "quiet", onclick: () => { modal.close(); location.hash = `#disc/${encodeURIComponent(record)}`; } }, "Edit credits…"),
              h("button", { type: "button", className: "quiet", onclick: () => exportPreservationManifest() }, "Export preservation manifest")));
        }
        if (targetSide === "back") {
          return h("div", { className: "flip-card back" },
            h("div", { className: "back-meta" }, h("b", {}, item.name), h("small", { className: "muted" }, [item.artist, item.year > 0 ? item.year : "", album?.genre].filter(Boolean).join(" · "))),
            trackList,
            backCreditRows.length > 0 && h("dl", { className: "liner-dl back-credits" },
              backCreditRows.flatMap(([k, v, clickable]) => [h("dt", {}, k), h("dd", {}, creditValue(v, clickable))])));
        }
        if (targetSide === "disc") {
          return h("div", { className: "flip-card disc-side" }, discFace);
        }
        return h("div", { className: "flip-card notes" },
          notesLines.length
            ? h("dl", { className: "liner-dl" }, notesLines.flatMap(([k, v, clickable]) => [h("dt", {}, k), h("dd", {}, creditValue(v, clickable))]))
            : h("p", { className: "muted" }, "No liner notes recorded yet."),
          h("div", { className: "tools" },
            record && h("button", { type: "button", className: "quiet", onclick: () => { modal.close(); location.hash = `#disc/${encodeURIComponent(record)}`; } }, "Edit disc details…"),
            record && h("button", { type: "button", className: "quiet", onclick: () => { modal.close(); location.hash = lendHref(s.thingOfDisc(theDisc(item, format))); } }, "Lending & price…"),
            h("button", { type: "button", className: "quiet", onclick: () => exportPreservationManifest() }, "Export preservation manifest")));
      }

      function renderSide() {
        tabBar.replaceChildren(...tabs.map(([id, label]) => {
          const btn = h("button", { type: "button", role: "tab", onclick: () => { if (side !== id) { side = id; renderSide(); } } }, label);
          btn.setAttribute("aria-selected", id === side);
          btn.setAttribute("aria-pressed", id === side);
          return btn;
        }));
        stage.dataset.side = side;
        if (prevSide === null || window.matchMedia?.("(prefers-reduced-motion: reduce)")?.matches) {
          flipAnim?.cancel();
          flipInner.replaceChildren(buildCard(side));
        } else {
          const oldIdx = tabs.findIndex(([id]) => id === prevSide);
          const newIdx = tabs.findIndex(([id]) => id === side);
          const dir = newIdx > oldIdx ? 1 : -1;
          const targetSide = side;
          const isPageTurn = targetSide === "notes" || prevSide === "notes" || targetSide === "inside" || prevSide === "inside";
          flipAnim?.cancel();
          const out = flipInner.animate(
            isPageTurn
              ? [
                  { transformOrigin: dir > 0 ? "left center" : "right center", transform: "rotateY(0deg) scale(1)", opacity: 1 },
                  { transformOrigin: dir > 0 ? "left center" : "right center", transform: `rotateY(${-dir * 72}deg) scale(0.97)`, opacity: 0.2 },
                ]
              : [{ transform: "rotateY(0deg) scale(1)" }, { transform: `rotateY(${dir * 90}deg) scale(0.96)` }],
            { duration: isPageTurn ? 190 : 150, easing: "cubic-bezier(0.4, 0, 1, 1)", fill: "forwards" },
          );
          flipAnim = out;
          out.finished.then(() => {
            if (flipAnim !== out) return;
            flipInner.replaceChildren(buildCard(targetSide));
            const inc = flipInner.animate(
              isPageTurn
                ? [
                    { transformOrigin: dir > 0 ? "left center" : "right center", transform: `rotateY(${dir * 64}deg) scale(0.97)`, opacity: 0.25 },
                    { transformOrigin: dir > 0 ? "left center" : "right center", transform: "rotateY(0deg) scale(1)", opacity: 1 },
                  ]
                : [{ transform: `rotateY(${-dir * 90}deg) scale(0.96)` }, { transform: "rotateY(0deg) scale(1)" }],
              { duration: isPageTurn ? 280 : 240, easing: "cubic-bezier(0.22, 1, 0.36, 1)", fill: "forwards" },
            );
            flipAnim = inc;
            return inc.finished;
          }).catch(() => {});
        }
        prevSide = side;
      }

      function renderMainModal() {
        prevSide = null;
        renderSide();
        modal.replaceChildren(
          h("div", { className: "modal-head" },
            h("div", {}, h("b", {}, item.name), h("small", { className: "muted" }, item.artist || "")),
            h("button", { className: "quiet", onclick: () => modal.close() }, "Done")),
          tabBar,
          stage,
          h("div", { className: "actions" },
            album && h("button", { className: "primary", onclick: () => {
              const origin = stage.querySelector(".flip-card img, .modal-platter") || spineEl || stage;
              flyToPlayer(origin, cover(album, 300), format);
              modal.close();
              ui.albumSongs(album.id, list => ui.playOnMachine(list, format));
            } }, "Play"),
            album && h("button", { className: "quiet", onclick: () => { modal.close(); location.hash = `#album/${encodeURIComponent(album.id)}`; } }, "Open album"),
            !have.includes(format) && h("button", { className: "quiet", onclick: () => { own_(item, format, true); modal.close(); } }, `Mark owned (${WORD[format]})`),
          ),
        );
      }

      renderMainModal();
      modal.showModal();
    }

    function discMenu(item, have, want, el) {
      const { album } = item, format = choice.kind;
      const songs = (then, adding) => ui.albumSongs(album.id, then, adding);
      const tick = (on, text, run) => {
        const button = menuButton(text, run);
        button.setAttribute("aria-pressed", on);
        button.append(h("span", { ariaHidden: "true" }, on ? "✓" : ""));
        return button;
      };
      const record = have.includes(format) && s.discKey(theDisc(item, format));
      showMenu(item.name, [
        menuButton("Inspect disc & liner notes…", () => inspectDisc(item, have, want, el)),
        album && menuButton("Play", () => {
          flyToPlayer(el, cover(album, 300), format);
          songs(list => ui.playOnMachine(list, format));
        }),
        album && menuButton("Shuffle", () => songs(list => ui.playSongs(list, 0, true))),
        album && menuButton("Add to queue", () => songs(list => ui.enqueue(list, false), true)),
        album && menuButton("Start a mix", () => songs(list => ui.startMix(list, item.name, true))),
        ...s.FORMATS.map(f => tick(have.includes(f), `I own the ${WORD[f]}`, () => own_(item, f, !have.includes(f)))),
        !have.includes(format) && tick(want.includes(format), `I want it on ${WORD[format]}`, () => want_(item, format, !want.includes(format))),
        record && menuButton("Correct or remove…", () => (location.hash = `#disc/${encodeURIComponent(record)}`)),
        record && menuButton("Lending and price…", () => (location.hash = lendHref(s.thingOfDisc(theDisc(item, format))))),
      ]);
    }

    function inspectTitle(item, kind) {
      let modal = document.getElementById("discModal");
      if (!modal) {
        modal = h("dialog", { id: "discModal", className: "disc-modal" });
        modal.addEventListener("click", e => { if (e.target === modal) modal.close(); });
        document.body.append(modal);
      }
      const fmtRaw = String(item.format || "").toLowerCase();
      const isCart = kind === "game" && /(switch|n64|snes|nes|game boy|gba|ds|3ds|vita|mega drive|cart)/i.test(fmtRaw);
      const isVhs = kind === "movie" && fmtRaw === "vhs";
      const isHardware = s.isDeviceKind(kind);
      const mediaTabLabel = isHardware ? "Hardware" : isCart ? "Cartridge" : isVhs ? "Cassette" : kind === "movie" || kind === "game" ? "Disc" : "Edition";
      const tabs = [["front", "Front"], ["inside", "Inside"], ["back", "Back"], ["media", mediaTabLabel], ["notes", "Notes"]];
      let side = "front", flipAnim = null, photoPage = 0;
      const tabBar = h("div", { className: "seg", role: "tablist" });
      const flipInner = h("div", { className: "flip-inner" });
      const stage = h("div", { className: "flip-stage" }, flipInner);
      const photos = s.parseBookletUrls([s.coverUrl(item.cover), ...(item.bookletUrls || [])]);
      const pState = STATUSES[kind] ? s.progressState(item.work?.status) : "";
      const far = s.farText(item.work?.far);
      const specs = [
        ["Kind", KIND[kind]?.shelf || kind],
        ["Format", item.format || "—"],
        item.year > 0 && ["Year", String(item.year)],
        (item.director || item.by) && [kind === "movie" ? "Director" : KIND[kind]?.by || "By", item.director || item.by],
        item.cast && ["Cast", item.cast],
        item.series && ["Series", `${item.series}${item.issue ? ` #${item.issue}` : ""}`],
        item.pages > 0 && ["Pages", String(item.pages)],
        item.barcode && ["Barcode / ISBN", item.barcode],
        item.count > 1 && ["Count", String(item.count)],
        item.paired && ["Paired with", item.paired],
        item.battery && ["Battery", item.battery],
        item.warranty && ["Warranty", item.warranty],
        item.rating > 0 && ["Rating", s.stars(item.rating)],
        pState && ["Status", pState],
        far && ["Progress", far],
        item.minutes > 0 && ["Play time", s.playText(item.minutes)],
        item.loan && ["Status", `Lent to ${item.loan.who}${item.loan.due ? ` (due ${item.loan.due})` : ""}`],
        item.notes && ["Notes", item.notes],
      ].filter(Boolean);

      function buildCard(targetSide) {
        if (targetSide === "front") {
          const hasPhoto = !!photos[0];
          return h("div", { className: `flip-card front title-front ${kind}` },
            hasPhoto
              ? h("div", { className: "front-case-wrap" },
                  h("img", { className: "front-cover", src: photos[0], alt: item.name }))
              : h("div", { className: `title-case-art ${kind}` },
                  h("span", { className: "title-case-format" }, item.format || KIND[kind]?.shelf || kind),
                  h("b", { className: "title-case-name" }, item.name),
                  (item.director || item.by || item.year > 0) && h("small", { className: "muted" }, [item.director || item.by, item.year > 0 ? item.year : ""].filter(Boolean).join(" · "))));
        }
        if (targetSide === "inside") {
          if (photoPage >= photos.length) photoPage = Math.max(0, photos.length - 1);
          const imgError = h("p", { className: "muted booklet-error", hidden: true }, "Could not load photo.");
          const viewer = photos.length ? h("div", { className: "booklet-viewer" },
            h("div", { className: "booklet-frame" },
              h("img", {
                src: photos[photoPage],
                alt: `${item.name} photo ${photoPage + 1} of ${photos.length}`,
                loading: "eager",
                onerror: e => { e.target.hidden = true; imgError.hidden = false; },
              }),
              imgError),
            photos.length > 1 && h("div", { className: "booklet-nav" },
              h("button", { type: "button", className: "quiet", disabled: photoPage <= 0, onclick: () => { photoPage = Math.max(0, photoPage - 1); flipInner.replaceChildren(buildCard("inside")); } }, "‹ Prev"),
              h("span", { className: "booklet-pager muted" }, `Page ${photoPage + 1} of ${photos.length}`),
              h("button", { type: "button", className: "quiet", disabled: photoPage >= photos.length - 1, onclick: () => { photoPage = Math.min(photos.length - 1, photoPage + 1); flipInner.replaceChildren(buildCard("inside")); } }, "Next ›"))) : null;
          return h("div", { className: "flip-card inside" },
            h("div", { className: "booklet-head" },
              h("b", {}, item.name),
              h("small", { className: "muted" }, [item.format, item.year > 0 ? item.year : ""].filter(Boolean).join(" · "))),
            viewer || h("p", { className: "muted" }, "No photos added yet. Add a photo URL in Edit details."),
            item.notes && h("p", { className: "booklet-notes" }, item.notes),
            h("div", { className: "tools" },
              h("button", { type: "button", className: "quiet", onclick: () => { modal.close(); location.hash = `#title/${encodeURIComponent(item.id)}`; } }, "Edit details & photos…")));
        }
        if (targetSide === "back") {
          return h("div", { className: "flip-card back" },
            h("div", { className: "back-meta" }, h("b", {}, item.name), h("small", { className: "muted" }, [item.format, item.year > 0 ? item.year : ""].filter(Boolean).join(" · "))),
            h("dl", { className: "liner-dl" }, specs.flatMap(([k, v]) => [h("dt", {}, k), h("dd", {}, v)])));
        }
        if (targetSide === "media") {
          const face = isVhs
            ? h("div", { className: "modal-jcard" },
                h("div", { className: "jcard-label" }, h("b", {}, item.name), h("small", {}, [item.format, item.year > 0 ? item.year : ""].filter(Boolean).join(" · "))),
                h("div", { className: "jcard-window" }, h("span"), h("span")))
            : isCart || isHardware
              ? h("div", { className: `modal-hardware-card ${isCart ? "cartridge" : "hardware"}` },
                  photos[0] && h("img", { src: photos[0], alt: item.name, className: "hardware-thumb" }),
                  h("span", { className: "hardware-badge" }, item.format || mediaTabLabel),
                  h("b", {}, item.name),
                  (item.paired || item.battery || item.warranty) && h("small", { className: "muted" }, [item.paired && `Paired: ${item.paired}`, item.battery && `Battery: ${item.battery}`, item.warranty && `Warranty: ${item.warranty}`].filter(Boolean).join(" · ")))
              : h("div", { className: "modal-disc-face cd" },
                  h("div", { className: "modal-platter" },
                    photos[0] && h("img", { src: photos[0], alt: "" }),
                    h("span", { className: "modal-spindle" })));
          return h("div", { className: "flip-card disc-side" }, face);
        }
        return h("div", { className: "flip-card notes" },
          h("dl", { className: "liner-dl" }, specs.flatMap(([k, v]) => [h("dt", {}, k), h("dd", {}, v)])),
          h("div", { className: "tools" },
            h("button", { type: "button", className: "quiet", onclick: () => { modal.close(); location.hash = `#title/${encodeURIComponent(item.id)}`; } }, "Edit details…"),
            !item.steam && h("button", { type: "button", className: "quiet", onclick: () => { modal.close(); location.hash = lendHref(s.thingOfTitle(item.line)); } }, "Lending & price…")));
      }

      function renderSide() {
        tabBar.replaceChildren(...tabs.map(([id, label]) => {
          const btn = h("button", { type: "button", role: "tab", onclick: () => { if (side !== id) { side = id; renderSide(); } } }, label);
          btn.setAttribute("aria-selected", id === side);
          btn.setAttribute("aria-pressed", id === side);
          return btn;
        }));
        stage.dataset.side = side;
        flipAnim?.cancel();
        flipInner.replaceChildren(buildCard(side));
      }

      renderSide();
      modal.replaceChildren(
        h("div", { className: "modal-head" },
          h("div", {}, h("b", {}, item.name), h("small", { className: "muted" }, [item.format, item.year > 0 ? item.year : ""].filter(Boolean).join(" · "))),
          h("button", { type: "button", className: "quiet", onclick: () => modal.close() }, "Done")),
        tabBar,
        stage,
        h("div", { className: "actions" },
          h("button", { type: "button", className: "primary", onclick: () => { modal.close(); location.hash = `#title/${encodeURIComponent(item.id)}`; } }, "Edit details"),
          item.steam && h("a", { className: "quiet button", href: `https://store.steampowered.com/app/${encodeURIComponent(item.steam.appId)}/`, target: "_blank", rel: "noreferrer" }, "Open in Steam"),
        ),
      );
      modal.showModal();
    }

    /* --- movies and games --- */

    function titles() {
      const kind = kindOf(), shelfBook = book(), about = KIND[kind], belongings = winning("belongings");
      const owned = current("titles").filter(t => (kind === "console" ? s.isDeviceKind(t.kind) : t.kind === kind) && (kind !== "item" || s.nameKey(kind, "", t.format) === s.nameKey(kind, "", collectionName())));
      const isBook = kind === "book";
      const onSteam = kind === "game" ? steam() : [];
      const shows = kind === "movie" ? owned.filter(t => t.tv).length : 0;
      const comics = isBook ? owned.filter(t => t.comic).length : 0, audio = isBook ? owned.filter(t => t.format === "audiobook").length : 0;
      const filters = isBook ? comics || audio ? [["", "All"], ["books", "Books"], ["comics", "Comics"], ["audio", "Audiobooks"]] : null
        : onSteam.length || shows ? kind === "movie" ? [["", "All"], ["disc", "Movies"], ["steam", "TV shows"]] : [["", "All"], ["disc", "On disc"], ["steam", "Steam"]] : null;
      const from = filters && filters.some(([v]) => v === choice.from) ? choice.from : "";
      const hasProgress = ["movie", "game", "book"].includes(kind);
      const progressFilter = hasProgress ? (choice.progress || "") : "";
      const items = [
        ...owned.map(t => ({ ...t, line: t, id: s.titleKey(t), name: t.title, year: t.year || 0, second: !!(shows && t.tv),
          format: about.formats?.find(([word]) => word === t.format)?.[1] || t.format,
          by: t.by, director: t.director, cast: t.cast, series: t.series, issue: t.issue,
          paired: t.paired, battery: t.battery, warranty: t.warranty,
          count: t.count, comic: !!t.comic, audio: t.format === "audiobook",
          work: shelfBook.of(t.kind, t.title, t.year, t.format),
          loan: loanInfo(belongings, s.thingOfTitle(t)),
          lent: lentTo(belongings, s.thingOfTitle(t)) })),
        ...onSteam.map(g => ({ id: `steam:${g.appId}`, name: g.title, year: 0, second: true, steam: true, format: "Steam", work: shelfBook.of("game", g.title) })),
      ].map(i => ({ ...i, rating: i.work.rating, minutes: i.work.minutes }));
      const shown = items.filter(i => {
        if (from && !(from === "comics" ? i.comic : from === "audio" ? i.audio : from === "books" ? !i.comic && !i.audio : i.second === (from === "steam"))) return false;
        if (progressFilter && s.progressState(i.work.status) !== progressFilter) return false;
        return true;
      });

      function tcase(item) {
        const far = s.farText(item.work.far);
        const seriesLine = item.series ? `${item.series}${item.issue ? ` #${item.issue}` : ""}` : item.issue ? `#${item.issue}` : "";
        const creditsLine = item.director || item.by || "";
        const deviceLine = [item.paired && `Paired: ${item.paired}`, item.battery && `Battery: ${item.battery}`, item.warranty && `Warranty: ${item.warranty}`].filter(Boolean).join(" · ");
        const playtimeLine = kind === "game" && item.work.times.length > 1
          ? item.work.times.map(t => `${t.source} ${t.minutes >= 60 ? `${Math.floor(t.minutes / 60)}h` : `${t.minutes}m`}`).join(" · ")
          : item.minutes >= 60 ? `${Math.floor(item.minutes / 60).toLocaleString()} h` : item.minutes ? `${item.minutes} min` : "";
        const byline = [seriesLine, creditsLine, item.year || "", item.count > 1 ? `×${item.count}` : "", item.rating ? `★ ${item.rating / 2}` : "", far, playtimeLine, deviceLine].filter(Boolean).join(" · ");
        const progFact = item.work.far;
        const pct = progFact?.unit === "percent" ? Math.min(100, progFact.value || 0)
          : progFact && progFact.what !== "listened" && progFact.unit !== "episode" && progFact.of > 0 ? Math.min(100, Math.round((progFact.value / progFact.of) * 100)) : 0;
        const pState = STATUSES[kind] ? s.progressState(item.work.status) : "";
        const pClass = pState ? `status-${pState.toLowerCase().replace(/\s+/g, "-")}` : "";
        const el = h("a", {
          href: `#title/${encodeURIComponent(item.id)}`,
          className: "disc title-case",
          onclick: e => { e.preventDefault(); inspectTitle(item, kind); },
        },
          h("span", { className: "case" }, h("span", { className: "format" }, item.format), h("span", { className: "name" }, item.name),
            item.cover && h("img", { className: "case-cover", src: s.coverUrl(item.cover), alt: "", loading: "lazy", onerror: e => e.target.remove() })),
          h("b", {}, item.name),
          byline && h("small", {}, byline),
          pct > 0 && h("span", { className: "progress-bar", ariaHidden: "true" }, h("span", { style: `width:${pct}%` })),
          (pState || item.loan) && h("span", { className: "badge-row" },
            pState && h("span", { className: `status-pill ${pClass}` }, pState),
            item.loan && h("span", { className: `lend-badge${item.loan.overdue ? " overdue" : ""}` }, `Lent to ${item.loan.who}${item.loan.overdue ? " · Overdue" : ""}`)));
        el.setAttribute("aria-label", [item.name, item.lent, creditsLine, item.cast, item.year || "", item.format, item.rating ? `${item.rating / 2} of 5 stars` : "", far,
          pState, item.minutes ? `${s.playText(item.minutes)} played` : "", deviceLine].filter(Boolean).join(", "));
        return el;
      }

      area.className = `shelves ${kind}`;
      if (shown.length) planks(s.titleShelves(shown, choice.sort), tcase);
      else {
        drawing++;
        area.replaceChildren(empty(about.empty));
      }
      const one = (n, words = about.words) => `${n} ${words[n === 1 ? 0 : 1]}`;
      const total = !shows ? one(owned.length) : shows === owned.length ? one(shows, ["show", "shows"]) : `${one(owned.length - shows)}, ${one(shows, ["show", "shows"])}`;
      // a game owned twice was still played once
      const minutes = [...new Map(items.map(i => [i.work.key, i.minutes])).values()].reduce((a, b) => a + b, 0);
      const played = minutes ? `${s.playText(minutes)} played in all.` : "";
      note.textContent = onSteam.length ? `${total} on disc or cartridge, ${onSteam.length} on Steam. ${played}` : owned.length ? played ? `${total}. ${played}` : total : "";
      return filters;
    }

    /* --- the page --- */

    function toolsFor(filters) {
      const sort = select("Sort", SORTS[kindOf()], choice.sort, v => { choice.sort = v; redraw(); });
      if (choice.shelf !== "music") {
        const hasProgress = ["movie", "game", "book"].includes(kindOf());
        const progressPills = hasProgress && h("div", { className: "filter-pills", role: "group", ariaLabel: "Progress" },
          [["", "All"], ["Not started", "Not started"], ["In progress", "In progress"], ["Finished", "Finished"]].map(([v, label]) => {
            const btn = h("button", { type: "button", className: "filter-pill", onclick: () => { choice.progress = v; redraw(); } }, label);
            btn.setAttribute("aria-pressed", String((choice.progress || "") === v));
            return btn;
          }));
        return [
          filters && segment("Show", filters, choice.from, v => { choice.from = v; redraw(); }),
          progressPills,
          h("div", { className: "tools shelf-tools" }, sort,
            kindOf() === "item" && h("button", { className: "quiet", onclick: rename }, "Rename collection…")),
        ];
      }
      const toggle = (label, on, run) => {
        const button = h("button", { className: "quiet", onclick: run }, label);
        button.setAttribute("aria-pressed", on);
        return button;
      };
      return [
        segment("Disc kind", KINDS, choice.kind, v => { choice.kind = v; redraw(); }),
        h("div", { className: "tools shelf-tools" }, sort,
          select("Show", [["all", "All"], ["mine", "Only mine"], ["wish", "Wish list"]], choice.show, v => { choice.show = v; redraw(); }),
          select("Lighting", [["warm", "Warm"], ["studio", "Studio"], ["darkroom", "Darkroom"]], choice.light || "warm", v => { choice.light = v; redraw(); }),
          toggle("Spines", choice.spines, () => { choice.spines = !choice.spines; redraw(); }),
          toggle("Mark owned", marking, () => { marking = !marking; redraw(); })),
      ];
    }

    function pick(value) {
      choice.shelf = value;
      choice.from = "";
      choice.progress = "";
      marking = false;
      load();
    }

    function newCollection() {
      const name = prompt("Name of the collection, such as Stamps")?.trim().slice(0, 60);
      if (!name) return;
      const same = collections().find(n => s.nameKey("item", "", n) === s.nameKey("item", "", name));
      if (!same) store.set("collection", name);
      pick(`item:${same || name}`);
    }

    function rename() {
      const from = collectionName(), to = prompt("New name of the collection", from)?.trim().slice(0, 60);
      if (!to || to === from) return;
      const lines = s.renamed(winning("titles"), winning("notes"), from, to);
      const things = current("titles").filter(t => t.kind === "item" && s.nameKey("item", "", t.format) === s.nameKey("item", "", from));
      if (!attempt(() => {
        save("titles", lines.titles);
        save("notes", lines.notes);
        for (const t of things) moveBelongings(s.thingOfTitle(t), s.thingOfTitle({ ...t, format: to }));
      })) return;
      if (store.get("collection") === from) store.set("collection", to);
      pick(`item:${to}`);
    }

    const shelfChoice = h("div", { className: "seg shelf-pick", role: "group", ariaLabel: "Shelf" });
    let rowShape = "";
    function drawShelves() {
      const more = [...MORE, ...collections().map(n => [`item:${n}`, n])];
      // rebuilt only when different, so the control that was used keeps the focus
      const shape = JSON.stringify([choice.shelf, more]);
      if (shape === rowShape) return;
      rowShape = shape;
      const button = (value, text, run, on = value === choice.shelf) => {
        const el = h("button", { onclick: run }, text);
        el.setAttribute("aria-pressed", on);
        return el;
      };
      const chosen = more.find(([v]) => v === choice.shelf)?.[1];
      shelfChoice.replaceChildren(
        ...SHELVES.map(([v, text]) => button(v, text, () => pick(v))),
        button("", chosen || "More", () => showMenu("More shelves", [...more.map(([v, text]) => menuButton(text, () => pick(v))), menuButton("New collection…", newCollection)]), !!chosen));
      // only the row is scrolled: scrollIntoView would take the whole page back up to it
      requestAnimationFrame(() => {
        const on = shelfChoice.querySelector('[aria-pressed="true"]');
        if (on) shelfChoice.scrollLeft += on.getBoundingClientRect().left - shelfChoice.getBoundingClientRect().left - (shelfChoice.clientWidth - on.offsetWidth) / 2;
      });
    }

    let toolsShape = "";
    function redraw() {
      // a collection that has been emptied is not there to go back to
      if (kindOf() === "item" && !collections().some(n => n === collectionName())) choice.shelf = "music";
      if (!SORTS[kindOf()].some(([v]) => v === choice.sort)) choice.sort = "name";
      keep();
      drawShelves();
      statsLink.hidden = !["movie", "game", "book"].includes(choice.shelf);
      add.textContent = choice.shelf === "music" ? "Add a disc…" : KIND[kindOf()].add;
      add.setAttribute("href", choice.shelf === "music" ? "#disc/new" : `#title/${encodeURIComponent(`new-${choice.shelf}`)}`);
      try {
        const filters = choice.shelf === "music" ? (music(), null) : titles();
        // only rebuilt when different, so the control that was used keeps the focus
        const shape = JSON.stringify([choice, marking, filters]);
        if (shape !== toolsShape) tools.replaceChildren(...toolsFor(filters).filter(Boolean));
        toolsShape = shape;
      } catch (e) {
        drawing++;
        area.replaceChildren(empty(e.message));
      }
    }

    // Albums are asked for only when the Music shelf is looked at: movies and games do not wait for them.
    let asked = null;
    function load() {
      redraw();
      if (choice.shelf !== "music" || albums || problem) return;
      return (asked ||= ui.allAlbums().then(found => {
        albums = found;
        // marks of the version before; the old key stays for a way back
        attempt(() => save("discs", s.adopted(store.get("owned") || {}, albums, winning("discs"))));
      }, e => { problem = `Could not load your albums: ${e.message}`; }).then(redraw));
    }

    // a server that is slow to answer does not keep the page away
    await Promise.race([load(), new Promise(done => setTimeout(done, 1500))]);
    const loans = h("a", { className: "quiet button", href: "#loans" }, "Lent and value");
    // one row when there is nothing else to put beside it
    return [shelfChoice, tools, h("div", { className: "count" }, note, statsLink.hidden && loans, add), !statsLink.hidden && h("p", { className: "tools" }, loans, statsLink), area].filter(Boolean);
  }

  /* ---------- the page of one movie, show or game ---------- */

  async function title(id) {
    const fresh = id.startsWith("new-");
    const game = id.startsWith("steam:") ? steam().find(g => `steam:${g.appId}` === id) : null;
    let was = !fresh && !game ? current("titles").find(t => s.titleKey(t) === id) : null;
    if (!fresh && !game && !was) return ["Not here", [empty("This is no longer on your shelf.")]];
    const kind = fresh ? id.slice(4).split(":")[0] : game ? "game" : was.kind;
    const movie = kind === "movie", gaming = kind === "game", isBook = kind === "book", isDevice = s.isDeviceKind(kind), about = KIND[kind], choice = choices();
    const extra = !movie && !gaming; // the newer shelves: a count, and no machine
    let work = was ? book().of(kind, was.title, was.year, was.format) : game ? book().of("game", game.title) : null;

    const field = (label, control) => h("label", { className: "field" }, h("span", {}, label), control);
    const input = (props = {}) => h("input", { autocomplete: "off", oninput: () => check(), ...props });
    let tv = was ? !!was.tv : movie && choice.from === "steam";
    const name = input({ value: was?.title || "", maxLength: 200 });
    const year = input({ value: was?.year || "", maxLength: 4, inputMode: "numeric" });
    const formats = [...(about.formats || [])];
    const typedIn = kind === "item" && fresh ? id.slice(id.indexOf(":") + 1) : "";
    let format = was?.format || typedIn || (movie ? choice.format : gaming ? choice.machine : about.formats ? formats[0][0] : "");
    if (about.formats && !formats.some(([word]) => word === format)) formats.push([format, format]); // from a newer version, kept
    const machine = input({ value: about.formats ? "" : format, maxLength: 60 });
    if (kind === "card") machine.setAttribute("list", "cards");
    const by = input({ value: was?.by || "", maxLength: 200 });
    const director = input({ value: was?.director || "", maxLength: 200 });
    const cast = input({ value: was?.cast || "", maxLength: 300, placeholder: "Comma-separated names" });
    const seasonInput = input({ inputMode: "numeric", maxLength: 4, placeholder: "1" });
    const episodeInput = input({ inputMode: "numeric", maxLength: 4, placeholder: "1" });
    const episodePreview = h("span", { className: "muted" });
    const tvProgressRow = h("div", { className: "field" }, h("span", {}, "Episode progress"), h("div", { className: "line" },
      h("label", { className: "field" }, h("span", {}, "Season"), seasonInput),
      h("label", { className: "field" }, h("span", {}, "Episode"), episodeInput),
      episodePreview));
    const series = input({ value: was?.series || "", maxLength: 200 });
    const issue = input({ value: was?.issue || "", maxLength: 20, placeholder: "e.g. 4" });
    const paired = input({ value: was?.paired || "", maxLength: 200, placeholder: "e.g. PS5, TV HDMI 2" });
    const battery = input({ value: was?.battery || "", maxLength: 200, placeholder: "e.g. Good, replaced 2025" });
    const warranty = input({ value: was?.warranty || "", maxLength: 200, placeholder: "e.g. Until 2027-05" });
    let found = was?.cover; // Open Library's number, when there is one
    const coverInput = input({ value: typeof found === "string" ? found : "", maxLength: 500, placeholder: "https://… (photo or cover URL)" });
    const bookletInput = h("textarea", { rows: 2, value: (was?.bookletUrls || []).join("\n"), placeholder: "https://… (additional photos / manual pages, one per line)" });
    const counted = input({ value: was?.count || "", maxLength: 5, inputMode: "numeric", placeholder: "1" });
    const isbn = input({ value: was?.barcode || "", maxLength: 20, inputMode: "numeric" });
    const pages = input({ value: was?.pages || "", maxLength: 5, inputMode: "numeric" });
    const comic = h("input", { type: "checkbox", checked: !!was?.comic, onchange: () => check() });
    const at = input({ inputMode: "numeric", maxLength: 6 }), last = input({ inputMode: "numeric", maxLength: 6 });
    let unit = "page";
    const unitPick = select("Counted in", [["page", "Page"], ["percent", "Percent"]], unit, v => { unit = v; last.parentElement.hidden = v === "percent"; check(); });
    const machines = select("Choose a machine", [["", "Choose…"], ...s.MACHINES.map(m => [m, m])], "", v => { if (v) machine.value = v; machines.value = ""; check(); });

    const rating = select("My rating", [], "", () => check());
    const status = select("Status", [], "", () => { day.value = ""; showDay(); syncQuickPills(); check(); });
    const quickPills = h("div", { className: "filter-pills", role: "group", ariaLabel: "Quick status" });
    const QUICK_MAP = [["Not started", "planned"], ["In progress", "started"], ["Finished", "finished"]];
    function syncQuickPills() {
      const state = s.progressState(status.value);
      for (const btn of quickPills.children) btn.setAttribute("aria-pressed", String(btn.dataset.label === state));
    }
    quickPills.append(...QUICK_MAP.map(([label, raw]) => {
      const btn = h("button", { type: "button", className: "filter-pill", onclick: () => {
        status.value = raw;
        if (raw === "finished" && !day.value) day.value = today();
        else if (raw === "planned") day.value = "";
        showDay();
        syncQuickPills();
        check();
      } }, label);
      btn.dataset.label = label;
      return btn;
    }));
    const day = input({ type: "date" });
    const dayLabel = h("span");
    const dayRow = h("div", { className: "field" }, dayLabel, h("div", { className: "line" }, day,
      h("button", { type: "button", className: "quiet", onclick: () => { day.value = today(); check(); } }, "Today")));
    const times = h("div"), total = h("p", {}), breakdown = h("div", { className: "playtime-breakdown" }), bookBar = h("div", { className: "progress-bar form-progress" }, h("span")), message = h("p", { className: "muted", role: "status" });
    let rows = [];
    const saveButton = h("button", { type: "submit", className: "primary" }, was || game ? "Save changes" : "Add");

    const showDay = () => {
      dayRow.hidden = !status.value;
      dayLabel.textContent = { planned: "Since", started: "Started on", finished: movie ? "Watched on" : "Finished on" }[status.value] || "Stopped on";
    };

    function showNotes() {
      const halves = Array.from({ length: 10 }, (_, i) => 10 - i);
      rating.replaceChildren(h("option", { value: "0" }, "Not rated"), ...halves.map(n => h("option", { value: String(n) }, s.stars(n))));
      rating.value = String(work?.rating || 0);
      const known = STATUSES[kind] || [];
      const other = work?.status && !known.some(([word]) => word === work.status) ? [[work.status, work.status]] : [];
      status.replaceChildren(...[["", "None"], ...known, ...other].map(([value, text]) => h("option", { value }, text)));
      status.value = work?.status || "";
      day.value = work?.date || "";
      showDay();
      syncQuickPills();
      const read = work?.facts.find(f => f.what === "progress");
      if (movie) {
        seasonInput.value = read?.unit === "episode" ? (read.of || "") : "";
        episodeInput.value = read?.unit === "episode" ? (read.value || "") : "";
        tvProgressRow.hidden = !tv;
      }
      unit = read?.unit === "percent" ? "percent" : "page";
      unitPick.value = unit;
      at.value = read?.value || "";
      last.value = read?.of || was?.pages || "";
      rows = [];
      times.replaceChildren();
      for (const t of work?.times || []) {
        if (t.read) times.append(h("p", {}, `${t.source}: ${s.playText(t.minutes)}, read from your account`));
        else addTime(t);
      }
    }

    const readSteam = () => work?.times.some(t => t.read);
    const isSteam = text => text.trim().toLowerCase() === "steam";

    function addTime(was) {
      // the machine of the game itself, unless that one is there already
      let place = was?.source ?? (game ? "" : machine.value.trim());
      if (!was && rows.some(r => r.place.value.trim().toLowerCase() === place.toLowerCase())) place = "";
      const row = {
        was,
        place: input({ value: place, maxLength: 60, ariaLabel: "Where you played it", placeholder: "Where, such as Switch" }),
        hours: input({ value: was ? Math.floor(was.minutes / 60) : "", inputMode: "numeric", maxLength: 7, ariaLabel: "Hours", placeholder: "0" }),
        minutes: input({ value: was ? was.minutes % 60 : "", inputMode: "numeric", maxLength: 2, ariaLabel: "Minutes", placeholder: "0" }),
        steam: readSteam() ? h("input", { type: "checkbox", checked: !!was?.includes.some(isSteam), onchange: () => check() }) : null,
      };
      const el = h("fieldset", { className: "time" }, row.place,
        h("div", { className: "line" }, row.hours, h("span", {}, "h"), row.minutes, h("span", {}, "min"),
          h("button", { type: "button", className: "quiet", onclick: () => { rows = rows.filter(r => r !== row); el.remove(); check(); } }, "Remove")),
        row.steam && h("label", { className: "check" }, row.steam, h("span", {}, "Includes my Steam time")));
      rows.push(row);
      times.append(el);
      return row;
    }

    /* a book's details from Open Library, only when asked: nothing but the ISBN or the title is sent */
    const matches = h("div", { className: "field", ariaLive: "polite" });
    const lookUp = h("button", { type: "button", className: "quiet", onclick: async () => {
      const code = barcodeNow(), title = name.value.trim();
      if (!code && !title) return matches.replaceChildren(h("p", {}, "Type a title or an ISBN first."));
      lookUp.disabled = true;
      matches.replaceChildren(h("p", { className: "muted" }, "Looking…"));
      try {
        const res = await fetch(s.bookSearchUrl(code, title), { signal: AbortSignal.timeout(15000) });
        if (!res.ok) throw new Error();
        const books = s.bookResults(await res.json());
        matches.replaceChildren(...(books.length ? books.map(book => h("button", { type: "button", className: "quiet", onclick: () => {
          name.value = book.title;
          by.value = book.by;
          year.value = book.year || "";
          if (book.pages) pages.value = last.value = book.pages;
          coverInput.value = "";
          found = book.cover;
          matches.replaceChildren(h("p", { className: "muted" }, "Filled in. Check it, then save."));
          check();
        } }, [book.title, book.by, book.year].filter(Boolean).join(" · "))) : [h("p", {}, "Open Library does not have it. Type it in.")]),
          h("a", { href: "https://openlibrary.org", target: "_blank", rel: "noreferrer" }, "From Open Library"));
      } catch {
        matches.replaceChildren(h("p", {}, "Open Library did not answer. Try again, or type it in."));
      }
      lookUp.disabled = false;
    } }, "Look up");

    const number = (box, most) => {
      const text = box.value.trim();
      if (!text) return 0;
      return /^\d+$/.test(text) && +text <= most ? +text : null;
    };
    const timeOf = row => {
      const hours = number(row.hours, 1_000_000), minutes = number(row.minutes, 59);
      return hours == null || minutes == null ? null : hours * 60 + minutes;
    };
    const includesOf = row => {
      const before = row.was?.includes || [];
      return !row.steam || row.steam.checked === before.some(isSteam) ? before
        : row.steam.checked ? [...before, "Steam"] : before.filter(n => !isSteam(n));
    };
    const typed = () => rows.filter(r => r.place.value.trim() && timeOf(r) > 0)
      .map(r => ({ source: r.place.value.trim(), minutes: timeOf(r), includes: includesOf(r), was: r.was }));
    const placeKey = text => s.factOf({ what: "time", source: text });

    const yearNow = () => { const n = +year.value.trim(); return /^\d{4}$/.test(year.value.trim()) && n > 1800 && n < 3000 ? n : undefined; };
    const whole = box => (/^[1-9]\d*$/.test(box.value.trim()) ? +box.value.trim() : undefined);
    /** An ISBN of 10 digits as its 13, without the price code some scanners add. */
    function barcodeNow() {
      let code = isbn.value.replace(/[^0-9Xx]/g, "");
      if (code.length === 10) {
        const start = "978" + code.slice(0, 9);
        code = start + ((10 - [...start].reduce((sum, d, i) => sum + +d * (i % 2 ? 3 : 1), 0) % 10) % 10);
      }
      if (code.length === 18 && /^97[89]/.test(code)) code = code.slice(0, 13);
      return code.replace(/\D/g, "") || undefined;
    }

    function itemNow() {
      const at = about.formats ? format : machine.value.trim();
      if (!name.value.trim() || !at || (year.value.trim() && !yearNow())) return null;
      const same = was && was.title === name.value.trim() && was.year === yearNow();
      return { kind: isDevice ? s.deviceKind(at) : kind, format: at, title: name.value.trim(), year: yearNow(), barcode: isBook ? barcodeNow() : was?.barcode,
        wikidata: same ? was.wikidata : undefined, tv: movie && tv ? true : undefined,
        by: about.by ? by.value.trim() || undefined : was?.by,
        director: movie ? director.value.trim() || undefined : was?.director,
        cast: movie ? cast.value.trim() || undefined : was?.cast,
        comic: isBook && comic.checked ? true : undefined,
        pages: isBook ? whole(pages) : undefined,
        series: isBook ? series.value.trim() || undefined : was?.series,
        issue: isBook ? issue.value.trim() || undefined : was?.issue,
        paired: isDevice ? paired.value.trim() || undefined : was?.paired,
        battery: isDevice ? battery.value.trim() || undefined : was?.battery,
        warranty: isDevice ? warranty.value.trim() || undefined : was?.warranty,
        cover: coverInput.value.trim() || (typeof found === "number" ? found : undefined),
        bookletUrls: s.parseBookletUrls(bookletInput.value),
        count: extra && whole(counted) > 1 ? whole(counted) : undefined };
    }

    function problem() {
      if (year.value.trim() && !yearNow()) return "The year is four digits, or empty.";
      for (const [box, word] of [[counted, "How many"], [pages, "Pages"], [seasonInput, "Season"], [episodeInput, "Episode"]]) if (box.value.trim() && !whole(box)) return `${word} is a whole number from 1, or empty.`;
      if (at.value.trim() && !whole(at)) return "Where you are is a whole number from 1, or empty.";
      if (at.value.trim() && unit === "percent" && whole(at) > 100) return "A percent is 100 at most.";
      if (rows.some(r => timeOf(r) == null)) return "Hours and minutes are whole numbers, with 59 minutes at most.";
      if (rows.some(r => timeOf(r) > 0 && !r.place.value.trim())) return "Type where you played it, such as Switch or PC.";
      if (readSteam() && rows.some(r => timeOf(r) > 0 && isSteam(r.place.value))) return "Your Steam time is read from Steam already. Give this one another name.";
      const places = typed().map(t => placeKey(t.source));
      return new Set(places).size < places.length ? "The same place is there twice. Put its time together in one." : "";
    }

    function check() {
      const wrong = problem(), item = game ? null : itemNow();
      saveButton.disabled = !!wrong || (!game && !item);
      const already = item && s.titleKey(item) !== (was && s.titleKey(was)) && current("titles").some(t => s.titleKey(t) === s.titleKey(item));
      message.textContent = wrong || (already ? was ? "You already have this one. Saving keeps one." : "You already have this one." : "");
      const all = [...(work?.times.filter(t => t.read) || []), ...typed()];
      const sum = s.totalMinutes(all);
      total.textContent = all.length ? `${s.playText(sum)} in all` : "No play time yet.";
      if (gaming) {
        breakdown.replaceChildren(...(all.length ? all.map(t => {
          const pct = sum > 0 ? Math.round((t.minutes / sum) * 100) : 0;
          return h("div", { className: "breakdown-row" },
            h("span", {}, `${t.source}: ${s.playText(t.minutes)} (${pct}%)`),
            h("span", { className: "progress-bar" }, h("span", { style: `width:${pct}%` })));
        }) : []));
      }
      if (movie) {
        tvProgressRow.hidden = !tv;
        episodePreview.textContent = s.formatEpisode(whole(seasonInput), whole(episodeInput));
      }
      if (isBook) {
        const val = whole(at) || 0, tot = unit === "percent" ? 100 : (whole(last) || whole(pages) || 0);
        const pct = tot > 0 ? Math.min(100, Math.round((val / tot) * 100)) : 0;
        bookBar.hidden = !pct;
        bookBar.firstChild.style.width = `${pct}%`;
      }
    }

    /** Only what was changed on this page, so what another device changed meanwhile stays. */
    function changedNotes() {
      const facts = [], stars = +rating.value;
      if (!isDevice && stars !== (work?.rating || 0)) facts.push(stars ? { what: "rating", value: stars } : { what: "rating", removed: true });
      let state = status.value, date = state ? day.value : "";
      if (movie && tv) {
        const read = work?.facts.find(f => f.what === "progress");
        const ep = whole(episodeInput), se = whole(seasonInput);
        const moved = (ep || se) && (ep !== read?.value || se !== read?.of || read?.unit !== "episode");
        if (moved) {
          facts.push({ what: "progress", value: ep || 0, of: se, unit: "episode" });
          if (!state || state === "planned") { state = "started"; date = today(); }
        } else if (!ep && !se && read?.unit === "episode") facts.push({ what: "progress", removed: true });
      }
      if (isBook) {
        const read = work?.facts.find(f => f.what === "progress");
        const value = whole(at), of = unit === "percent" ? undefined : whole(last);
        const moved = value && (value !== read?.value || of !== read?.of || (unit === "percent") !== (read?.unit === "percent"));
        if (moved) {
          facts.push({ what: "progress", value, of, unit: unit === "percent" ? "percent" : undefined });
          // reading a book starts it
          if (!state || state === "planned") { state = "started"; date = today(); }
        } else if (!at.value.trim() && read) facts.push({ what: "progress", removed: true });
      }
      if (state !== (work?.status || "") || date !== (work?.date || "")) {
        facts.push(state ? { what: "status", value: state, date } : { what: "status", removed: true });
      }
      const kept = typed();
      for (const gone of work?.times.filter(t => !t.read && !kept.some(k => placeKey(k.source) === placeKey(t.source))) || []) {
        facts.push({ what: "time", source: gone.source, removed: true });
      }
      for (const { was, ...t } of kept) {
        if (!was || was.source !== t.source || was.minutes !== t.minutes || was.includes.join("\n") !== t.includes.join("\n")) facts.push({ what: "time", ...t });
      }
      return facts;
    }

    function store_() {
      const facts = changedNotes();
      if (game) return save("notes", s.factLines(book().of("game", game.title), facts));
      const item = itemNow(), titlesNow = winning("titles");
      // only the rating or time was changed: a newer title line would undo what another device did meanwhile
      const untouched = was && ["cover", "bookletUrls", "kind", "format", "title", "year", "tv", "by", "director", "cast", "comic", "pages", "series", "issue", "paired", "battery", "warranty", "count", "barcode"].every(k => String(was[k] || "") === String(item[k] || ""));
      if (!untouched) {
        const lines = [];
        if (was && s.titleKey(was) !== s.titleKey(item)) lines.push(s.changed(titlesNow.get(s.titleKey(was)), was, { removed: true }));
        lines.push(s.changed(titlesNow.get(s.titleKey(item)), was ? { ...was, ...item } : item, { exact: !!was }));
        save("titles", lines);
      }
      let shelfBook = book();
      let now = shelfBook.of(item.kind, item.title, item.year, item.format);
      if (work && work.key !== now.key) {
        save("notes", s.movedFacts(work, now, shelfBook));
        shelfBook = book();
        now = shelfBook.of(item.kind, item.title, item.year, item.format);
      }
      if (was) moveBelongings(s.thingOfTitle(was), s.thingOfTitle(item));
      save("notes", s.factLines(now, facts));
    }

    const form = h("form", { className: "page", onsubmit: e => {
      e.preventDefault();
      const item = game ? null : itemNow();
      if (problem() || (!game && !item) || !attempt(store_)) return;
      staleShelf();
      if (item && (movie || gaming)) store.set("discs", { ...choices(), [movie ? "format" : "machine"]: item.format });
      if (item && kind === "item") store.set("discs", { ...choices(), shelf: `item:${item.format}` });
      if (was || game) return history.back();
      name.value = year.value = by.value = director.value = cast.value = seasonInput.value = episodeInput.value = series.value = issue.value = paired.value = battery.value = warranty.value = counted.value = isbn.value = pages.value = coverInput.value = "";
      found = undefined;
      matches.replaceChildren();
      comic.checked = false;
      work = null;
      showNotes();
      check();
      message.textContent = `Added ${item.title}. It is on your ${about.shelf || item.format} shelf.`;
    } });
    form.append(...[
      !game && movie && segment("Kind", [["movie", "Movie"], ["tv", "TV show"]], tv ? "tv" : "movie", v => { tv = v === "tv"; check(); }),
      !game && (about.formats ? field("Format", select("Format", formats, format, v => { format = v; check(); }))
        : gaming ? field("Machine it is for", h("div", { className: "line" }, machine, machines))
        : field(kind === "card" ? "Game or sport" : "Collection", machine)),
      kind === "card" && h("datalist", { id: "cards" }, s.CARDS.map(value => h("option", { value }))),
      !game && field("Title", name),
      !game && about.by && field(about.by, by),
      movie && field("Director", director),
      movie && field("Cast", cast),
      movie && tvProgressRow,
      !game && field(isBook ? "Year the work first came out" : "Year it came out", year),
      isBook && field("Series", series),
      isBook && field("Vol. / Issue #", issue),
      isBook && field("ISBN, if you like", isbn),
      isBook && camera(matches, code => {
        isbn.value = code;
        check();
        lookUp.click();
      }),
      isBook && lookUp,
      isBook && matches,
      isBook && field("Pages", pages),
      isBook && h("label", { className: "check" }, comic, h("span", {}, "Comic, graphic novel or manga")),
      isDevice && field("Paired / Connected to", paired),
      isDevice && field("Battery notes", battery),
      isDevice && field("Warranty notes", warranty),
      !game && field("Photo / cover URL", coverInput),
      !game && field("Additional photo / manual URLs", bookletInput),
      !game && extra && field("How many", counted),
      !isDevice && field("My rating", rating),
      STATUSES[kind] && h("div", { className: "field" }, h("span", {}, "Quick status"), quickPills),
      STATUSES[kind] && field("Status", status),
      STATUSES[kind] && dayRow,
      isBook && h("h2", {}, "How far you are"),
      isBook && work?.far?.what === "listened" && h("p", {}, `Listened: ${s.farText(work.far)}`),
      isBook && h("div", { className: "line" }, unitPick, h("label", { className: "field" }, h("span", {}, "Now at"), at), h("label", { className: "field" }, h("span", {}, "Last page"), last)),
      isBook && bookBar,
      kind === "game" && h("h2", {}, "Play time"),
      kind === "game" && times,
      kind === "game" && total,
      kind === "game" && breakdown,
      kind === "game" && h("button", { type: "button", className: "quiet", onclick: () => { const row = addTime(); check(); (row.place.value ? row.hours : row.place).focus(); } }, "Add a play time"),
      message,
      saveButton,
      game && h("a", { className: "quiet button", href: `https://store.steampowered.com/app/${encodeURIComponent(game.appId)}/`, target: "_blank", rel: "noreferrer" }, "Open in the Steam store"),
      h("p", { className: "muted" }, KEPT),
      was && h("a", { className: "quiet button", href: lendHref(s.thingOfTitle(was)) }, "Lending and price…"),
      was && h("button", { type: "button", className: "quiet", onclick: () => {
        if (!confirm(`Remove ${was.title} from your shelf?`)) return;
        if (!attempt(() => save("titles", [s.changed(winning("titles").get(s.titleKey(was)), was, { removed: true })]))) return;
        staleShelf();
        history.back();
      } }, "Remove"),
    ].filter(Boolean));
    showNotes();
    if (isBook) last.parentElement.hidden = unit === "percent";
    check();
    return [game?.title || was?.title || about.page, [form]];
  }

  /* ---------- adding or correcting a disc ---------- */

  async function disc(id) {
    const was = id === "new" ? null : current("discs").find(d => s.discKey(d) === id);
    if (id !== "new" && !was) return ["Not here", [empty("This disc is no longer in your collection.")]];
    let format = was?.format || choices().kind;
    const field = (label, control) => h("label", { className: "field" }, h("span", {}, label), control);
    const input = (value, maxLength, more) => h("input", { value: value || "", maxLength, autocomplete: "off", oninput: () => check(), ...more });
    const artist = input(was?.artist, 200), album = input(was?.album, 200);
    const year = input(was?.year, 4, { inputMode: "numeric" }), barcode = input(was?.barcode, 20, { inputMode: "numeric" });
    const edition = input(was?.edition, 80);
    const producer = input(was?.producer, 120), mastering = input(was?.mastering, 120), mixing = input(was?.mixing, 120);
    const coverArtist = input(was?.coverArtist || was?.artwork, 120), photographer = input(was?.photographer, 120);
    const studio = input(was?.studio, 120), pressingPlant = input(was?.pressingPlant, 120);
    const matrix = input(was?.matrix, 160), catalog = input(was?.catalog, 60);
    const bookletUrls = h("textarea", { rows: 3, value: (was?.bookletUrls || []).join("\n"), placeholder: "https://… (one URL per line)", oninput: () => check() });
    const message = h("p", { className: "muted", role: "status" });
    const add = h("button", { type: "submit", className: "primary" }, was ? "Save changes" : "Add to my discs");
    const wish = !was && h("button", { type: "button", className: "quiet", onclick: () => put("wishes") }, "Add to wish list");

    function itemNow() {
      const y = year.value.trim();
      if (!album.value.trim() || (y && !/^\d{4}$/.test(y))) return null;
      const urls = s.parseBookletUrls(bookletUrls.value);
      return {
        format, artist: artist.value.trim(), album: album.value.trim(),
        ...(y && { year: +y }),
        ...(barcode.value.trim() && { barcode: barcode.value.trim() }),
        ...(edition.value.trim() && { edition: edition.value.trim() }),
        ...(producer.value.trim() && { producer: producer.value.trim() }),
        ...(mastering.value.trim() && { mastering: mastering.value.trim() }),
        ...(mixing.value.trim() && { mixing: mixing.value.trim() }),
        ...(coverArtist.value.trim() && { coverArtist: coverArtist.value.trim() }),
        ...(photographer.value.trim() && { photographer: photographer.value.trim() }),
        ...(studio.value.trim() && { studio: studio.value.trim() }),
        ...(pressingPlant.value.trim() && { pressingPlant: pressingPlant.value.trim() }),
        ...(matrix.value.trim() && { matrix: matrix.value.trim() }),
        ...(catalog.value.trim() && { catalog: catalog.value.trim() }),
        ...(urls.length && { bookletUrls: urls }),
      };
    }

    function check() {
      const item = itemNow();
      add.disabled = !item;
      if (wish) wish.disabled = !item;
      const already = item && s.discKey(item) !== (was && s.discKey(was)) && winning("discs").get(s.discKey(item));
      message.textContent = year.value.trim() && !/^\d{4}$/.test(year.value.trim()) ? "The year is four digits, or empty."
        : already && !already.removed ? "You already have this one." : "";
    }

    function put(kind) {
      const item = itemNow();
      if (!item) return;
      const key = s.discKey(item), owned = winning("discs");
      const done = attempt(() => {
        if (kind === "wishes") {
          save("wishes", [s.changed(winning("wishes").get(key), item, { after: owned.get(key)?.changedAt })]);
        } else if (was) {
          const lines = s.discKey(was) === key ? [] : [s.changed(owned.get(s.discKey(was)), was, { removed: true })];
          lines.push(s.changed(owned.get(key), {
            ...was,
            year: undefined, barcode: undefined, edition: undefined,
            producer: undefined, mastering: undefined, mixing: undefined,
            coverArtist: undefined, artwork: undefined, photographer: undefined,
            studio: undefined, pressingPlant: undefined, matrix: undefined,
            catalog: undefined, bookletUrls: undefined,
            ...item,
            releaseId: item.barcode === was.barcode ? was.releaseId : undefined,
          }, { exact: true }));
          save("discs", lines);
          moveBelongings(s.thingOfDisc(was), s.thingOfDisc({ ...was, ...item }));
        } else save("discs", [s.changed(owned.get(key), item)]);
      });
      if (!done) return;
      staleShelf();
      if (was) return history.back();
      artist.value = album.value = year.value = barcode.value = edition.value = "";
      producer.value = mastering.value = mixing.value = coverArtist.value = photographer.value = "";
      studio.value = pressingPlant.value = matrix.value = catalog.value = bookletUrls.value = "";
      check();
      message.textContent = `Added ${item.album} to your ${kind === "wishes" ? "wish list" : "discs"}.`;
    }

    const form = h("form", { className: "page", onsubmit: e => { e.preventDefault(); put("discs"); } });
    form.append(...[
      segment("Disc kind", KINDS, format, v => { format = v; check(); }),
      field("Artist", artist),
      field("Album", album),
      field("Year it first came out", year),
      field("Barcode, if you like", barcode),
      camera(message, async code => {
        barcode.value = code;
        check();
        if (album.value.trim()) return;
        message.textContent = "Looking up the barcode\u2026";
        try {
          const res = await fetch(`https://musicbrainz.org/ws/2/release?query=barcode:${code}&fmt=json&limit=1`, { signal: AbortSignal.timeout(15000) });
          const release = (await res.json()).releases?.[0];
          if (!release) return void (message.textContent = "MusicBrainz does not know this barcode. Type the album in.");
          album.value = release.title || "";
          artist.value ||= (release["artist-credit"] || []).map(c => c.name + (c.joinphrase || "")).join("");
          year.value ||= /^\d{4}/.exec(release.date || "")?.[0] || "";
          check();
          message.textContent = "Filled in from MusicBrainz. Check it, then add it.";
        } catch {
          message.textContent = "MusicBrainz did not answer. The barcode is kept; type the album in.";
        }
      }),
      field("Edition (e.g. Original, Remaster)", edition),
      field("Producer", producer),
      field("Mastering", mastering),
      field("Mixing", mixing),
      field("Cover Artist", coverArtist),
      field("Photographer", photographer),
      field("Studio", studio),
      field("Pressing Plant", pressingPlant),
      field("Matrix / Runout", matrix),
      field("Catalog #", catalog),
      field("Booklet URLs (one per line)", bookletUrls),
      message,
      add,
      wish,
      h("p", { className: "muted" }, KEPT),
      was && h("a", { className: "quiet button", href: lendHref(s.thingOfDisc(was)) }, "Lending and price…"),
      was && h("button", { type: "button", className: "quiet", onclick: () => {
        if (!confirm(`Remove ${was.album} on ${WORD[was.format]} from your discs?`)) return;
        if (!attempt(() => save("discs", [s.changed(winning("discs").get(id), was, { removed: true })]))) return;
        staleShelf();
        history.back();
      } }, "Remove from my discs"),
    ].filter(Boolean));
    check();
    return [was ? "Correct a disc" : "Add a disc", [form]];
  }

  /* ---------- lending and value ---------- */

  const nameOf = t => (t.kind === "disc" ? [t.title, t.artist, WORD[t.format] || t.format] : [t.title, t.year, KIND[t.kind]?.formats?.find(([w]) => w === t.format)?.[1] || t.format]).filter(Boolean).join(" · ");

  async function lend(id) {
    let thing;
    try { thing = JSON.parse(id); } catch {}
    if (!thing?.title) return ["Not here", [empty("This is not here.")]];
    const kept = what => winning("belongings").get(s.belongKey({ ...thing, what }));
    const live = what => { const l = kept(what); return l && !l.removed ? l : null; };
    const loan = live("loan"), paid = live("paid");
    const field = (label, control) => h("label", { className: "field" }, h("span", {}, label), control);
    const input = (value, more) => h("input", { value: value || "", autocomplete: "off", oninput: () => check(), ...more });
    const who = input(loan?.who, { maxLength: 100 });
    const lent = input(loan ? loan.date : "", { type: "date" }), due = input(loan?.due, { type: "date" });
    const amount = input(paid?.amount, { inputMode: "decimal", maxLength: 12 });
    const currency = input(paid?.currency || store.get("currency") || "USD", { maxLength: 3, autocapitalize: "characters" });
    const bought = input(paid?.date, { type: "date" });
    const message = h("p", { className: "muted", role: "status" });
    const saveButton = h("button", { type: "submit", className: "primary" }, "Save");
    function check() {
      const wrong = amount.value.trim() && !s.amountOf(amount.value) ? "The price is a number, such as 12.50."
        : amount.value.trim() && !/^[a-z]{3}$/i.test(currency.value.trim()) ? "The currency is three letters, such as USD." : "";
      saveButton.disabled = !!wrong;
      message.textContent = wrong;
    }
    /** A line only for what was changed. */
    function write(what, was, fields) {
      const same = fields ? was && Object.entries(fields).every(([k, v]) => (was[k] || "") === v) : !was;
      return same ? [] : [s.belongLine(kept(what), thing, what, fields)];
    }
    function put() {
      const name = who.value.trim(), figure = s.amountOf(amount.value), code = currency.value.trim().toUpperCase();
      const lines = [
        ...write("loan", loan, name ? { who: name, date: lent.value || (loan ? "" : today()), due: due.value } : null),
        ...write("paid", paid, figure ? { amount: figure, currency: code, date: bought.value } : null),
      ];
      if (!attempt(() => save("belongings", lines))) return;
      if (figure) store.set("currency", code);
      staleShelf();
      history.back();
    }
    const form = h("form", { className: "page", onsubmit: e => { e.preventDefault(); if (!saveButton.disabled) put(); } });
    form.append(...[
      h("p", {}, nameOf(thing)),
      h("h2", {}, "Lent out"),
      field("Lent to", who),
      field("Lent on", lent),
      field("Due back", due),
      loan && h("button", { type: "button", className: "quiet", onclick: () => { who.value = ""; put(); } }, "Returned"),
      h("h2", {}, "Price paid"),
      h("div", { className: "line" }, field("Amount", amount), field("Currency", currency)),
      field("Bought on", bought),
      message,
      saveButton,
      h("p", { className: "muted" }, KEPT),
    ].filter(Boolean));
    check();
    return ["Lending and price", [form]];
  }

  /** What is owned now, with what was paid. Borrowers are not in it. */
  function insurance() {
    const paid = winning("belongings");
    const things = [
      ...current("discs").map(d => ({ thing: s.thingOfDisc(d), count: 1 })),
      ...current("titles").map(t => ({ thing: s.thingOfTitle(t), count: t.count || 1 })),
    ].map(x => ({ ...x, line: paid.get(s.belongKey({ ...x.thing, what: "paid" })) }))
      .sort((a, b) => a.thing.kind.localeCompare(b.thing.kind) || a.thing.title.localeCompare(b.thing.title));
    const esc = v => String(v).replace(/[&<>"]/g, c => `&#${c.charCodeAt(0)};`);
    const rows = things.map(({ thing, count, line }) => `<tr><td>${esc(nameOf(thing))}</td><td>${count}</td><td>${line && !line.removed ? esc(`${line.amount} ${line.currency}`) : ""}</td></tr>`);
    const totals = s.paidTotals(things.map(x => x.line).filter(Boolean));
    const page = `<!doctype html><meta charset="utf-8"><meta name="viewport" content="width=device-width"><title>Insurance list</title>
<style>body{font:14px system-ui,sans-serif;margin:24px}table{border-collapse:collapse;width:100%}td,th{border-bottom:1px solid #ccc;padding:6px;text-align:left}</style>
<h1>Insurance list</h1><p>Made ${today()}. ${things.length} on the shelves.</p><table><tr><th>What</th><th>How many</th><th>Paid</th></tr>${rows.join("")}</table>
<p>Total paid: ${totals.join(", ") || "nothing noted"}</p>`;
    return new File([page], `Insurance list ${today()}.html`, { type: "text/html" });
  }

  async function loans() {
    const lines = [...winning("belongings").values()];
    const open = lines.filter(l => !l.removed && l.what === "loan").sort((a, b) => (a.due || "9").localeCompare(b.due || "9"));
    const page = h("div", { className: "page" });
    const totals = s.paidTotals(lines);
    page.append(...[
      h("h2", {}, "Lent out"),
      !open.length && h("p", { className: "muted" }, "Nothing is lent out. Note a loan from the page of a disc, film, game or book."),
      ...open.map(l => {
        const thing = s.thingOfTitle(l);
        if (l.kind === "disc") thing.artist = l.artist || "";
        const late = l.due && l.due < today();
        return h("a", { className: "row loan", href: lendHref(thing) }, h("b", {}, nameOf(thing)),
          h("small", {}, [l.who, l.date && `since ${l.date}`, l.due && `${late ? "was due" : "due"} ${l.due}`].filter(Boolean).join(", ")));
      }),
      h("h2", {}, "Value"),
      h("p", {}, totals.length ? `Paid: ${totals.join(", ")}` : "No prices noted yet."),
      offerFile(h, "Make the insurance list", async () => insurance()),
    ].filter(Boolean));
    return ["Lent and value", [page]];
  }

  /* ---------- collection stats ---------- */

  async function stats() {
    const all = s.shelfTitles(current("titles"), steam(), [...winning("notes").values()]);
    const { played, rated, months } = s.collectionStats(all), years = s.gamesByYear(all);
    const none = text => h("p", { className: "muted" }, text);
    const list = items => h("ol", { className: "ranked" }, items.map(([name, value]) => h("li", {}, h("span", {}, name), h("span", { className: "muted" }, value))));
    const named = t => [t.name, t.year || "", t.tv ? "TV show" : ""].filter(Boolean).join(" · ");
    const monthName = m => (m ? new Date(`${m}-15`).toLocaleDateString(undefined, { month: "long", year: "numeric" }) : "No date");
    const WHEN = { started: "Started", finished: "Finished", stopped: "Stopped" };
    const games = h("div");
    const showYear = year => games.replaceChildren(list((years.find(([y]) => y === year)?.[1] || [])
      .map(t => [named(t), [t.rating ? `★ ${t.rating / 2}` : "", `${WHEN[t.status]} ${t.date}`].filter(Boolean).join(" · ")])));
    if (years.length) showYear(years[0][0]);
    const yearSummary = s.yearInMedia(all);
    const yimGrid = h("div", { className: "yim-grid" });
    const showYim = y => {
      const yim = s.yearInMedia(all, y);
      yimGrid.replaceChildren(
        h("div", { className: "yim-stat" }, h("strong", {}, String(yim.totalFinished)), h("span", {}, "Finished")),
        h("div", { className: "yim-stat" }, h("strong", {}, String(yim.movies)), h("span", {}, yim.tvShows ? `Movies & TV (${yim.tvShows} TV)` : "Movies & TV")),
        h("div", { className: "yim-stat" }, h("strong", {}, String(yim.games)), h("span", {}, yim.gameMinutes ? `Games · ${s.playText(yim.gameMinutes)}` : "Games")),
        h("div", { className: "yim-stat" }, h("strong", {}, String(yim.books)), h("span", {}, yim.pages ? `Books · ${yim.pages.toLocaleString()} p.` : "Books & Comics")),
      );
    };
    showYim(yearSummary.year);
    const yimCard = h("section", { className: "yim-card" },
      h("div", { className: "yim-head" },
        h("h2", {}, "Year in Media"),
        yearSummary.years.length > 1
          ? select("Summary year", yearSummary.years.map(y => [y, y]), yearSummary.year, showYim)
          : h("span", { className: "muted" }, yearSummary.year)),
      yimGrid);
    return ["Collection stats", [h("div", { className: "page" },
      yimCard,
      h("h2", {}, "Most played games"), played.length ? list(played.map(t => [named(t), s.playText(t.minutes)])) : none("No play times yet."),
      h("h2", {}, "Best rated movies"), rated.length ? list(rated.map(t => [named(t), `★ ${t.rating / 2}`])) : none("No movies rated yet."),
      h("h2", {}, "Games of the year"),
      years.length ? select("Year", years.map(([y]) => [y, y]), years[0][0], showYear) : none("Mark a game started or finished, with its day, and it shows here."),
      games,
      h("h2", {}, "Finished, by month"),
      ...(months.length ? months.flatMap(([month, items]) => [h("h3", {}, monthName(month)), list(items.map(t => [named(t), t.date]))]) : [none("Nothing marked finished yet.")]))]];
  }

  return { shelf, title, disc, lend, loans, stats };
}
