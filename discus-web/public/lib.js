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

// What songs and albums are labelled with, by the rules of Disctop's ReleaseLabels.cs: what sort of release (Album, EP, Single,
// Live, Soundtrack...) and which version (Remaster, Remix, Live, Deluxe...). The release-type tag comes first, then the words in
// the name, then how many songs the release has by its own tag. How many are on the server says nothing: most albums there are
// not whole. What none of these tell has no label, and "Original" is only for what calls itself that.
const SONG_VERSIONS = [
  [/\bremaster(ed|ing)?\b/i, "Remaster"],
  [/^original$|\boriginal( \w+)? (mix|version|master|recording|release|pressing)\b/i, "Original"],
  [/\blive\b(?! your)|\bin concert\b|\bunplugged\b/i, "Live"],
  [/\bacoustic\b/i, "Acoustic"],
  [/\bdemos?\b|\brough mix\b|\bearly take\b/i, "Demo"],
  [/\binstrumentals?\b/i, "Instrumental"],
  [/\bkaraoke\b/i, "Karaoke"],
  [/\bcover\b/i, "Cover"],
  [/\bradio (edit|mix|version)\b/i, "Radio edit"],
  [/\bsingle (edit|mix|version)\b/i, "Single version"],
  [/\bextended\b|\bfull length\b/i, "Extended"],
  [/\bre-?record(ed|ing)\b|\btaylor.s version\b/i, "Re-recorded"],
  [/\bsped[ -]?up\b|\bnightcore\b/i, "Sped up"],
  [/\bslowed\b/i, "Slowed"],
  [/\blo-?fi\b/i, "Lo-fi"],
  [/\b(vinyl|lp)[ _-]?rip\b|\bneedle ?drop\b/i, "Vinyl rip"],
  [/\bmono\b/i, "Mono"],
  [/\bremix(ed|es)?\b|\brework\b|\bmashup\b|(?<!\b(original|stereo|mono|radio|single|rough|extended)( \w+)? )\bmix\b/i, "Remix"],
];
const ALBUM_EDITIONS = [
  [/\bremaster(ed|ing)?\b/i, "Remaster"],
  [/\bdeluxe\b/i, "Deluxe"],
  [/\bexpanded\b/i, "Expanded"],
  [/\banniversary\b/i, "Anniversary"],
  [/\bbonus\b/i, "Bonus tracks"],
  [/\breissue\b/i, "Reissue"],
  [/\b(special|limited|collector.?s) edition\b/i, "Special edition"],
  [/\bre-?recorded\b|\btaylor.s version\b/i, "Re-recorded"],
  [/\b(vinyl|lp)[ _-]?rip\b/i, "Vinyl rip"],
];
const BRACKETED = /[([]([^()[\]]+)[)\]]/g, DASH = /\s+[-\u2013\u2014]\s+/, CREDIT = /^\s*(feat|ft|featuring|with|from|prod)\b/i;
const SOUNDTRACK = /\bsoundtrack\b|\bOST\b|\boriginal score\b|\bmotion picture\b/i;
const COMPILATION = /\b(greatest hits|the hits|best of|anthology|compilation|the essential|the collection|complete singles)\b|\bhits$/i;
const LIVE_NAME = /\blive (at|from)\b|\bunplugged\b|\bin concert\b/i;
const REMIX_NAME = /\bremixes$|\bthe remixes\b/i;
const EP_NAME = /\bE\.?P\.?$|[([]E\.?P\.?[)\]]/;

// What stands in brackets or after a dash: "Live in the Moment" is not a live recording.
function qualifiers(name) {
  if (!name?.trim()) return [];
  const inside = [...name.matchAll(BRACKETED)].map(m => m[1]);
  return [...inside, ...name.replace(BRACKETED, " ").trim().split(DASH).slice(1)].map(p => p.trim()).filter(p => p && !CREDIT.test(p));
}

/** Which version of the song the title says it is; empty when it says nothing. */
export function versions(title) {
  const parts = qualifiers(title), found = SONG_VERSIONS.filter(([re]) => parts.some(p => re.test(p))).map(([, label]) => label);
  const other = p => /\bversion\b|\balternat(e|ive)\b|\btake \d+\b/i.test(p) && !/\b(album|explicit|clean) version\b/i.test(p);
  return found.length ? found : parts.some(other) ? ["Alternate version"] : [];
}

/** { kind, labels }: what sort of release it is and its edition. `total`: songs on the whole release, 0 when not known. */
export function release(name, type = "", total = 0, seconds = 0) {
  name = (name || "").trim();
  const tags = String(type || "").toLowerCase().split(/[,;/+|]/).map(t => t.trim()), parts = qualifiers(name);
  const tag = t => tags.includes(t), says = re => parts.some(p => re.test(p));
  const size = tag("single") ? "Single" : tag("ep") ? "EP" : tag("album") || tag("lp") ? "Album"
    : EP_NAME.test(name) ? "EP" : says(/^single$/i) ? "Single"
    : !(total > 0) ? null : total >= 7 || seconds >= 1800 ? "Album" : total <= 2 ? "Single" : "EP";
  const sort = tag("live") || LIVE_NAME.test(name) || says(/\blive\b(?! your)/i) ? "Live"
    : tag("soundtrack") || SOUNDTRACK.test(name) ? "Soundtrack"
    : tag("compilation") || COMPILATION.test(name) ? "Compilation"
    : tag("remix") || REMIX_NAME.test(name) || says(/\bremix(ed|es)?\b/i) ? "Remix"
    : tag("demo") || says(/\bdemos?\b/i) || /\bdemos$/i.test(name) ? "Demo"
    : tag("mixtape") || tag("dj-mix") ? "Mixtape" : null;
  const labels = [size && (!sort || size !== "Album") && size, sort, ...ALBUM_EDITIONS.filter(([re]) => says(re)).map(([, l]) => l)].filter(Boolean);
  return { kind: size === "EP" || size === "Single" ? size : sort || size, labels };
}

const typeOf = album => [album?.releaseTypes, album?.releaseType].flat().filter(Boolean).join(",");

/** An album of the server. */
export const albumLook = album => release(album?.name || album?.title || album?.album, typeOf(album));

/** A song's labels: the release it is on, then which version it is. A song on a remastered album is remastered. */
export function songLabels(song, look = release(song?.album, typeOf(song))) {
  const own = look.labels.filter(l => l === "Remaster" || !ALBUM_EDITIONS.some(([, label]) => label === l));
  return [...new Set([...own, ...versions(song?.title)])];
}

/** The choice above a list of albums. What nothing is known about counts as an album: most are. */
export const releaseGroup = album => { const { kind } = albumLook(album); return kind === "EP" || kind === "Single" ? kind : "Album"; };
