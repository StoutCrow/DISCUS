// Saved songs, in IndexedDB. Every saved file gets its blob: address up front, so that the player
// can switch songs without waiting (iOS stops a locked phone from starting one later).
import { orphans } from "./lib.js";

const STORES = ["songs", "covers", "sets"];
const songUrls = new Map(), coverUrls = new Map();
const songs = new Map(); // id -> { id, song, lyrics }
export const sets = new Map(); // key -> { key, name, coverArt, songIds }

function request(store, mode, run) {
  return new Promise((done, fail) => {
    // opened each time: iOS drops connections of apps it has suspended
    const open = indexedDB.open("discus", 1);
    open.onupgradeneeded = () => STORES.forEach(s => open.result.createObjectStore(s, { keyPath: s === "sets" ? "key" : "id" }));
    open.onerror = () => fail(open.error);
    open.onsuccess = () => {
      const db = open.result;
      const tx = db.transaction(store, mode);
      const req = run(tx.objectStore(store));
      tx.oncomplete = () => { db.close(); done(req.result); };
      tx.onabort = tx.onerror = () => { db.close(); fail(tx.error || req.error); };
    };
  });
}
const all = store => request(store, "readonly", s => s.getAll());
const put = (store, value) => request(store, "readwrite", s => s.put(value));
const drop = (store, key) => request(store, "readwrite", s => s.delete(key));

function remember({ blob, ...record }) {
  songs.set(record.id, record);
  URL.revokeObjectURL(songUrls.get(record.id));
  songUrls.set(record.id, URL.createObjectURL(blob));
}
function rememberCover({ id, blob }) {
  if (!coverUrls.has(id)) coverUrls.set(id, URL.createObjectURL(blob));
}

export const songUrl = id => songUrls.get(id);
export const coverUrl = id => coverUrls.get(id);
export const lyricsOf = id => songs.get(id)?.lyrics;
export const songsOf = key => (sets.get(key)?.songIds || []).map(id => songs.get(id)?.song).filter(Boolean);

export async function read() {
  (await all("songs")).forEach(remember);
  (await all("covers")).forEach(rememberCover);
  (await all("sets")).forEach(s => sets.set(s.key, s));
}

async function dropSongs(ids) {
  for (const id of ids) {
    await drop("songs", id);
    URL.revokeObjectURL(songUrls.get(id));
    songUrls.delete(id);
    songs.delete(id);
  }
}

export async function addSet(set) {
  // saving a changed playlist again lets go of what left it
  const left = orphans([...sets.values()], set.key).filter(id => !set.songIds.includes(id));
  sets.set(set.key, set);
  await put("sets", set);
  await dropSongs(left);
}

async function download(url, signal) {
  const res = await fetch(url, { signal });
  const type = res.headers.get("content-type") || "";
  // Subsonic reports errors as 200 with JSON
  if (!res.ok || /json|xml/.test(type)) throw new Error("The server would not send a file.");
  return res.blob();
}

async function saveCover(id, from, signal) {
  if (!id || coverUrls.has(id)) return;
  try {
    const record = { id, blob: await download(from.cover(id), signal) };
    signal.throwIfAborted();
    await put("covers", record);
    rememberCover(record);
  } catch (e) { if (signal.aborted) throw e; } // a missing picture does not stop the songs
}

/** Downloads what is not saved yet. `from` gives the addresses: { song, size, cover, lyrics }. */
export async function fill(key, list, from, signal, progress) {
  await saveCover(sets.get(key)?.coverArt, from, signal);
  let done = 0;
  for (const song of list) {
    progress(done);
    signal.throwIfAborted();
    if (!songs.has(song.id)) {
      const blob = await download(from.song(song), signal);
      const size = from.size(song);
      if (!blob.size || (size && blob.size !== size)) throw new Error(`“${song.title}” did not arrive whole.`);
      const lyrics = await from.lyrics(song).catch(() => undefined);
      await saveCover(song.coverArt, from, signal);
      signal.throwIfAborted();
      const record = { id: song.id, song, lyrics, blob };
      await put("songs", record);
      remember(record);
    }
    done++;
  }
}

export async function removeSet(key) {
  const gone = orphans([...sets.values()], key);
  sets.delete(key);
  await drop("sets", key);
  await dropSongs(gone);
  const used = new Set([...[...songs.values()].map(r => r.song.coverArt), ...[...sets.values()].map(s => s.coverArt)]);
  for (const [id, url] of coverUrls) {
    if (used.has(id)) continue;
    await drop("covers", id);
    URL.revokeObjectURL(url);
    coverUrls.delete(id);
  }
}

export async function wipe() {
  for (const store of STORES) await request(store, "readwrite", s => s.clear());
  [...songUrls.values(), ...coverUrls.values()].forEach(u => URL.revokeObjectURL(u));
  for (const map of [songs, sets, songUrls, coverUrls]) map.clear();
}
