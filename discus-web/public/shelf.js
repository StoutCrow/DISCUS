// The disc collection's data, in Disctop's shared format (DiscusDesktop docs/owned-discs.md and wish-list.md).
// Pure, so it is tested without a phone. Lines are plain objects; unknown fields travel with them and removed
// lines are never dropped.
import { normalize } from "./mix.js";

const plain = text => normalize(text) || String(text ?? "").trim();

export const FORMATS = ["record", "cd", "tape"];
export const MOVIE_FORMATS = [["dvd", "DVD"], ["bluray", "Blu-ray"], ["4k", "4K Blu-ray"], ["vhs", "VHS"], ["laserdisc", "LaserDisc"]];
export const MACHINES = [
  "PlayStation", "PlayStation 2", "PlayStation 3", "PlayStation 4", "PlayStation 5", "PSP", "PS Vita", "Xbox", "Xbox 360", "Xbox One",
  "Xbox Series X", "NES", "SNES", "Nintendo 64", "GameCube", "Wii", "Wii U", "Switch", "Switch 2", "Game Boy", "Game Boy Color",
  "Game Boy Advance", "Nintendo DS", "Nintendo 3DS", "Mega Drive", "Saturn", "Dreamcast", "PC",
];

export const albumKey = (artist, album) => `${normalize(artist)}|${normalize(album) || String(album ?? "").trim()}`;
export const discKey = d => `${d.format}|${albumKey(d.artist, d.album)}`;
export const TITLE_KINDS = ["movie", "game", "book", "boardgame", "console", "tech", "card", "item"];
export const BOOK_FORMATS = [["paperback", "Paperback"], ["hardcover", "Hardcover"], ["issue", "Single issue"], ["ebook", "E-book"], ["audiobook", "Audiobook"]];
export const BOARD_FORMATS = [["game", "Game"], ["expansion", "Expansion"]];
export const CONSOLE_FORMATS = [["console", "Console"], ["handheld", "Handheld"], ["accessory", "Accessory"]];
export const TECH_FORMATS = [["phone", "Phone"], ["computer", "Computer"], ["tablet", "Tablet"], ["player", "Player"], ["audio", "Audio"], ["other", "Other"]];
// consoles and technology are one shelf, Devices, and stay two kinds: a new line gets the kind of its format
export const isDeviceKind = kind => kind === "console" || kind === "tech";
export const deviceKind = format => (TECH_FORMATS.some(([word]) => word === format) ? "tech" : "console");
export const CARDS = ["Pokémon", "Magic: The Gathering", "Yu-Gi-Oh!", "One Piece", "Lorcana", "Digimon", "Star Wars: Unlimited", "Baseball", "Basketball", "Football", "Hockey", "Soccer"];
/** What two facts or notes are told apart by before the year: in a named collection, the collection too. */
export const nameKey = (kind, title, format) => kind === "item" ? `item|${plain(format)}|${plain(title)}` : `${kind}|${plain(title)}`;
export const titleKey = t => `${t.kind}|${plain(t.format)}|${plain(t.title)}|${t.year || ""}`;
export const factOf = n => (n.what === "time" ? `time|${plain(n.source)}` : n.what);
export const noteKey = n => `${nameKey(n.kind, n.title, n.format)}|${n.year || ""}|${factOf(n)}`;

const text = v => typeof v === "string" && !!v.trim();
// what a line needs before it is shown; others stay in the file untouched
export const GOOD = {
  discs: d => FORMATS.includes(d.format) && text(d.album),
  wishes: d => FORMATS.includes(d.format) && text(d.album),
  titles: t => TITLE_KINDS.includes(t.kind) && text(t.format) && text(t.title),
  notes: n => TITLE_KINDS.includes(n.kind) && text(n.title) && text(n.what) && (n.what !== "time" || text(n.source)) && (n.kind !== "item" || text(n.format)),
  steam: g => g.appId != null && text(g.title),
};
export const KEY = { discs: discKey, wishes: discKey, titles: titleKey, notes: noteKey };
/** A loan or a price is about one copy, so the format counts. */
export const belongKey = l => [l.kind, plain(l.format), l.kind === "disc" ? albumKey(l.artist, l.title) : plain(l.title), l.kind === "disc" ? "" : l.year || "", l.what].join("|");
KEY.belongings = belongKey;
// a concert or event is up to three kinds of line (docs/diary.md)
KEY.diary = l => `${l.what}|${l.event}|${l.what === "picture" ? l.picture : ""}`;
GOOD.diary = l => text(l.what) && text(l.event) && (l.what !== "picture" || text(l.picture));
GOOD.belongings = l => text(l.what) && text(l.kind) && text(l.format) && text(l.title)
  && (!!l.removed || (l.what === "loan" ? text(l.who) : l.what !== "paid" || (!!amountOf(l.amount) && text(l.currency))));
const HEADER = { diary: "discus-diary", belongings: "discus-belongings", discs: "discus-discs", wishes: "discus-wishes", titles: "discus-titles", notes: "discus-title-notes", steam: "discus-steam" };

/** One shared file: {device, lines, readAt}, or null when it is not one this version reads. */
export function parseFile(kind, content) {
  const rows = String(content).split("\n").map(row => {
    try { return row.trim() ? JSON.parse(row) : null; } catch { return null; }
  });
  const header = rows[0];
  if (header?.type !== HEADER[kind] || header.version !== 1) return null;
  return { device: header.device || "", readAt: header.readAt, lines: rows.slice(1).filter(l => l && typeof l === "object" && GOOD[kind](l)) };
}

const newer = (a, b) => (a.line.changedAt || 0) - (b.line.changedAt || 0)
  || (a.line.removed ? 0 : 1) - (b.line.removed ? 0 : 1)
  || (a.device > b.device) - (a.device < b.device);

/** The line that counts for each key: the last changed; on a tie one that keeps it, then the larger device id. */
export function winners(kind, own, others = [], device = "") {
  const best = new Map();
  for (const file of [{ device, lines: own }, ...others]) {
    for (const line of file.lines) {
      if (!GOOD[kind](line)) continue;
      const key = KEY[kind](line), entry = { line, device: file.device }, was = best.get(key);
      if (!was || newer(entry, was) > 0) best.set(key, entry);
    }
  }
  return new Map([...best].map(([key, entry]) => [key, entry.line]));
}

/** `own` with each of `lines` in place of the one of the same key. */
export function put(kind, own, lines) {
  const keys = new Map(lines.map(l => [KEY[kind](l), l]));
  return [...own.filter(l => !GOOD[kind](l) || !keys.has(KEY[kind](l))), ...keys.values()];
}

const later = (now, ...stamps) => Math.max(now, ...stamps.map(s => (s || 0) + 1));

/** The line that adds, changes or removes a disc or a title, after `before` (the winning line of its key).
 * `exact` is a correction: a field left empty stays empty. */
export function changed(before, item, { removed = false, exact = false, after = 0, now = Date.now() } = {}) {
  const line = { ...before, ...item };
  // not given means as before, unless this is a correction
  for (const field of [
    "year", "barcode", "releaseId", "wikidata", "tv", "by", "director", "cast",
    "comic", "pages", "series", "issue", "cover", "count", "edition",
    "producer", "mastering", "mixing", "coverArtist", "artwork", "photographer",
    "studio", "pressingPlant", "matrix", "catalog", "bookletUrls",
    "paired", "battery", "warranty", "notes",
  ]) {
    const value = exact ? item[field] : item[field] ?? before?.[field];
    if (value == null || value === "" || (Array.isArray(value) && !value.length)) delete line[field];
    else line[field] = value;
  }
  line.addedAt = before && !before.removed ? before.addedAt : item.addedAt || now;
  line.changedAt = later(now, before?.changedAt, after);
  if (removed) line.removed = true;
  else delete line.removed;
  return line;
}

export const wanted = (wish, owned) => !!wish && !wish.removed && (!owned || (!!owned.removed && (owned.changedAt || 0) < (wish.changedAt || 0)));

/** A time older than any change made with this version, so that an old mark never beats a newer removal. */
export const OLD_MARK = Date.UTC(2026, 0, 1);

/** Lines for the marks made before this version (localStorage discus.owned), for the albums now loaded. A disc
 * that already has a line, a removed one too, is left alone. */
export function adopted(marks, albums, known) {
  const lines = [], done = new Set();
  const old = s => (s || "").trim().toLowerCase();
  for (const album of albums) {
    for (const format of marks[`${old(album.artist)}|${old(album.name)}`] || []) {
      const disc = { format, artist: album.artist || "", album: album.name, addedAt: OLD_MARK, changedAt: OLD_MARK };
      if (album.year > 0) disc.year = album.year;
      const key = discKey(disc);
      if (!GOOD.discs(disc) || known.has(key) || done.has(key)) continue;
      done.add(key);
      lines.push(disc);
    }
  }
  return lines;
}

/* ---------- ratings, statuses and play times ---------- */

/** All the time together, none of it twice (owned-discs.md, "Adding up play time"). */
export function totalMinutes(times) {
  const at = new Map();
  for (const t of times) {
    const name = plain(t.source);
    if (!at.has(name) || at.get(name).minutes < t.minutes) at.set(name, t);
  }
  const reach = new Map([...at.keys()].map(from => {
    const found = new Set(), next = [from];
    while (next.length) {
      for (const name of (at.get(next.shift()).includes || []).map(plain)) {
        if (at.has(name) && !found.has(name)) { found.add(name); next.push(name); }
      }
    }
    return [from, found];
  }));
  // those that include each other are one
  const group = name => [...reach.get(name)].filter(m => reach.get(m).has(name)).concat(name).sort()[0];
  const minutes = new Map(), below = new Map(), parts = new Map();
  for (const name of at.keys()) {
    const g = group(name);
    minutes.set(g, Math.max(minutes.get(g) || 0, at.get(name).minutes));
    below.set(g, new Set([...reach.get(name)].map(group).filter(m => m !== g)));
  }
  const part = g => {
    if (!parts.has(g)) parts.set(g, Math.max(0, minutes.get(g) - [...below.get(g)].reduce((sum, m) => sum + part(m), 0)));
    return parts.get(g);
  };
  return [...minutes.keys()].reduce((sum, g) => sum + part(g), 0);
}

/** Steam lists from several devices: the most minutes of each game. */
export function steamGames(files) {
  const games = new Map();
  for (const file of files) {
    for (const game of file.lines) {
      if (!GOOD.steam(game)) continue;
      const was = games.get(game.appId);
      if (!was || (game.minutes || 0) > (was.minutes || 0)) games.set(game.appId, game);
    }
  }
  return [...games.values()];
}

/** Which facts belong to which title of the shelf. `notes` are the winning lines, removed ones too. */
export function titleBook(titles, steam, notes) {
  const names = new Map(), about = new Map();
  const at = (kind, title, format) => {
    const key = nameKey(kind, title, format);
    if (!names.has(key)) names.set(key, { years: new Set(), withoutYear: false, steam: [] });
    return names.get(key);
  };
  for (const t of titles) t.year ? at(t.kind, t.title, t.format).years.add(t.year) : (at(t.kind, t.title, t.format).withoutYear = true);
  for (const g of steam) {
    const name = at("game", g.title);
    name.withoutYear = true;
    name.steam.push(g);
  }
  for (const n of notes) {
    const key = nameKey(n.kind, n.title, n.format);
    if (!about.has(key)) about.set(key, []);
    about.get(key).push(n);
  }

  function of(kind, title, year, format) {
    const key = nameKey(kind, title, format);
    const name = names.get(key) || { years: new Set(), steam: [] };
    let lines = about.get(key) || [], games = name.steam;
    year = year || undefined;
    if (name.years.size > 1) { // remakes: each year stands alone
      lines = lines.filter(l => (l.year || undefined) === year);
      if (year) games = [];
    } else {
      if (name.years.size === 1) year = [...name.years][0];
      lines = lines.filter(l => !year || !l.year || l.year === year);
    }
    const last = new Map();
    for (const l of lines) {
      const was = last.get(factOf(l));
      if (!was || l.changedAt > was.changedAt || (l.changedAt === was.changedAt && was.removed)) last.set(factOf(l), l);
    }
    const facts = [...last.values()].filter(l => !l.removed);
    const rating = facts.find(f => f.what === "rating")?.value;
    const status = facts.find(f => f.what === "status");
    const onSteam = games.reduce((sum, g) => sum + (g.minutes || 0), 0);
    const times = facts.filter(f => f.what === "time" && f.minutes > 0 && !(onSteam && plain(f.source) === "steam"))
      .map(f => ({ source: f.source, minutes: f.minutes, includes: f.includes || [] }))
      .sort((a, b) => a.source.localeCompare(b.source));
    if (onSteam) times.unshift({ source: "Steam", minutes: onSteam, includes: [], read: true });
    return {
      kind, title, year, format, key: `${key}|${year || ""}`, lines, facts,
      // of the page read and the time listened, the one changed last is shown
      far: facts.filter(f => f.what === "progress" || f.what === "listened").sort((a, b) => b.changedAt - a.changedAt)[0] || null,
      rating: Number.isInteger(rating) && rating >= 1 && rating <= 10 ? rating : 0,
      status: typeof status?.value === "string" ? status.value : "",
      date: /^\d{4}-\d\d-\d\d$/.test(status?.date) ? status.date : "",
      times, minutes: totalMinutes(times),
    };
  }

  /** Whether something on the shelf still takes the notes of this title and year. */
  const uses = n => {
    const name = names.get(nameKey(n.kind, n.title, n.format));
    return !!name && (n.year ? name.years.has(n.year) || !name.years.size : name.withoutYear || name.years.size === 1);
  };
  return { of, uses };
}

const withYear = (line, year) => (year ? { ...line, year } : (({ year: _, ...rest }) => rest)(line));

/** The lines that save `facts` ({what, value, date, source, minutes, includes, removed}) about `work`. */
export function factLines(work, facts, now = Date.now()) {
  return facts.flatMap(fact => {
    const before = work.lines.filter(l => factOf(l) === factOf(fact));
    const at = later(now, ...before.map(l => l.changedAt));
    if (fact.removed) return before.filter(l => !l.removed).map(l => ({ ...l, removed: true, changedAt: at }));
    const { value, date, source, minutes, includes, of, unit, removed, ...more } = [...before].sort((a, b) => b.changedAt - a.changedAt)[0] || {};
    const line = withYear({ ...more, kind: work.kind, title: work.title, what: fact.what, changedAt: at }, work.year);
    if (work.kind === "item") line.format = work.format;
    for (const field of ["value", "date", "source", "minutes", "includes", "of", "unit"]) {
      if (fact[field] != null && fact[field] !== "" && fact[field].length !== 0) line[field] = fact[field];
    }
    return [line];
  });
}

/** After a title or year was corrected: its facts go along, except where the new title has its own. `book` is of
 * the shelf as it is now. */
export function movedFacts(was, now, book, time = Date.now()) {
  const has = new Set(now.facts.map(factOf));
  const moved = was.facts.filter(f => !has.has(factOf(f))).map(f => withYear(
    { ...f, kind: now.kind, title: now.title, ...(now.kind === "item" && { format: now.format }), changedAt: later(time, f.changedAt, ...now.lines.filter(l => factOf(l) === factOf(f)).map(l => l.changedAt)) },
    now.year));
  const keys = new Set(moved.map(noteKey));
  const left = was.lines.filter(l => !l.removed && !keys.has(noteKey(l)) && !book.uses(l))
    .map(l => ({ ...l, removed: true, changedAt: later(time, l.changedAt) }));
  return [...moved, ...left];
}

/** A collection renamed: its things and their facts written under the new name, and removed under the old. */
export function renamed(titles, notes, from, to, time = Date.now()) {
  const inOld = l => l.kind === "item" && plain(l.format) === plain(from) && !l.removed;
  const move = (lines, keyOf) => [...lines.values()].filter(inOld).flatMap(l => {
    const moved = { ...l, format: to, changedAt: later(time, l.changedAt, lines.get(keyOf({ ...l, format: to }))?.changedAt) };
    return keyOf(moved) === keyOf(l) ? [moved] : [moved, { ...l, removed: true, changedAt: later(time, l.changedAt) }];
  });
  return { titles: move(titles, titleKey), notes: move(notes, noteKey) };
}

/** Formats season and episode numbers as "S02E04". */
export function formatEpisode(season, episode) {
  const s = Number(season) || 0, e = Number(episode) || 0;
  if (!s && !e) return "";
  const pad = n => String(n).padStart(2, "0");
  return `${s ? `S${pad(s)}` : ""}${e ? `E${pad(e)}` : ""}`;
}

/** Maps a title status to a 3-state progress label ("Not started", "In progress", "Finished", or "Stopped"). */
export function progressState(status) {
  if (!status || status === "planned" || status === "not_started") return "Not started";
  if (status === "started" || status === "in_progress") return "In progress";
  if (status === "finished" || status === "completed") return "Finished";
  if (status === "stopped") return "Stopped";
  return "Not started";
}

/** "p. 120 of 400", "30%", "S02E04", or "1 h 5 min of 9 h" for an audiobook. */
export function farText(fact) {
  if (!fact) return "";
  if (fact.what === "listened") return `${playText(Math.floor(fact.value / 60))} of ${playText(Math.floor(fact.of / 60))}`;
  if (fact.unit === "episode") return formatEpisode(fact.of, fact.value);
  return fact.unit === "percent" ? `${fact.value}%` : `p. ${fact.value}${fact.of ? ` of ${fact.of}` : ""}`;
}

/* ---------- lending and prices ---------- */

/** What a loan or price line says about which thing it is. */
export const thingOfDisc = d => ({ kind: "disc", format: d.format, artist: d.artist || "", title: d.album });
export const thingOfTitle = t => ({ kind: t.kind, format: t.format, title: t.title, ...(t.year && { year: t.year }) });
const THING = ["kind", "format", "artist", "title", "year"];
const DETAILS = ["who", "date", "due", "amount", "currency"];

/** A loan or price written after `before`. Taken away (returned), it keeps no name, date or figure. */
export function belongLine(before, thing, what, fields, now = Date.now()) {
  const line = { ...before };
  for (const field of [...THING, ...DETAILS, "removed"]) delete line[field];
  Object.assign(line, { what }, thing);
  if (fields) for (const [field, value] of Object.entries(fields)) { if (value) line[field] = value; }
  else line.removed = true;
  line.changedAt = later(now, before?.changedAt);
  return line;
}

/** After a thing was corrected: its facts under the new names, unless they have their own, and removed under the old. */
export function movedBelongings(lines, from, to, time = Date.now()) {
  const out = [], seen = new Set();
  for (const line of lines.values()) {
    const what = line.what, old = belongKey({ ...from, what });
    if (line.removed || seen.has(what) || belongKey(line) !== old) continue;
    seen.add(what);
    const next = belongKey({ ...to, what });
    if (next === old) continue;
    const there = lines.get(next);
    if (!there || there.removed) {
      const details = Object.fromEntries(Object.entries(line).filter(([k]) => !THING.includes(k) && !["what", "changedAt", "removed"].includes(k)));
      out.push(belongLine({ ...there, ...details }, to, what, details, time));
    }
    out.push(belongLine(line, from, what, null, time));
  }
  return out;
}

/** "12,5" or "12.50" as "12.50"; "" when it is not a figure. */
export function amountOf(typed) {
  const m = /^(\d{1,9})(?:[.,](\d{1,2}))?$/.exec(String(typed ?? "").trim());
  return m ? `${+m[1]}.${(m[2] || "").padEnd(2, "0")}` : "";
}

/** The sum for each currency, never two added together. */
export function paidTotals(lines) {
  const cents = new Map();
  for (const l of lines) {
    if (l.removed || l.what !== "paid" || !amountOf(l.amount)) continue;
    cents.set(l.currency, (cents.get(l.currency) || 0) + Math.round(+amountOf(l.amount) * 100));
  }
  return [...cents].sort(([a], [b]) => (a > b) - (a < b)).map(([currency, sum]) => `${(sum / 100).toFixed(2)} ${currency}`);
}

/* ---------- collection stats (docs/stats.md) ---------- */

/** Each movie, show or game once, however many copies, with the facts about it. */
export function shelfTitles(titles, steam, notes) {
  const book = titleBook(titles, steam, notes), found = new Map();
  const first = [...titles].sort((a, b) => (a.addedAt || 0) - (b.addedAt || 0) || (titleKey(a) > titleKey(b)) - (titleKey(a) < titleKey(b)));
  const onShelf = [...first, ...[...steam].sort((a, b) => a.appId - b.appId).map(g => ({ kind: "game", title: g.title }))];
  for (const t of onShelf) {
    const work = book.of(t.kind, t.title, t.year, t.format), was = found.get(work.key);
    if (was) { was.tv ||= !!t.tv; if (t.pages && !was.pages) was.pages = t.pages; }
    else found.set(work.key, { ...work, name: t.title, year: t.year || 0, tv: !!t.tv, pages: t.pages || 0 });
  }
  return [...found.values()];
}

// by name as both apps order it, then by year, unknown first
const byName = (a, b) => (plain(a.name) > plain(b.name)) - (plain(a.name) < plain(b.name)) || a.year - b.year;
const finished = (a, b) => (b.date > a.date) - (b.date < a.date) || byName(a, b);

export function collectionStats(all) {
  const top = (kind, field) => all.filter(t => t.kind === kind && t[field] > 0).sort((a, b) => b[field] - a[field] || byName(a, b)).slice(0, 10);
  const months = new Map();
  for (const t of all.filter(t => ["movie", "game", "book"].includes(t.kind) && t.status === "finished").sort(finished)) {
    const month = t.date.slice(0, 7);
    if (!months.has(month)) months.set(month, []);
    months.get(month).push(t);
  }
  return { played: top("game", "minutes"), rated: top("movie", "rating"), months: [...months] };
}

/** The games started, finished or stopped in each year, newest year first, the best rated first. */
export function gamesByYear(all) {
  const years = new Map();
  for (const t of all.filter(t => t.kind === "game" && ["started", "finished", "stopped"].includes(t.status) && t.date)) {
    const year = t.date.slice(0, 4);
    if (!years.has(year)) years.set(year, []);
    years.get(year).push(t);
  }
  return [...years].sort(([a], [b]) => b - a).map(([year, list]) => [year, list.sort((a, b) => b.rating - a.rating || byName(a, b)).slice(0, 10)]);
}

/** Unified Year in Media summary for a given year (or the latest year with activity). */
export function yearInMedia(all, year) {
  const dated = all.filter(t => ["movie", "game", "book"].includes(t.kind) && t.date && ["started", "finished", "stopped"].includes(t.status));
  const years = [...new Set(dated.map(t => t.date.slice(0, 4)).filter(Boolean))].sort((a, b) => b - a);
  const target = year || years[0] || String(new Date().getFullYear());
  const inYear = dated.filter(t => t.date.startsWith(target));
  const movies = inYear.filter(t => t.kind === "movie" && t.status === "finished");
  const tvShows = movies.filter(t => t.tv).length;
  const games = inYear.filter(t => t.kind === "game");
  const gameMinutes = [...new Map(games.map(g => [g.key, g.minutes || 0])).values()].reduce((a, b) => a + b, 0);
  const books = inYear.filter(t => t.kind === "book" && t.status === "finished");
  const pages = books.reduce((sum, b) => sum + (Number(b.pages) || Number(b.far?.of) || (b.far?.unit !== "percent" && b.far?.unit !== "episode" ? Number(b.far?.value) : 0) || 0), 0);
  const totalFinished = movies.length + games.filter(g => g.status === "finished").length + books.length;
  return {
    year: target,
    years,
    movies: movies.length,
    tvShows,
    games: games.length,
    gamesFinished: games.filter(g => g.status === "finished").length,
    gameMinutes,
    books: books.length,
    pages,
    totalFinished,
  };
}

/** "12 h 34 min". */
export const playText = minutes => minutes < 60 ? `${minutes} min`
  : `${Math.floor(minutes / 60).toLocaleString()} h${minutes % 60 ? ` ${minutes % 60} min` : ""}`;

/** 9 is "★★★★½". */
export const stars = halves => "★".repeat(Math.floor(halves / 2)) + (halves % 2 ? "½" : "");

/** Sections of movies or games, each {heading, items}. An item has name, year, format, steam, rating, minutes. */
export function titleShelves(items, sort) {
  const byText = (a, b) => (a || "").localeCompare(b || "", undefined, { sensitivity: "base" });
  const named = [...items].sort((a, b) => byText(a.name, b.name) || (a.year || 0) - (b.year || 0));
  const grouped = (keyOf, order) => {
    const groups = new Map();
    for (const item of named) {
      const key = keyOf(item);
      if (!groups.has(key)) groups.set(key, []);
      groups.get(key).push(item);
    }
    return [...groups].sort(([a, x], [b, y]) => order(a, x, b, y));
  };
  if (sort === "year") {
    return grouped(i => (i.year > 0 ? Math.floor(i.year / 10) * 10 : Infinity), a => a).sort(([a], [b]) => (a === Infinity) - (b === Infinity) || a - b)
      .map(([key, list]) => ({ heading: key === Infinity ? "Year unknown" : `${key}s`, items: list.sort((a, b) => (a.year || 0) - (b.year || 0)) }));
  }
  if (sort === "genre") {
    return grouped(i => i.format, (a, x, b, y) => !!x[0].steam - !!y[0].steam || byText(a, b)).map(([heading, list]) => ({ heading, items: list }));
  }
  if (sort === "rating" || sort === "played") {
    const field = sort === "rating" ? "rating" : "minutes";
    return [
      { heading: null, items: named.filter(i => i[field] > 0).sort((a, b) => b[field] - a[field]) },
      { heading: sort === "rating" ? "Not rated" : "No play time", items: named.filter(i => !i[field]) },
    ].filter(s => s.items.length);
  }
  return [{ heading: null, items: named }];
}

/* ---------- extended credits, credit graph & preservation export ---------- */

export const CREDIT_FIELDS = [
  ["producer", "Producer"],
  ["mastering", "Mastering"],
  ["mixing", "Mixing"],
  ["coverArtist", "Cover Artist"],
  ["photographer", "Photographer"],
  ["studio", "Studio"],
  ["pressingPlant", "Pressing Plant"],
];

/** Split a credit string (or list) into individual trimmed names, deduplicated in order. */
export function parseCreditNames(value) {
  const raw = Array.isArray(value) ? value.join(",") : String(value ?? "");
  const seen = new Set(), out = [];
  for (const part of raw.split(/[,;|]+/)) {
    const clean = part.trim();
    const key = normalize(clean);
    if (!clean || !key || seen.has(key)) continue;
    seen.add(key);
    out.push(clean);
  }
  return out;
}

/** Parse newline- or comma-separated booklet/gatefold image URLs into a clean array. */
export function parseBookletUrls(value) {
  const raw = Array.isArray(value) ? value : String(value ?? "").split(/[\r\n,]+/);
  const seen = new Set(), out = [];
  for (const entry of raw) {
    const clean = String(entry ?? "").trim();
    if (!clean || seen.has(clean)) continue;
    seen.add(clean);
    out.push(clean);
  }
  return out;
}

/** Merge extended credits & provenance fields from an owned disc record, album, and/or item. */
export function creditsOfDisc(record, album, item) {
  const pick = (...vals) => {
    for (const v of vals) if (typeof v === "string" ? v.trim() : v) return typeof v === "string" ? v.trim() : v;
    return "";
  };
  return {
    producer: pick(record?.producer, album?.producer, item?.producer),
    mastering: pick(record?.mastering, album?.mastering, item?.mastering),
    mixing: pick(record?.mixing, album?.mixing, item?.mixing),
    coverArtist: pick(record?.coverArtist, record?.artwork, album?.coverArtist, album?.artwork, item?.coverArtist, item?.artwork),
    photographer: pick(record?.photographer, album?.photographer, item?.photographer),
    studio: pick(record?.studio, album?.studio, item?.studio),
    pressingPlant: pick(record?.pressingPlant, album?.pressingPlant, item?.pressingPlant),
    matrix: pick(record?.matrix, album?.matrix, item?.matrix),
    catalog: pick(record?.catalog, record?.catalogNumber, album?.catalogNumber, album?.catalog, item?.catalog),
    bookletUrls: parseBookletUrls(record?.bookletUrls?.length ? record.bookletUrls : album?.bookletUrls?.length ? album.bookletUrls : item?.bookletUrls),
  };
}

/** Find all discs/albums in the collection matching a credit name across any credit role. */
export function discsMatchingCredit(creditName, discs = [], albums = []) {
  const target = normalize(creditName);
  if (!target) return [];
  const byKey = new Map();
  const addEntry = (key, base) => {
    if (!byKey.has(key)) byKey.set(key, { key, artist: base.artist || "", name: base.name || "", year: base.year || 0, formats: new Set(), roles: new Set(), album: base.album || null, disc: base.disc || null });
    return byKey.get(key);
  };
  const albumMap = new Map();
  for (const a of albums) {
    const k = albumKey(a.artist, a.name);
    albumMap.set(k, a);
    const entry = addEntry(k, { artist: a.artist, name: a.name, year: a.year, album: a });
    for (const [field, label] of [...CREDIT_FIELDS, ["artwork", "Cover Artist"]]) {
      if (parseCreditNames(a[field]).some(n => normalize(n) === target)) entry.roles.add(label);
    }
  }
  for (const d of discs) {
    if (d.removed) continue;
    const k = albumKey(d.artist, d.album);
    const a = albumMap.get(k) || null;
    const entry = addEntry(k, { artist: d.artist, name: d.album, year: d.year || a?.year || 0, album: a, disc: d });
    if (!entry.disc) entry.disc = d;
    if (!entry.year && d.year) entry.year = d.year;
    if (d.format) entry.formats.add(d.format);
    for (const [field, label] of [...CREDIT_FIELDS, ["artwork", "Cover Artist"]]) {
      if (parseCreditNames(d[field]).some(n => normalize(n) === target)) entry.roles.add(label);
    }
  }
  return [...byKey.values()]
    .filter(e => e.roles.size > 0)
    .map(e => ({ ...e, formats: [...e.formats], roles: [...e.roles] }))
    .sort((a, b) => (a.artist || "").localeCompare(b.artist || "", undefined, { sensitivity: "base" })
      || (a.name || "").localeCompare(b.name || "", undefined, { sensitivity: "base" }));
}

/** Build a clean JSON preservation manifest (credits, provenance, release metadata, and tracklist). */
export function buildPreservationManifest({ item, record, album, songs = [], format = "cd", exportedAt = new Date().toISOString() }) {
  const c = creditsOfDisc(record, album, item);
  const artist = item?.artist || record?.artist || album?.artist || "";
  const title = item?.name || record?.album || album?.name || "";
  const year = record?.year || item?.year || album?.year || 0;
  return {
    schema: "discus-preservation-manifest/v1",
    exportedAt,
    release: {
      title,
      artist,
      year: year > 0 ? year : null,
      format,
      edition: record?.edition || album?.edition || item?.edition || null,
      catalogNumber: c.catalog || null,
      barcode: record?.barcode || album?.barcode || null,
      releaseId: record?.releaseId || album?.releaseId || null,
      genre: album?.genre || item?.genre || null,
    },
    credits: {
      producer: c.producer || null,
      mastering: c.mastering || null,
      mixing: c.mixing || null,
      coverArtist: c.coverArtist || null,
      photographer: c.photographer || null,
      studio: c.studio || null,
      pressingPlant: c.pressingPlant || null,
    },
    provenance: {
      matrixRunout: c.matrix || null,
      bookletUrls: c.bookletUrls,
      notes: record?.notes || null,
    },
    tracks: songs.map((song, i) => ({
      track: i + 1,
      discNumber: song.discNumber || 1,
      title: song.title || `Track ${i + 1}`,
      artist: song.artist || artist,
      durationSeconds: Math.max(0, Math.round(song.duration || 0)),
    })),
  };
}

/** Build a standard CUE sheet tracklist for preservation export. */
export function buildCueSheet({ item, record, album, songs = [] }) {
  const q = v => String(v ?? "").replace(/"/g, "'");
  const artist = item?.artist || record?.artist || album?.artist || "Unknown Artist";
  const title = item?.name || record?.album || album?.name || "Unknown Album";
  const year = record?.year || item?.year || album?.year || 0;
  const genre = album?.genre || item?.genre || "";
  const base = `${artist} - ${title}`.replace(/[\\/:*?"<>|]+/g, "_").trim() || "disc";
  const lines = [];
  if (genre) lines.push(`REM GENRE "${q(genre)}"`);
  if (year > 0) lines.push(`REM DATE ${year}`);
  lines.push(`REM COMMENT "Exported by Discus"`);
  lines.push(`PERFORMER "${q(artist)}"`);
  lines.push(`TITLE "${q(title)}"`);
  lines.push(`FILE "${q(base)}.flac" WAVE`);
  const list = songs.length ? songs : [{ title, artist, duration: 0 }];
  let offset = 0;
  list.forEach((song, i) => {
    const num = String(i + 1).padStart(2, "0");
    const mm = String(Math.floor(offset / 60)).padStart(2, "0");
    const ss = String(Math.floor(offset % 60)).padStart(2, "0");
    lines.push(`  TRACK ${num} AUDIO`);
    lines.push(`    TITLE "${q(song.title || `Track ${i + 1}`)}"`);
    lines.push(`    PERFORMER "${q(song.artist || artist)}"`);
    lines.push(`    INDEX 01 ${mm}:${ss}:00`);
    offset += Math.max(0, Math.round(song.duration || 0));
  });
  return `${lines.join("\n")}\n`;
}

/* ---------- looking up books: Open Library (docs/owned-discs.md, "Looking up books") ---------- */

/** A line's `cover` is Open Library's number for it; one typed on the web is an address. */
export const coverUrl = cover => (Number.isInteger(cover) && cover > 0 ? `https://covers.openlibrary.org/b/id/${cover}-M.jpg?default=false` : cover);
/** `isbn` is 13 digits, and wins over the title. */
export const bookSearchUrl = (isbn, title) => "https://openlibrary.org/search.json?" + new URLSearchParams({
  q: isbn ? `isbn:${isbn}` : title, limit: 10, fields: "key,title,author_name,first_publish_year,cover_i,number_of_pages_median" });
export const bookResults = body => (body?.docs || []).filter(d => d.title).map(d => ({
  title: d.title, by: (d.author_name || []).join(", "), year: d.first_publish_year, pages: d.number_of_pages_median, cover: d.cover_i }));
