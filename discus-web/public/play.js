// Pure rules for playing: carrying on from another device, lyrics files, and listening stats. Tested without a server.
import { normalize, genreWords, songKey } from "./mix.js";

export const CLIENT = "Discus web"; // how other devices name this one: "Continue from Discus web"
export const SPEEDS = [0.5, 0.75, 1, 1.25, 1.5, 1.75, 2];
export const SLEEPS = [["", "Off"], ["15", "15 min"], ["30", "30 min"], ["45", "45 min"], ["60", "60 min"], ["end", "End of song"]];

/** docs/queue-handoff.md, "When to offer". `answered` is the `changed` text that was already answered here. */
export function handoffOffer(saved, { answered, song, position }) {
  const songs = saved?.entry || [];
  if (!songs.length || !saved.changedBy || saved.changedBy === CLIENT || saved.changed === answered) return null;
  const index = saved.currentIndex ?? Math.max(0, songs.findIndex(s => s.id === saved.current));
  const at = (saved.position || 0) / 1000;
  if (!songs[index]) return null;
  if (songs[index].id === song?.id && Math.abs(at - position) <= 5) return null;
  return { songs, index, position: at, from: saved.changedBy, changed: saved.changed };
}

/** What to save: only songs the server has, and at most 300 around the current one. Null when there are none. */
export function handoffSave(queue, index, position) {
  const from = Math.max(0, index - 50), part = queue.slice(from, from + 300);
  const ours = part.filter(s => !s.radio);
  if (!ours.length) return null;
  const now = part[index - from];
  if (now && !now.radio) return { ids: ours.map(s => s.id), index: ours.indexOf(now), position: Math.max(0, Math.round(position * 1000)) };
  const next = part.slice(index - from).find(s => !s.radio);
  return { ids: ours.map(s => s.id), index: next ? ours.indexOf(next) : 0, position: 0 };
}

/** An .lrc file as OpenSubsonic's structured lyrics, so it is shown by the same code. Word tags are dropped. */
export function parseLrc(text) {
  const line = [];
  for (const row of (text || "").split(/\r?\n/)) {
    const times = [...row.matchAll(/\[(\d+):(\d+(?:\.\d+)?)\]/g)];
    if (!times.length) continue;
    const value = row.replace(/\[\d+:\d+(?:\.\d+)?\]|<\d+:\d+(?:\.\d+)?>/g, "").trim();
    for (const [, m, s] of times) line.push({ start: Math.round((m * 60 + Number(s)) * 1000), value });
  }
  return line.length ? [{ synced: true, line: line.sort((a, b) => a.start - b.start) }] : [];
}

/** LRCLIB's answer in the same shape. */
export const fromLrclib = found =>
  parseLrc(found?.syncedLyrics).concat(found?.plainLyrics && !found.syncedLyrics ? [{ synced: false, line: found.plainLyrics.split(/\r?\n/).map(value => ({ value })) }] : []);

/** "Less like this": the coming songs without those by the same artist or of mostly the same genre. */
export function lessLike(coming, song) {
  const artist = normalize(song.artist), genre = genreWords(song.genre);
  return coming.filter(s => {
    if (songKey(s) === songKey(song) || (artist && normalize(s.artist) === artist)) return false;
    const theirs = genreWords(s.genre);
    const shared = [...theirs].filter(w => genre.has(w)).length;
    return !genre.size || !theirs.size || shared / (genre.size + theirs.size - shared) < 0.5;
  });
}

/** The server's play counts, most played first. `albums` from getAlbumList2, `songs` from the most played of them. */
export function listening(albums, songs) {
  const artists = new Map();
  for (const a of albums) if (a.artist && a.playCount) {
    const had = artists.get(a.artist) || { name: a.artist, id: a.artistId, plays: 0 };
    artists.set(a.artist, { ...had, plays: had.plays + a.playCount });
  }
  const by = (list, key, n) => [...list].sort((a, b) => b[key] - a[key]).slice(0, n);
  return {
    plays: albums.reduce((n, a) => n + (a.playCount || 0), 0),
    songs: by(songs.filter(s => s.playCount), "playCount", 10),
    albums: by(albums.filter(a => a.playCount), "playCount", 6),
    artists: by([...artists.values()], "plays", 10),
    heard: albums.filter(a => a.playCount).length,
  };
}

/** Text from a biography the server got as HTML, without its "Read more" link. */
export const plainBio = html => (html || "").replace(/<a\b[^>]*>.*?<\/a>\.?/gis, "").replace(/<[^>]+>/g, "")
  .replace(/&quot;/g, '"').replace(/&#0?39;|&apos;/g, "'").replace(/&lt;/g, "<").replace(/&gt;/g, ">").replace(/&amp;/g, "&").trim();
