// Pure logic, no DOM: tested by tests/lib.test.js

export const fmt = s => {
  s = Math.max(0, Math.floor(s || 0));
  return `${Math.floor(s / 60)}:${String(s % 60).padStart(2, "0")}`;
};

/** docs/likes.md: hearted 3, liked 2, other 1; disliked songs stay in the list but go to the end. */
export function shuffled(songs, state = () => "none", random = Math.random) {
  const weight = { hearted: 3, liked: 2 };
  return songs
    .map(song => {
      const st = state(song);
      return { song, key: (st === "disliked" ? -1 : 0) + random() ** (1 / (weight[st] || 1)) };
    })
    .sort((a, b) => b.key - a.key)
    .map(x => x.song);
}

/** Index after `i`, or -1 when playback should stop. `auto` is the song ending by itself. */
export function nextIndex(i, length, repeat, auto) {
  if (!length) return -1;
  if (auto && repeat === "one") return i;
  if (i + 1 < length) return i + 1;
  return repeat === "all" ? 0 : -1;
}

/** OpenSubsonic structuredLyrics -> [{start, end, text, words: [{start, end, text}]}], times in seconds. */
export function lyricLines(list) {
  const main = (list || []).filter(l => !l.kind || l.kind === "main");
  const lyrics = main.find(l => l.synced) || main[0];
  if (!lyrics) return { synced: false, lines: [] };
  if (!lyrics.synced) return { synced: false, lines: lyrics.line.map(l => ({ text: l.value, words: [] })) };
  const offset = (lyrics.offset || 0) / 1000;
  const at = ms => ms / 1000 - offset;
  const lines = lyrics.line.map((l, i) => {
    const start = at(l.start);
    const next = lyrics.line[i + 1] ? at(lyrics.line[i + 1].start) : start + 5;
    const cues = (lyrics.cueLine || []).find(c => c.index === i)?.cue;
    const words = cues?.length
      ? cues.map((c, k) => ({
          start: at(c.start),
          end: c.end != null ? at(c.end) : k + 1 < cues.length ? at(cues[k + 1].start) : next,
          text: c.value,
        }))
      : estimate(l.value, start, next);
    return { start, end: Math.max(next, words.at(-1)?.end ?? next), text: l.value, words };
  });
  return { synced: true, lines };
}

// docs/lyrics.md: share the line out by characters over 95% of the gap, at most 130 ms a character
function estimate(text, start, next) {
  const parts = text.match(/\S+\s*/g) || [];
  const chars = parts.join("").length;
  if (!chars) return [];
  const each = Math.min(((next - start) * 0.95) / chars, 0.13);
  let t = start;
  return parts.map(p => {
    const w = { start: t, end: t + p.length * each, text: p };
    t = w.end;
    return w;
  });
}

export function lineAt(lines, time) {
  let found = -1;
  for (let i = 0; i < lines.length && lines[i].start <= time; i++) found = i;
  return found;
}

/** Song ids that only the set `key` holds, so removing that set can delete them. */
export function orphans(sets, key) {
  const kept = new Set(sets.filter(s => s.key !== key).flatMap(s => s.songIds));
  return (sets.find(s => s.key === key)?.songIds || []).filter(id => !kept.has(id));
}

// Disctop's AnalogDecks: how far the arm is turned so the needle sits on the groove, and the wound tape's radii.
export function needleAngle(progress) {
  const groove = 100 - 52 * clamp(progress);
  const dx = 257 - 125, dy = 125 - 37, arm = 155, gap = Math.hypot(dx, dy);
  const aside = Math.acos((gap * gap + arm * arm - groove * groove) / (2 * gap * arm));
  return ((Math.atan2(dx, dy) - aside) * 180) / Math.PI;
}
export const reelRadii = progress => [1 - clamp(progress), clamp(progress)].map(share => Math.sqrt(22 ** 2 + share * (46 ** 2 - 22 ** 2)));
const clamp = x => Math.min(1, Math.max(0, x || 0));

/** Disctop's DiscShelves: sections of albums for the Discs view. By year each decade is a section, by genre each genre;
 * albums without one come last. */
export function shelves(albums, sort) {
  const text = (a, b) => (a || "").localeCompare(b || "", undefined, { sensitivity: "base" });
  const named = [...albums].sort((a, b) => text(a.name, b.name) || text(a.artist, b.artist));
  if (sort !== "year" && sort !== "genre") return [{ heading: null, albums: named }];
  const groups = new Map();
  for (const album of named) {
    const key = sort === "year" ? (album.year > 0 ? Math.floor(album.year / 10) * 10 : "") : (album.genre || "").trim().toLowerCase();
    if (!groups.has(key)) groups.set(key, []);
    groups.get(key).push(album);
  }
  return [...groups]
    .sort(([a], [b]) => (a === "") - (b === "") || (sort === "year" ? a - b : text(a, b)))
    .map(([key, list]) => sort === "year"
      ? { heading: key === "" ? "Year unknown" : `${key}s`, albums: list.sort((a, b) => a.year - b.year) }
      : { heading: key === "" ? "No genre" : list[0].genre.trim(), albums: list });
}

export const sweep = (word, time) =>
  Math.min(1, Math.max(0, (time - word.start) / Math.max(0.01, word.end - word.start)));

/** Era-dependent analog deck selection: Vinyl pre-1982, Cassette 1982-1992, CD 1993+, or CD-R/Cassette for mixtapes. */
export function eraMachine(song, { isMix = false } = {}) {
  const year = Number(song?.year) || 0;
  if (isMix) {
    if (year > 0 && year <= 1992) return { machine: "cassette", burned: false, eraLabel: "Mixtape · Cassette" };
    return { machine: "cd", burned: true, eraLabel: "Mixtape · CD-R" };
  }
  if (year > 0 && year < 1982) return { machine: "vinyl", burned: false, eraLabel: `Vinyl · ${year}` };
  if (year >= 1982 && year <= 1992) return { machine: "cassette", burned: false, eraLabel: `Cassette · ${year}` };
  if (year >= 1993) return { machine: "cd", burned: false, eraLabel: `CD · ${year}` };
  return { machine: "vinyl", burned: false, eraLabel: "Vinyl" };
}

/** Whether a disc or album represents a burned CD-R / mixtape. */
export function isBurnedMix(item) {
  if (!item) return false;
  if (item.burned || item.format === "cdr") return true;
  const text = [item.genre, item.edition, item.notes].filter(Boolean).join(" ");
  return /\b(cd-?r|mixtape|burned)\b/i.test(text);
}

/** Sorts tracks into original release order (discNumber, then track), preserving relative order when missing. */
export function originalReleaseOrder(songs) {
  if (!songs?.length) return [];
  return songs
    .map((song, idx) => ({ song, idx }))
    .sort((a, b) => {
      const da = Number(a.song?.discNumber) || 1;
      const db = Number(b.song?.discNumber) || 1;
      if (da !== db) return da - db;
      const ta = Number(a.song?.track) || 0;
      const tb = Number(b.song?.track) || 0;
      if (ta && tb && ta !== tb) return ta - tb;
      if (!!ta !== !!tb) return ta ? -1 : 1;
      return a.idx - b.idx;
    })
    .map(x => x.song);
}

/** Detects edition/mastering badge ("Vinyl Rip", "Live", "Remaster", "Original") from track or album metadata. */
export function detectEdition(item, { defaultOriginal = false } = {}) {
  if (!item) return defaultOriginal ? "Original" : "";
  const text = [item.edition, item.comment, item.title, item.name, item.album, item.path].filter(Boolean).join(" ");
  if (/\bvinyl\s*rip\b|\bneedle\s*drop\b|\bvinyl\b.*\brip\b/i.test(text)) return "Vinyl Rip";
  if (/\blive\b(\s+(at|in|from|on|album|session|recording)\b|\s*[)\]])|\((live|in concert)\)|\[live\]/i.test(text)) return "Live";
  if (/\bremaster(ed)?\b|\banniversary\s+edition\b|\bdeluxe\s+edition\b|\breissue\b/i.test(text)) return "Remaster";
  if (/\boriginal\s*(master|release|mix|pressing|lp|cd)?\b/i.test(item.edition || "") || /\boriginal\s+(master|release|mix)\b/i.test(text)) return "Original";
  return defaultOriginal ? "Original" : "";
}

/** Classifies a release as "Single", "EP", or "Album" using explicit tags first, then track count and duration. */
export function classifyRelease(album) {
  if (!album) return "Album";
  const rawType = [
    album.releaseType,
    album.type,
    album.albumType,
    ...(Array.isArray(album.releaseTypes) ? album.releaseTypes : [album.releaseTypes]),
  ].filter(Boolean).join(" ").toLowerCase();
  if (/\bsingle\b/.test(rawType)) return "Single";
  if (/\bep\b/.test(rawType)) return "EP";
  if (/\b(album|lp)\b/.test(rawType)) return "Album";

  const titleTag = [album.edition, album.name, album.album].filter(Boolean).join(" ");
  if (/(\(|\[)\s*single\s*(\)|\])/i.test(titleTag)) return "Single";
  if (/(\(|\[)\s*ep\s*(\)|\])|\bep$/i.test(titleTag)) return "EP";

  const tracks = Number(album.songCount ?? album.trackCount ?? album.song?.length) || 0;
  const duration = Number(album.duration) || (Array.isArray(album.song) ? album.song.reduce((s, t) => s + (Number(t.duration) || 0), 0) : 0);

  if (tracks >= 1 && tracks <= 2) return "Single";
  if (tracks >= 3 && tracks <= 6) return duration >= 1800 ? "Album" : "EP";
  if (tracks >= 7) return "Album";
  if (duration > 0 && duration < 1800) return "EP";
  return "Album";
}
