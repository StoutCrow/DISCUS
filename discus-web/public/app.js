import { fmt, shuffled, nextIndex, lyricLines, lineAt, sweep, eraMachine, originalReleaseOrder, versions, albumLook, songLabels, releaseGroup } from "./lib.js";
import { albumKey } from "./shelf.js";
import { lineStore } from "./store.js";
import * as saved from "./offline.js";
import { collection as discCollection } from "./discs.js";
import { diary } from "./diary.js";
import { makeCopy, readCopy } from "./backup.js";
import { offerFile } from "./give.js";
import { buildMix, songKey, genreWords, normalize, SIZE } from "./mix.js";
import { createDeck, MACHINES, FINISHES, RECORDS } from "./analog.js";
import { createVisualizer, chosen, VISUALIZERS, ACCENTS, COVER_STYLES, DECK_STYLES, INTENSITIES, VIZ_QUALITIES } from "./visualizer.js";
import { CLIENT, SPEEDS, SLEEPS, handoffOffer, handoffSave, fromLrclib, lessLike, listening, plainBio } from "./play.js";
import { createSound, levelsAt, placeholder } from "./sound.js";
import { createTour } from "./tour.js";

// Same origin as Navidrome, so no server address lives in the code.
const API = "/music";
const LISTS = { liked: "Discus likes", disliked: "Discus dislikes" };
// a list with this in front of its name asks Disctop to burn it (its BurnRequest.cs), and is no playlist to show
const BURN = "Discus burn: ";
const isOwnList = name => Object.values(LISTS).includes(name) || name?.startsWith(BURN);
const $ = id => document.getElementById(id);
const audio = $("audio");
if (location.pathname === "/discus") history.replaceState(null, "", "/discus/" + location.hash);

/* ---------- small helpers ---------- */

const store = {
  get: k => { try { return JSON.parse(localStorage.getItem("discus." + k)); } catch { return null; } },
  set: (k, v) => { try { localStorage.setItem("discus." + k, JSON.stringify(v)); } catch {} },
  del: k => localStorage.removeItem("discus." + k),
};

function h(tag, props = {}, ...children) {
  const el = Object.assign(document.createElement(tag), props);
  el.append(...children.flat().filter(c => c != null && c !== false));
  return el;
}

const ICONS = {
  play: "M8 5v14l11-7z", pause: "M7 5h4v14H7zM13 5h4v14h-4z",
  prev: "M6 5h2v14H6zM20 5v14l-11-7z", next: "M16 5h2v14h-2zM4 5l11 7-11 7z",
  back: "M15 5l-7 7 7 7", down: "M5 9l7 7 7-7",
  up: "M12 19V5M6 11l6-6 6 6", arrowDown: "M12 5v14M18 13l-6 6-6-6", close: "M6 6l12 12M18 6L6 18",
  home: "M4 11l8-7 8 7v9h-5v-6H9v6H4z", library: "M5 4v16M10 4v16M14 5l5 14", search: "M11 4a7 7 0 1 0 0 14 7 7 0 0 0 0-14zM16 16l5 5",
  more: "M5 12h.01M12 12h.01M19 12h.01",
  gear: "M12 9a3 3 0 1 0 0 6 3 3 0 0 0 0-6zM10.3 3h3.4l.5 2.6 1.6.9 2.5-.9 1.7 3-2 1.7v1.8l2 1.7-1.7 3-2.5-.9-1.6.9-.5 2.6h-3.4l-.5-2.6-1.6-.9-2.5.9-1.7-3 2-1.7v-1.8l-2-1.7 1.7-3 2.5.9 1.6-.9z",
  shuffle: "M3 6h3l10 12h5M3 18h3L16 6h5M18 3l3 3-3 3M18 15l3 3-3 3",
  repeat: "M4 12V9a3 3 0 0 1 3-3h13M17 3l3 3-3 3M20 12v3a3 3 0 0 1-3 3H4M7 21l-3-3 3-3",
  heart: "M12 20s-8-4.8-8-11a4.5 4.5 0 0 1 8-2.8A4.5 4.5 0 0 1 20 9c0 6.2-8 11-8 11z",
  like: "M7 11v9H4v-9zM7 11l4-7c2 0 3 1.5 2.5 3.5L13 10h5.5a2 2 0 0 1 2 2.4l-1.3 6a2 2 0 0 1-2 1.6H7",
  dislike: "M7 13V4H4v9zM7 13l4 7c2 0 3-1.5 2.5-3.5L13 14h5.5a2 2 0 0 0 2-2.4l-1.3-6A2 2 0 0 0 17.2 4H7",
};
const FILLED = new Set(["play", "pause", "prev", "next"]);

function icon(el, name) {
  if (el.dataset.icon === name && el.firstChild) return;
  el.dataset.icon = name;
  const svg = document.createElementNS("http://www.w3.org/2000/svg", "svg");
  svg.setAttribute("viewBox", "0 0 24 24");
  svg.setAttribute("aria-hidden", "true");
  if (FILLED.has(name)) svg.classList.add("filled");
  const path = document.createElementNS("http://www.w3.org/2000/svg", "path");
  path.setAttribute("d", ICONS[name]);
  svg.append(path);
  el.replaceChildren(svg);
}
document.querySelectorAll("[data-icon]").forEach(el => icon(el, el.dataset.icon));

let toastTimer;
function toast(message) {
  $("toast").textContent = message;
  $("toast").hidden = false;
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => ($("toast").hidden = true), 4000);
}

/* ---------- server ---------- */

let auth = store.get("auth");
let offline = !!store.get("offline"); // offline songs: off until turned on in Settings

function url(endpoint, params = {}) {
  const q = new URLSearchParams({ u: auth.u, t: auth.t, s: auth.s, v: "1.16.1", c: "discusweb", f: "json" });
  for (const [k, v] of Object.entries(params)) for (const one of [].concat(v)) q.append(k, one);
  return `${API}/rest/${endpoint}?${q}`;
}

let reachable = true; // false after a request got no usable answer, until one does
async function api(endpoint, params) {
  // a weak signal or Tailscale switched off hangs rather than fails
  const body = await fetch(url(endpoint, params), { signal: AbortSignal.timeout(10000) })
    .then(async res => (res.ok ? (await res.json())["subsonic-response"] : null))
    .catch(() => null);
  reachable = !!body;
  if (!body) throw Object.assign(new Error("Can't reach the server."), { unreachable: true });
  if (body.status === "ok") return body;
  if (body.error?.code === 40) signOut();
  throw new Error(body.error?.message || "The server refused the request.");
}

const cover = (item, size = 300) =>
  item?.coverArt ? saved.coverUrl(item.coverArt) || url("getCoverArt", { id: item.coverArt, size }) : store.get("theme") === "light" ? "note-light.svg" : "note.svg";

/* ---------- likes, dislikes, hearts (docs/likes.md) ---------- */

const marks = { liked: new Set(), disliked: new Set() };
let marking = Promise.resolve(); // one change at a time

async function listsNamed(kind) {
  const all = (await api("getPlaylists")).playlists.playlist || [];
  return all
    .filter(p => p.name === LISTS[kind] && (!p.owner || p.owner.toLowerCase() === auth.u.toLowerCase()))
    .sort((a, b) => (a.id < b.id ? -1 : 1));
}

async function readList(id) {
  return (await api("getPlaylist", { id })).playlist.entry || [];
}

async function readMarks() {
  for (const kind of Object.keys(LISTS)) {
    try {
      const ids = new Set();
      for (const p of await listsNamed(kind)) for (const s of await readList(p.id)) ids.add(s.id);
      marks[kind] = ids;
    } catch {} // keep what was last read; it never counts as empty
  }
  storeMarks();
}
const storeMarks = () => store.set("marks", { liked: [...marks.liked], disliked: [...marks.disliked] });

async function addMark(kind, id) {
  const lists = await listsNamed(kind);
  if (!lists.length) await api("createPlaylist", { name: LISTS[kind], songId: id });
  else if (!(await readList(lists[0].id)).some(s => s.id === id)) await api("updatePlaylist", { playlistId: lists[0].id, songIdToAdd: id });
  marks[kind].add(id);
}

async function removeMark(kind, id) {
  for (const p of await listsNamed(kind)) {
    const at = (await readList(p.id)).flatMap((s, i) => (s.id === id ? [i] : []));
    if (at.length) await api("updatePlaylist", { playlistId: p.id, songIndexToRemove: at });
  }
  marks[kind].delete(id);
}

const stateOf = song =>
  song.starred ? "hearted" : marks.disliked.has(song.id) ? "disliked" : marks.liked.has(song.id) ? "liked" : "none";

async function mark(song, pressed) {
  const now = stateOf(song);
  if (pressed === "hearted") {
    if (now === "hearted") {
      await api("unstar", { id: song.id });
      delete song.starred;
    } else {
      await api("star", { id: song.id });
      song.starred = new Date().toISOString();
    }
    // the heart stands even if taking the marks off fails
    await removeMark("liked", song.id).catch(() => {});
    await removeMark("disliked", song.id).catch(() => {});
    return;
  }
  if (now === "hearted") return;
  if (now !== "none") await removeMark(now, song.id); // old mark off first
  if (now !== pressed) await addMark(pressed, song.id);
}

function press(kind) {
  const song = current();
  if (!song || song.radio) return;
  marking = marking.then(() => mark(song, kind)).catch(e => toast(e.message)).then(() => { saveQueue(); storeMarks(); drawMarks(); });
}

/* ---------- queue and playback ---------- */

let queue = [], order = [], index = -1; // order keeps the unshuffled list
let shuffle = false, repeat = "off", queueIsMix = false, autoDj = false, navDir = 0, prevSongId = null;
let listened = 0, lastTime = 0, lastAt = 0, scrobbled = false;
const current = () => queue[index];
const count = (n, word) => `${n} ${word}${n === 1 ? "" : "s"}`;

const PLAYABLE = {
  mp3: "audio/mpeg", flac: "audio/flac", m4a: "audio/mp4", aac: "audio/aac", wav: "audio/wav",
  opus: 'audio/ogg; codecs="opus"', ogg: 'audio/ogg; codecs="vorbis"',
};
const native = song => !!(PLAYABLE[song.suffix] && audio.canPlayType(PLAYABLE[song.suffix]));
const streamParams = song => (native(song) ? { id: song.id, format: "raw" } : { id: song.id, format: "mp3", maxBitRate: 320 });
const streamUrl = song =>
  song.radio || saved.songUrl(song.id) || url("stream", native(song) ? streamParams(song) : { ...streamParams(song), estimateContentLength: true });

// only what the player reads, and the unshuffled order as positions, so a long queue fits in storage
const KEPT = ["id", "title", "artist", "album", "suffix", "duration", "coverArt", "starred", "size", "albumId", "artistId", "genre", "year", "bitRate", "bitDepth", "samplingRate", "track", "discNumber", "comment", "edition", "userRating", "playCount", "radio"];
const slim = song => Object.fromEntries(KEPT.map(k => [k, song[k]]));

const PULLED_TTL = 24 * 60 * 60 * 1000;
function markPulledToday(song) {
  if (!song) return;
  const now = Date.now();
  const prev = store.get("pulledToday") || {};
  const nextMap = {};
  for (const [k, ts] of Object.entries(prev)) {
    if (typeof ts === "number" && now - ts < PULLED_TTL) nextMap[k] = ts;
  }
  if (song.albumId) nextMap[song.albumId] = now;
  if (song.artist || song.album) nextMap[albumKey(song.artist || "", song.album || "")] = now;
  store.set("pulledToday", nextMap);
}
function saveQueue() {
  const at = new Map(queue.map((song, i) => [song, i]));
  store.set("queue", {
    songs: queue.map(slim),
    order: order.map(song => at.get(song)), index, shuffle, repeat, isMix: queueIsMix, autoDj,
  });
  handOver(1000);
}

// Stays synchronous up to play(): iOS only allows the next song to start on a locked screen that way.
function load(i, start = true, dir = 0) {
  navDir = dir;
  index = i;
  const song = current();
  if (!song) return;
  listened = lastTime = 0;
  scrobbled = false;
  audio.src = streamUrl(song);
  if (start) {
    if (!song.radio) markPulledToday(song);
    audio.play().catch(e => e.name === "NotAllowedError" && toast("Tap play to start."));
    if (!song.radio) api("scrobble", { id: song.id, submission: false }).catch(() => {});
  }
  saveQueue();
  drawSong();
}

function playSongs(songs, at = 0, mix = false) {
  if (!songs.length) return toast("Nothing to play here.");
  queueIsMix = autoDj = false;
  const list = artistIntent() ? originalReleaseOrder(songs) : songs.slice();
  if (artistIntent() && songs[at]) at = Math.max(0, list.indexOf(songs[at]));
  order = list;
  shuffle = mix;
  if (mix) { queue = shuffled(list, stateOf); at = 0; }
  else queue = list.slice();
  $("mini").hidden = false;
  load(at, true, 0);
}

function next(auto = false) {
  let i = nextIndex(index, queue.length, repeat, auto);
  // with no connection, pass over what is not saved
  const cut = offline && (!navigator.onLine || !reachable);
  for (let n = 0; cut && i >= 0 && !saved.songUrl(queue[i].id); n++) {
    i = n < queue.length ? nextIndex(i, queue.length, repeat, false) : -1;
  }
  if (i >= 0) load(i, true, 1);
  else if (auto) load(0, false, 1);
  else audio.currentTime = 0;
}

function prev() {
  if (audio.currentTime > 3 || index <= 0) audio.currentTime = 0;
  else load(index - 1, true, -1);
}

function toggle() {
  if (!current()) return;
  if (audio.paused) audio.play().catch(() => toast("This song can't be played."));
  else audio.pause();
}

function toggleShuffle() {
  shuffle = !shuffle;
  const song = current();
  if (!song) return drawModes();
  if (shuffle) queue = [song, ...shuffled(queue.filter((_, i) => i !== index), stateOf)];
  else queue = order.slice();
  index = Math.max(0, queue.indexOf(song));
  saveQueue();
  drawModes();
  drawQueue();
}

const length = () => (Number.isFinite(audio.duration) && audio.duration) || current()?.duration || 0;

audio.addEventListener("ended", () => {
  if (sleep.at !== "end") return next(true);
  setSleep("");
  const i = nextIndex(index, queue.length, repeat === "one" ? "off" : repeat, false);
  if (i >= 0) load(i, false, 1); // ready for the morning, not playing
});
audio.addEventListener("timeupdate", () => {
  const song = current();
  if (!song) return;
  // a locked phone reports rarely: a long step counts if that much time really passed, a seek does not
  const step = audio.currentTime - lastTime, now = performance.now();
  if (step > 0 && step <= ((now - lastAt) / 1000) * audio.playbackRate + 1) listened += step;
  lastTime = audio.currentTime;
  lastAt = now;
  if (typeof sleep.at === "number" && Date.now() >= sleep.at) { setSleep(""); audio.pause(); toast("Sleep timer: paused."); }
  if (!song.radio) refill();
  if (!song.radio && !scrobbled && listened >= Math.min(240, (song.duration || length()) / 2)) {
    scrobbled = true;
    const time = Date.now();
    api("scrobble", { id: song.id, time, submission: true })
      .catch(e => offline && e.unreachable && store.set("plays", [...(store.get("plays") || []), { id: song.id, time }]));
  }
  if (!$("player").hidden) {
    drawTime();
    if (pane === "lyrics" && lyrics.synced) animate();
  }
});
for (const event of ["play", "pause"]) audio.addEventListener(event, () => drawPlaying());
audio.addEventListener("playing", animate);
audio.addEventListener("play", animate);
for (const event of ["loadedmetadata", "seeked", "play", "pause"]) audio.addEventListener(event, position);
audio.addEventListener("error", () => audio.getAttribute("src") && toast("This song can't be played."));

/* ---------- sleep, speed and songs that follow on ---------- */

const sleep = { at: null, chosen: "" };
function setSleep(v) {
  sleep.chosen = v;
  sleep.at = v === "end" ? "end" : v ? Date.now() + v * 60000 : null;
}
const sleepText = () => (sleep.at === "end" ? "End of song" : sleep.at ? `${Math.max(1, Math.ceil((sleep.at - Date.now()) / 60000))} min left` : "Off");

// the pitch stays (preservesPitch is on by itself); back to normal when the app is closed, as on the PC
function setSpeed(v) {
  audio.defaultPlaybackRate = audio.playbackRate = v;
  position();
}

/**
 * Keep playing and Auto DJ: more songs like the last few. They are fetched before the last song ends, because a locked
 * iPhone only lets the next song start at once.
 */
let refilling = false, refilledFor = null;
async function refill() {
  const left = queue.length - index - 1;
  const due = autoDj ? left < 4 : (store.get("keepPlaying") ?? true) && !left && repeat === "off" && length() - audio.currentTime < 60;
  const song = current();
  if (!due || refilling || refilledFor === song || !navigator.onLine) return;
  refilling = true;
  refilledFor = song;
  const had = queue;
  const seeds = queue.slice(Math.max(0, index - 2), index + 1).filter(s => !s.radio).reverse();
  const picks = await pickMix(seeds, new Set(queue.map(songKey))).catch(() => null);
  refilling = false;
  if (!picks?.length || queue !== had || current() !== song) return;
  enqueue(picks.slice(0, 10), false, true);
}

/* ---------- carry on from another device (docs/queue-handoff.md) ---------- */

let handTimer = 0, handing = Promise.resolve(), handRead = false;
function handOver(wait) {
  clearTimeout(handTimer);
  if (!auth || !handRead || !(store.get("shareQueue") ?? true)) return;
  handTimer = setTimeout(() => {
    if (audio.paused && !listened) return; // a queue only brought back at the start is not news
    const what = handoffSave(queue, index, audio.currentTime);
    if (!what) return;
    const body = new URLSearchParams({ u: auth.u, t: auth.t, s: auth.s, v: "1.16.1", c: CLIENT, f: "json", current: what.ids[what.index], position: what.position });
    for (const id of what.ids) body.append("id", id);
    handing = handing.then(() => fetch(`${API}/rest/savePlayQueue`, { method: "POST", body, keepalive: body.toString().length < 60000 })).catch(() => {});
  }, wait);
}
setInterval(() => !audio.paused && handOver(0), 20000);
audio.addEventListener("pause", () => handOver(1000));

let answered = () => {};
// playing something else here is an answer too, as on the phone
audio.addEventListener("play", () => $("handoff").hidden || answered());
async function readHandoff() {
  if (!auth || !(store.get("shareQueue") ?? true)) return;
  const saved = (await ask("getPlayQueue"))?.playQueue;
  handRead = true;
  if (!audio.paused) return;
  const offer = handoffOffer(saved, { answered: store.get("handoffAnswered"), song: current(), position: audio.currentTime });
  const bar = $("handoff");
  bar.hidden = !offer;
  if (!offer) return;
  const done = answered = () => { store.set("handoffAnswered", offer.changed); bar.hidden = true; };
  bar.replaceChildren(
    h("span", {}, h("b", {}, offer.songs[offer.index].title), h("small", {}, `Continue from ${offer.from}`)),
    h("button", { className: "primary", onclick: () => {
      done();
      playSongs(offer.songs, offer.index);
      audio.addEventListener("loadedmetadata", () => { audio.currentTime = offer.position; }, { once: true });
    } }, "Continue"),
    h("button", { className: "quiet", onclick: done }, "Dismiss"));
}
document.addEventListener("visibilitychange", () => !document.hidden && audio.paused && readHandoff());

/* ---------- mixes (mix.js picks; here the songs are gathered) ---------- */

// an extra question: slow or refused, it costs only its songs, and does not count the server as unreachable
const ask = (endpoint, params) => fetch(url(endpoint, params), { signal: AbortSignal.timeout(8000) })
  .then(async res => (res.ok ? (await res.json())["subsonic-response"] : null))
  .then(body => (body?.status === "ok" ? body : null))
  .catch(() => null);

const distinct = (list, n) => [...new Set(list.filter(Boolean))].slice(0, n);
const hoursSince = song => (song.played ? (Date.now() - Date.parse(song.played)) / 3.6e6 : Infinity);
const TASTE = { disliked: 0, none: 1, liked: 2, hearted: 3 };

/** Gathers candidates and picks; null when the server could not be asked at all. */
async function pickMix(seeds, exclude) {
  // the first song and a sample of the rest (Disctop's MostSeeds): a long playlist would stall the phone
  if (seeds.length > 50) seeds = [seeds[0], ...seeds.slice(1).sort(() => Math.random() - 0.5).slice(0, 49)];
  // a queue kept by an older version, or a saved song, has no genre or year
  const full = await Promise.all(seeds.slice(0, 8).map(async s => (s.genre && s.year ? s : { ...s, ...(await ask("getSong", { id: s.id }))?.song })));
  seeds = [...full, ...seeds.slice(8)];
  const words = new Set(seeds.flatMap(s => [...genreWords(s.genre)]));
  const genres = words.size ? ((await ask("getGenres"))?.genres.genre || [])
    .map(g => ({ name: g.value, shared: [...genreWords(g.value)].filter(w => words.has(w)).length, count: g.songCount }))
    .filter(g => g.shared).sort((a, b) => b.shared - a.shared || b.count - a.count).slice(0, 5) : [];
  const artists = distinct(seeds.map(s => s.artist), 3);
  const answers = await Promise.all([
    ...distinct(seeds.map(s => s.artistId), 3).map(id => ask("getSimilarSongs2", { id, count: SIZE }).then(r => r && { similar: r.similarSongs2.song || [] })),
    ...artists.map(query => ask("search3", { query, songCount: SIZE, albumCount: 0, artistCount: 0 }).then(r => r && { songs: (r.searchResult3.song || []).filter(s => normalize(s.artist) === normalize(query)) })),
    ...genres.map(g => ask("getSongsByGenre", { genre: g.name, count: 200 }).then(r => r && { songs: r.songsByGenre.song || [] })),
    ask("getStarred2").then(r => r && { songs: r.starred2.song || [] }),
    ask("getRandomSongs", { size: 500 }).then(r => r && { songs: r.randomSongs.song || [] }),
  ]);
  if (!answers.some(Boolean)) return null;
  const similar = answers.flatMap(a => a?.similar || []);
  const candidates = [...similar, ...answers.flatMap(a => a?.songs || [])];
  return buildMix({
    seeds, candidates, exclude,
    similar: new Set(similar.map(songKey)),
    taste: s => TASTE[stateOf(s)],
    heard: hoursSince,
    count: SIZE - 1,
  });
}

let mixRun = 0;
/**
 * Plays one of the seeds at once (iOS only allows that during the tap) and lines the mix up behind it.
 * An album or playlist (`skipSeeds`) is mixed into other songs, not played again.
 */
async function startMix(seeds, name, skipSeeds = false) {
  if (!seeds.length) return toast("Nothing to mix from.");
  const run = ++mixRun;
  const first = skipSeeds ? seeds[Math.floor(Math.random() * seeds.length)] : seeds[0];
  if (!current()) playSongs([{ ...first }]);
  else if (current().id !== first.id) { enqueue([first], true, true); load(index + 1, true, 1); }
  else if (audio.paused) audio.play().catch(() => {});
  queueIsMix = true;
  saveQueue();
  drawDeck();
  drawLook();
  const at = current(), had = queue, length = queue.length;
  let ended = false;
  const over = () => (ended = true);
  audio.addEventListener("ended", over, { once: true });
  toast(`Making a mix from ${name}…`);
  const exclude = new Set((skipSeeds ? seeds : [first]).map(songKey));
  const picks = await pickMix([first, ...seeds.filter(s => s !== first)], exclude).catch(() => null);
  audio.removeEventListener("ended", over);
  // something else was played or queued meanwhile: leave it alone
  if (run !== mixRun || current() !== at || queue !== had || queue.length !== length) return;
  if (!picks) return toast("Can't reach the server, so there is no mix.");
  if (!picks.length) return toast(`Nothing in your library is close to ${name}. Songs with a genre tag mix best.`);
  queue = [...queue.slice(0, index + 1), ...picks];
  order = queue.slice();
  shuffle = false;
  saveQueue();
  drawModes();
  drawQueue();
  toast(picks.length < 10 ? `Mix from ${name}: only ${count(picks.length, "song")} close to it.` : `Playing a mix from ${name}.`);
  if (ended && audio.paused) load(index + 1); // the first song was over before the rest arrived
}

// the mixes on Home, from what the server remembers of plays
const HOME_MIXES = [
  ["Most played", "Nothing has been played yet.", async () => {
    const albums = await albumList({ type: "frequent", size: 20 });
    const songs = (await Promise.all(albums.map(a => api("getAlbum", { id: a.id })))).flatMap(r => r.album.song || []);
    return songs.filter(s => s.playCount).sort((a, b) => b.playCount - a.playCount);
  }],
  ["Favorites you haven't heard lately", "Every favorite has been played in the last 30 days, or you have none yet.", async () =>
    shuffled(((await api("getStarred2")).starred2.song || []).filter(s => hoursSince(s) > 24 * 30), stateOf)],
  ["Songs you haven't played", "No unplayed songs turned up. Try again for another draw.", async () =>
    ((await api("getRandomSongs", { size: 500 })).randomSongs.song || []).filter(s => !s.playCount)],
];

async function homeMix(name, nothing, gather) {
  if (audio.paused) audio.load(); // as in shuffleAll
  const run = ++mixRun;
  toast(`Making "${name}"…`);
  try {
    await readMarks();
    const songs = (await gather()).filter(s => stateOf(s) !== "disliked").slice(0, SIZE);
    if (run !== mixRun) return;
    if (!songs.length) return toast(nothing);
    playSongs(songs);
    toast(`Playing ${name}: ${count(songs.length, "song")}.`);
  } catch (e) { toast(e.message); }
}

/* ---------- lock screen ---------- */

const session = navigator.mediaSession;
if (navigator.audioSession) navigator.audioSession.type = "playback";

function position() {
  const duration = length();
  if (!session?.setPositionState || !duration) return;
  try { session.setPositionState({ duration, position: Math.min(audio.currentTime, duration), playbackRate: audio.playbackRate }); } catch {}
}

if (session) {
  // no seekbackward/seekforward: iOS would show them in place of previous and next
  const actions = {
    play: () => audio.play().catch(() => {}), pause: () => audio.pause(),
    previoustrack: prev, nexttrack: () => next(),
    seekto: e => { audio.currentTime = e.seekTime; },
  };
  for (const [name, fn] of Object.entries(actions)) try { session.setActionHandler(name, fn); } catch {}
}

/* ---------- player screen ---------- */

let pane = "cover", lyrics = { synced: false, lines: [] }, lyricsFor = null, activeLine = -2, frame = 0;

function drawSong() {
  const song = current();
  if (!song) return;
  const changed = prevSongId !== null && prevSongId !== song.id;
  prevSongId = song.id;
  const dir = navDir;
  navDir = 0;
  $("mini").hidden = false;
  $("miniTitle").textContent = $("nowTitle").textContent = song.title;
  $("miniArtist").textContent = $("nowArtist").textContent = song.artist || "";
  $("miniCover").src = cover(song, 100);
  $("bigCover").src = cover(song, 800);
  drawDeck();
  drawLook();
  if (changed && !calm() && !$("player").hidden) {
    const swapEase = "cubic-bezier(0.22, 1, 0.36, 1)";
    const textSlide = [{ transform: `translate3d(${dir * 20}px, 0, 0)`, opacity: 0 }, { transform: "translate3d(0, 0, 0)", opacity: 1 }];
    $("nowTitle").animate(textSlide, { duration: 400, easing: swapEase });
    $("nowArtist").animate(textSlide, { duration: 430, easing: swapEase });
    if (analogOn()) deck.swap(dir);
    else $("bigCover").animate(
      [{ transform: `translate3d(${dir * 28}px, 0, 0) scale(0.97)`, opacity: 0 }, { transform: "translate3d(0, 0, 0) scale(1)", opacity: 1 }],
      { duration: 420, easing: swapEase },
    );
  }
  document.title = `${song.title} · Discus`;
  if (session && window.MediaMetadata) session.metadata = new MediaMetadata({
    title: song.title, artist: song.artist || "", album: song.album || "",
    artwork: [{ src: song.coverArt ? cover(song, 512) : "icon-512.png", sizes: "512x512" }],
  });
  drawMarks();
  drawModes();
  drawPlaying();
  drawTime();
  drawQueue();
  if (pane === "lyrics" && !$("player").hidden) loadLyrics();
  document.querySelectorAll("main [data-song]").forEach(el => el.classList.toggle("now", el.dataset.song === song.id));
}

function drawPlaying() {
  const playing = !audio.paused;
  for (const el of [$("play"), $("miniPlay")]) {
    icon(el, playing ? "pause" : "play");
    el.setAttribute("aria-label", playing ? "Pause" : "Play");
  }
  if (session) session.playbackState = playing ? "playing" : "paused";
  $("player").classList.toggle("playing", playing);
  deck.playing(playing);
  viz.setPlaying(playing);
  $("aura").classList.toggle("playing", playing);
  animate();
}

function drawMarks() {
  const song = current();
  const state = song ? stateOf(song) : "none";
  for (const [id, value] of [["heart", "hearted"], ["like", "liked"], ["dislike", "disliked"]]) {
    $(id).setAttribute("aria-pressed", state === value);
    if (id !== "heart") $(id).disabled = state === "hearted";
  }
}

function drawModes() {
  $("shuffle").setAttribute("aria-pressed", shuffle);
  $("repeat").setAttribute("aria-pressed", repeat !== "off");
  $("repeat").setAttribute("aria-label", `Repeat ${repeat}`);
  $("repeat").classList.toggle("one", repeat === "one");
}

let seeking = false;
function drawTime() {
  const duration = length();
  if (!seeking) {
    $("seek").max = duration || 1;
    $("seek").value = audio.currentTime;
    $("pos").textContent = fmt(audio.currentTime);
  }
  $("len").textContent = fmt(duration);
  deck.progress(duration ? $("seek").value / duration : 0);
  $("seekbox").style.setProperty("--p", `${duration ? ($("seek").value / duration) * 100 : 0}%`);
}

/* ---------- the Complex look: audio-reactive visualizers, album-art harmony, stylized deck, and format ---------- */

const viz = createVisualizer($("viz"), audio, () => levelsAt(sounds.of(current()?.id), audio.currentTime));
const lookMode = () => store.get("look") === "complex" ? "complex" : "simple";
const reduced = () => !!store.get("reduced");
const vizMode = () => chosen(VISUALIZERS, store.get("viz"), "grooves");
const vizIntensity = () => chosen(INTENSITIES, store.get("vizIntensity"), "balanced");
const vizQuality = () => chosen(VIZ_QUALITIES, store.get("vizQuality"), "rich");
const accentMode = () => chosen(ACCENTS, store.get("accent"), "album");
const coverStyle = () => chosen(COVER_STYLES, store.get("coverStyle"), "disc");
const deckStyle = () => chosen(DECK_STYLES, store.get("deckStyle"), "glass");
/** Analog belongs to Complex mode on every device. */
const analogOn = () => lookMode() === "complex" && !!store.get("analog");
const artistIntent = () => !!store.get("artistIntent");
function setArtistIntent(on) {
  store.set("artistIntent", !!on);
  if (on && order.length) {
    const song = current();
    order = originalReleaseOrder(order);
    if (shuffle) {
      shuffle = false;
      queue = order.slice();
      index = song ? Math.max(0, queue.indexOf(song)) : 0;
      saveQueue();
      drawModes();
      drawQueue();
    }
  }
  drawLook();
}

// each colour is lifted until it shows on black; its hue stays (Disctop's ScreenVisuals)
function lift(r, g, b) {
  const top = Math.max(r, g, b);
  const k = top >= 170 ? 1 : top < 8 ? 0 : 170 / top;
  return k ? [r * k | 0, g * k | 0, b * k | 0] : [170, 170, 170];
}

function colours(image) {
  try {
    const canvas = Object.assign(document.createElement("canvas"), { width: 2, height: 2 });
    const ctx = canvas.getContext("2d", { willReadFrequently: true });
    ctx.drawImage(image, 0, 0, 2, 2);
    const data = ctx.getImageData(0, 0, 2, 2).data;
    return [0, 4, 8, 12].map(i => lift(data[i], data[i + 1], data[i + 2]));
  } catch { return null; }
}

let tinted = "";
function applyLookColors(palette) {
  if (!palette) return;
  palette.forEach((rgb, i) => {
    const val = rgb.join(" ");
    $("aura").style.setProperty(`--c${i + 1}`, val);
    $("player").style.setProperty(`--c${i + 1}`, val);
  });
  viz.setPalette(palette);
}

// the next style every 20 s, as in every Discus; "off" stays off
setInterval(() => {
  if (!store.get("vizAuto") || $("viz").hidden || $("player").hidden || document.hidden || audio.paused) return;
  const styles = VISUALIZERS.map(([v]) => v).filter(v => v !== "off");
  store.set("viz", styles[(styles.indexOf(vizMode()) + 1) % styles.length]);
  drawLook();
}, 20000);

function drawLook() {
  const song = current(), complex = lookMode() === "complex", mode = vizMode();
  const player = $("player");
  player.dataset.look = complex ? "complex" : "simple";
  player.dataset.deck = complex ? deckStyle() : "classic";
  player.dataset.cover = complex ? coverStyle() : "plain";
  player.dataset.accent = complex && accentMode() === "album" ? "album" : "fixed";
  player.toggleAttribute("data-reduced", reduced());
  drawWave();
  const showComplex = complex && !!song;
  const intentOn = artistIntent() && !!song;
  $("aura").hidden = !showComplex;
  $("coverGlow").hidden = !showComplex || coverStyle() === "framed" || reduced();
  $("badge").hidden = !(showComplex || intentOn || (song && songLabels(song).length));
  const drawn = showComplex && mode !== "off" && !reduced();
  $("viz").hidden = !drawn;
  viz.setMode(mode);
  viz.setIntensity(vizIntensity());
  viz.setQuality(vizQuality());
  viz.setActive(drawn && !player.hidden);
  if (!song) return;
  const labels = song ? songLabels(song) : [];
  const era = showComplex && eraAnalog() && analogOn() ? eraMachine(song, { isMix: queueIsMix }).eraLabel : "";
  $("badge").textContent = [
    ...labels,
    intentOn && "Artist's Intent",
    era,
    showComplex && song.suffix?.toUpperCase(),
    showComplex && detail(song),
  ].filter(Boolean).join(" · ");
  if (!showComplex) return;
  listen();
  const source = cover(song, 100);
  if (source === tinted) return;
  tinted = source;
  const image = new Image();
  image.onload = () => tinted === source && applyLookColors(colours(image));
  image.src = source;
}

/* ---------- analog mode: a machine instead of the cover ---------- */

const deck = createDeck($("stage"), { prev: () => prev(), toggle: () => toggle(), next: () => next() });
const machine = () => store.get("machine") || "vinyl";
const eraAnalog = () => !!store.get("eraAnalog");
function resolvedDeck(song) {
  if (eraAnalog() && song) return eraMachine(song, { isMix: queueIsMix });
  return { machine: machine(), burned: false, eraLabel: "" };
}
function drawDeck() {
  const on = analogOn(), song = current();
  $("bigCover").hidden = on;
  $("stage").hidden = !on;
  if (on && song) {
    const { machine: m, burned } = resolvedDeck(song);
    deck.show(m, song, cover(song, 400), { finish: store.get("finish"), record: store.get("record"), burned });
  }
}

function redrawPlayer() { drawDeck(); drawLook(); drawTime(); drawPlaying(); }

function setLook(v) {
  store.set("look", v);
  applyAccent();
  redrawPlayer();
  if (lyricsFor) { lyricsFor = null; if (pane === "lyrics" && !$("player").hidden) loadLyrics(); } // its lines are built per mode
}

const accentsNow = () => ACCENTS.filter(([id]) => id !== "album" || lookMode() === "complex");

/** One fixed colour for the whole app; "From the cover" is left to the player in Complex. */
function applyAccent() {
  const hex = ACCENTS.find(([id]) => id === accentMode())?.[2], root = document.documentElement.style;
  root.removeProperty("--accent");
  root.removeProperty("--on-accent");
  if (!hex) return;
  let rgb = [1, 3, 5].map(i => parseInt(hex.slice(i, i + 2), 16));
  if (store.get("theme") !== "light") rgb = rgb.map(v => Math.round(v + (255 - v) * 0.35)); // readable on black
  const bright = (rgb[0] * 299 + rgb[1] * 587 + rgb[2] * 114) / 1000;
  root.setProperty("--accent", `rgb(${rgb.join(" ")})`);
  root.setProperty("--on-accent", bright > 140 ? "#141311" : "#fff");
}

/* ---------- what the song sounds like: the visualizer and the seek bar ---------- */

const sounds = createSound(song => saved.songUrl(song.id) || url("stream", { id: song.id, format: "mp3", maxBitRate: 32 }));
let waveOf = "";

/** The waveform is a mask over the seek bar's own colours, so moving along costs nothing. */
function drawWave() {
  const song = current(), box = $("wave"), on = lookMode() === "complex" && !!song;
  $("seekbox").classList.toggle("waved", on);
  if (!on) return;
  const sound = sounds.of(song.id), key = `${song.id}|${!!sound}`;
  if (key === waveOf) return;
  waveOf = key;
  const bars = sound?.peaks || placeholder(song.id);
  const canvas = Object.assign(document.createElement("canvas"), { width: bars.length * 6, height: 80 });
  const ctx = canvas.getContext("2d");
  bars.forEach((v, i) => { const tall = Math.max(5, v * 76); ctx.fillRect(i * 6 + 1, 40 - tall / 2, 4, tall); });
  canvas.toBlob(blob => {
    if (!blob || waveOf !== key) return;
    const at = URL.createObjectURL(blob);
    const image = `url("${at}")`;
    if (box.dataset.at) URL.revokeObjectURL(box.dataset.at);
    box.dataset.at = at;
    box.style.maskImage = box.style.webkitMaskImage = image;
  });
}

// after the song has started, so its own loading comes first; only while it can be seen
let listenTimer = 0;
function listen() {
  clearTimeout(listenTimer);
  const song = current();
  if (!song || lookMode() !== "complex" || $("player").hidden || document.hidden || sounds.of(song.id)) return;
  listenTimer = setTimeout(() => sounds.read(song).then(sound => sound && current()?.id === song.id && drawWave()), 1500);
}

function openMenu() {
  const song = current();
  const complex = lookMode() === "complex";
  const box = h("input", { type: "checkbox", checked: !!store.get("analog"), onchange: () => { store.set("analog", box.checked); redrawPlayer(); openMenu(); } });
  const eraBox = h("input", {
    type: "checkbox", checked: eraAnalog(),
    onchange: () => {
      store.set("eraAnalog", eraBox.checked);
      redrawPlayer();
    },
  });
  const intentBox = h("input", {
    type: "checkbox", checked: artistIntent(),
    onchange: () => setArtistIntent(intentBox.checked),
  });
  const go = (text, hash) => h("button", { className: "item", onclick: () => { menu.close(); showPlayer(false); location.hash = hash; } }, text);
  const pickRow = (label, options, value, onPick) => {
    const sel = h("select", { onchange: () => onPick(sel.value) },
      options.map(([v, name]) => h("option", { value: v, selected: v === value }, name)));
    return h("label", { className: "item" }, h("span", {}, label), sel);
  };
  const menu = $("menu");
  menu.replaceChildren(...[
    segment("Look", [["simple", "Simple"], ["complex", "Complex"]], lookMode(), v => { setLook(v); openMenu(); }),
    complex && h("label", { className: "item" }, h("span", {}, "Analog"), box),
    complex && box.checked && segment("Machine", MACHINES, machine(), v => {
      store.set("machine", v);
      store.set("eraAnalog", false);
      eraBox.checked = false;
      redrawPlayer();
    }),
    complex && box.checked && h("label", { className: "item" }, h("span", {}, "Era-dependent analog"), eraBox),
    complex && pickRow("Visualizer", VISUALIZERS, vizMode(), v => { store.set("viz", v); drawLook(); }),
    complex && segment("Reactivity", INTENSITIES, vizIntensity(), v => { store.set("vizIntensity", v); drawLook(); }),
    complex && !box.checked && segment("Cover style", COVER_STYLES, coverStyle(), v => { store.set("coverStyle", v); drawLook(); }),
    pickRow("Accent", accentsNow(), accentMode() === "album" && !complex ? "copper" : accentMode(), v => { store.set("accent", v); applyAccent(); drawLook(); }),
    h("label", { className: "item" }, h("span", {}, "Artist's Intent"), intentBox),
    song && lyricTimingRow(song, "item lyric-menu-row"),
    song && !song.radio && pickRow("Speed", SPEEDS.map(v => [String(v), `${v}×`]), String(audio.playbackRate), v => setSpeed(Number(v))),
    song && pickRow(`Sleep timer${sleep.at ? ` · ${sleepText()}` : ""}`, SLEEPS, sleep.chosen, v => { setSleep(v); openMenu(); }),
    song && h("button", { className: "item", onclick: () => { menu.close(); full(complex && !analogOn() && vizMode() !== "off" && !reduced() ? "visual" : "stage"); } }, "Full screen"),
    song && !song.radio && menuAction("Rate…", () => rateMenu(song), song.userRating ? RATING[song.userRating] : ""),
    song && !song.radio && h("button", { className: "item", onclick: () => { menu.close(); startAutoDj(song); } }, autoDj ? "Restart Auto DJ from this song" : "Start Auto DJ"),
    song && h("button", { className: "item", onclick: () => openPlaylistPicker(song) }, "Add to playlist…"),
    song && h("button", { className: "item", onclick: () => { menu.close(); startMix([song], song.title); } }, "Start a mix from this song"),
    song?.albumId && go("Go to album", `#album/${encodeURIComponent(song.albumId)}`),
    song?.artistId && go("Go to artist", `#artist/${encodeURIComponent(song.artistId)}`),
    h("button", { className: "item", onclick: () => menu.close() }, "Done"),
  ].filter(Boolean));
  if (!menu.open) menu.showModal();
}

/* ---------- hold a song or an album for its menu ---------- */

const menuButton = (text, run, note) => h("button", { className: "item", onclick: () => { $("menu").close(); run(); } },
  h("span", {}, text), note ? h("small", {}, note) : null);
const menuAction = (text, run, note) => h("button", { className: "item", onclick: () => run() },
  h("span", {}, text), note ? h("small", {}, note) : null);
const goTo = hash => { showPlayer(false); location.hash = hash; };

function showMenu(title, items) {
  $("menu").replaceChildren(h("p", { className: "menu-title" }, h("b", {}, title)), ...items.filter(Boolean), menuButton("Done", () => {}));
  if (!$("menu").open) $("menu").showModal();
}

function showNewPlaylistForm(song, onBack) {
  const input = h("input", { type: "text", placeholder: "Playlist name", required: true, autocapitalize: "sentences" });
  const submit = h("button", { type: "submit", className: "primary" }, "Create & add");
  const err = h("p", { className: "menu-error", role: "alert" });
  const form = h("form", {
    className: "menu-form",
    onsubmit: async e => {
      e.preventDefault();
      const name = input.value.trim();
      if (!name) return;
      submit.disabled = true;
      err.textContent = "";
      try {
        await api("createPlaylist", { name, songId: song.id });
        seen.delete("#playlists");
        $("menu").close();
        toast(`Added to “${name}”.`);
      } catch (ex) {
        err.textContent = ex.message;
        submit.disabled = false;
      }
    },
  }, input, submit, err);
  $("menu").replaceChildren(
    h("p", { className: "menu-title" }, h("b", {}, "New playlist")),
    form,
    menuAction("Back", onBack),
    menuButton("Cancel", () => {}),
  );
  if (!$("menu").open) $("menu").showModal();
  input.focus();
}

function playlistMenu(p) {
  const again = () => { seen.delete("#playlists"); route(true); };
  const attempt = async (what, then) => { try { await what(); then(); } catch (e) { toast(e.message); } };
  showMenu(p.name, [
    menuAction("Rename…", () => {
      const input = h("input", { type: "text", value: p.name, required: true });
      $("menu").replaceChildren(h("p", { className: "menu-title" }, h("b", {}, "Rename playlist")),
        h("form", { className: "menu-form", onsubmit: e => {
          e.preventDefault();
          const name = input.value.trim();
          if (name) attempt(() => api("updatePlaylist", { playlistId: p.id, name }), () => { $("menu").close(); again(); });
        } }, input, h("button", { className: "primary" }, "Rename")),
        menuButton("Cancel", () => {}));
      input.select();
    }),
    p.entry?.length > 0 && menuButton("Move or remove songs…", () => { location.hash = `#arrange/${encodeURIComponent(p.id)}`; }),
    menuButton("Delete…", () => confirm(`Delete the playlist “${p.name}”? Its songs stay in the library.`)
      && attempt(() => api("deletePlaylist", { id: p.id }), () => { seen.delete("#playlists"); location.hash = "#playlists"; })),
  ]);
}

async function openPlaylistPicker(song) {
  const menu = $("menu");
  menu.replaceChildren(
    h("p", { className: "menu-title" }, h("b", {}, `Add “${song.title}” to playlist`)),
    h("p", { className: "menu-note muted" }, "Loading playlists…"),
    menuButton("Cancel", () => {}),
  );
  if (!menu.open) menu.showModal();
  let lists;
  try {
    lists = ((await api("getPlaylists")).playlists.playlist || [])
      .filter(p => !isOwnList(p.name))
      .sort((a, b) => (a.name || "").localeCompare(b.name || "", undefined, { sensitivity: "base" }));
  } catch (e) {
    menu.close();
    return toast(e.message);
  }
  if (!menu.open) return;
  const reopen = () => openPlaylistPicker(song);
  menu.replaceChildren(
    h("p", { className: "menu-title" }, h("b", {}, `Add “${song.title}” to playlist`)),
    menuAction("+ New playlist", () => showNewPlaylistForm(song, reopen)),
    ...(lists.length
      ? lists.map(p => menuButton(p.name, async () => {
          try {
            await api("updatePlaylist", { playlistId: p.id, songIdToAdd: song.id });
            seen.delete("#playlists");
            seen.delete(`#playlist/${encodeURIComponent(p.id)}`);
            toast(`Added to “${p.name}”.`);
          } catch (e) {
            toast(e.message);
          }
        }, count(p.songCount || 0, "song")))
      : [h("p", { className: "menu-note muted" }, "No playlists yet. Tap “+ New playlist” above.")]),
    menuButton("Done", () => {}),
  );
}

const RATING = ["No rating", "1 star", "2 stars", "3 stars", "4 stars", "5 stars"];
function rateMenu(song) {
  showMenu(`Rate “${song.title}”`, [5, 4, 3, 2, 1, 0].map(n => menuButton(RATING[n], async () => {
    try {
      await api("setRating", { id: song.id, rating: n });
      for (const s of [song, ...queue]) if (s.id === song.id) s.userRating = n;
      saveQueue();
      toast(n ? `Rated ${RATING[n]}.` : "Rating removed.");
    } catch (e) { toast(e.message); }
  }, (song.userRating || 0) === n ? "✓" : "")));
}

/** The rest of the queue moves towards a song, or away from it. */
async function steer(song, more) {
  const at = current(), had = queue, before = queue.slice(0, index + 1), coming = queue.slice(index + 1);
  const stay = more ? [] : lessLike(coming, song);
  const exclude = new Set([...before, ...coming, song].map(songKey));
  toast(more ? `Looking for songs like ${song.title}…` : `Moving away from ${song.title}…`);
  const picks = more || stay.length < 10 ? await pickMix([more ? song : before.at(-1)], exclude).catch(() => null) : [];
  if (current() !== at || queue !== had) return;
  if (!picks) return toast("Can't reach the server.");
  const added = more ? picks : lessLike(picks, song);
  if (more && !added.length) return toast("Your library has too few other songs for that, so the mix stays.");
  queue = [...before, ...stay, ...added].slice(0, before.length + SIZE);
  order = queue.slice();
  shuffle = false;
  saveQueue();
  drawModes();
  drawQueue();
  toast(more ? `The rest is now closer to ${song.title}.` : `The rest now moves away from ${song.title}.`);
}

async function startAutoDj(song) {
  if (current()?.id !== song.id) playSongs([{ ...song }]);
  autoDj = true;
  queueIsMix = true;
  queue = queue.slice(0, index + 1);
  order = queue.slice();
  refilledFor = null;
  saveQueue();
  toast(`Auto DJ from ${song.title}.`);
  refill();
}

const songExtras = song => song.radio ? [] : [
  menuAction("Rate…", () => rateMenu(song), song.userRating ? RATING[song.userRating] : ""),
  menuButton("Start Auto DJ", () => startAutoDj(song)),
];

/** A web page cannot burn: the songs wait on the server until Disctop, signed in as the same person, opens them in its burn window. */
async function askBurn(name, songs) {
  try {
    const all = (await api("getPlaylists")).playlists.playlist || [], same = all.find(p => p.name === BURN + name);
    if (same) await api("deletePlaylist", { id: same.id });
    await api("createPlaylist", { name: BURN + name, songId: songs.map(s => s.id) });
    toast("Waiting for Disctop. It asks the next time you open it on the PC.");
  } catch (e) { toast(e.message); }
}

function songMenu(song) {
  showMenu(song.title, [
    menuButton("Play next", () => enqueue([song], true)),
    menuButton("Add to queue", () => enqueue([song], false)),
    menuAction("Add to playlist…", () => openPlaylistPicker(song)),
    menuButton("Start a mix", () => startMix([song], song.title)),
    ...songExtras(song),
    song.albumId && menuButton("Go to album", () => goTo(`#album/${encodeURIComponent(song.albumId)}`)),
    song.artistId && menuButton("Go to artist", () => goTo(`#artist/${encodeURIComponent(song.artistId)}`)),
  ]);
}

function moveQueueItem(from, to) {
  if (from < 0 || from >= queue.length || to < 0 || to >= queue.length || from === to) return;
  const [item] = queue.splice(from, 1);
  queue.splice(to, 0, item);
  if (from === index) index = to;
  else if (from < index && to >= index) index--;
  else if (from > index && to <= index) index++;
  if (!shuffle) order = queue.slice();
  saveQueue();
  drawQueue(false);
}

function removeQueueItem(at) {
  if (at < 0 || at >= queue.length) return;
  const [removed] = queue.splice(at, 1);
  const oi = order.indexOf(removed);
  if (oi >= 0) order.splice(oi, 1);
  if (!queue.length) {
    index = -1;
    audio.pause();
    audio.removeAttribute("src");
    $("mini").hidden = true;
    showPlayer(false);
    saveQueue();
    return;
  }
  if (at < index) index--;
  else if (at === index) {
    index = Math.min(index, queue.length - 1);
    load(index, !audio.paused, 0);
  }
  saveQueue();
  drawQueue(false);
}

function clearUpcoming() {
  if (index < 0 || queue.length <= index + 1) return;
  const removed = new Set(queue.slice(index + 1));
  queue = queue.slice(0, index + 1);
  order = order.filter(s => !removed.has(s));
  saveQueue();
  drawQueue(false);
  toast("Cleared upcoming songs.");
}

function queueMenu(at) {
  const song = queue[at];
  if (!song) return;
  showMenu(song.title, [
    at > index + 1 && menuButton("Move to top (play next)", () => moveQueueItem(at, index + 1)),
    at < index && menuButton("Move to play next", () => moveQueueItem(at, index)),
    at > 0 && menuButton("Move up", () => moveQueueItem(at, at - 1)),
    at < queue.length - 1 && menuButton("Move down", () => moveQueueItem(at, at + 1)),
    menuAction("Add to playlist…", () => openPlaylistPicker(song)),
    menuButton("Start a mix", () => startMix([song], song.title)),
    ...songExtras(song),
    song.albumId && menuButton("Go to album", () => goTo(`#album/${encodeURIComponent(song.albumId)}`)),
    song.artistId && menuButton("Go to artist", () => goTo(`#artist/${encodeURIComponent(song.artistId)}`)),
    queueIsMix && menuButton("More like this", () => steer(song, true)),
    queueIsMix && menuButton("Less like this", () => steer(song, false)),
    menuButton("Remove from queue", () => removeQueueItem(at)),
  ]);
}

// copies, so that the same song can be in the queue twice
function enqueue(songs, next, quiet) {
  if (!songs.length) return toast("Nothing to add.");
  const copies = songs.map(s => ({ ...s }));
  if (!current()) return playSongs(copies);
  if (next) {
    order.splice(order.indexOf(current()) + 1, 0, ...copies);
    queue.splice(index + 1, 0, ...copies);
  } else {
    order.push(...copies);
    queue.push(...copies);
  }
  saveQueue();
  drawQueue();
  if (quiet) return;
  if (songs.length === 1) toast(next ? "Plays next." : "Added to the queue.");
  else toast(`${count(songs.length, "song")} ${next ? "play next" : "added to the queue"}.`);
}

// `adding` leaves a paused song where it is: nothing new starts, so nothing needs unlocking
async function albumSongs(id, then, adding) {
  if (audio.paused && !(adding && current())) audio.load(); // as in shuffleAll
  try { then((await api("getAlbum", { id })).album.song || []); }
  catch (e) { toast(e.message); }
}

function itemMenu(el) {
  if (el.menu) return el.menu(); // a disc of the collection
  if (el.song) return songMenu(el.song);
  const id = decodeURIComponent(el.hash.slice("#album/".length));
  const name = el.querySelector("b")?.textContent || "Album";
  showMenu(name, [
    menuButton("Play", () => albumSongs(id, songs => playSongs(songs))),
    menuButton("Shuffle", () => albumSongs(id, songs => playSongs(songs, 0, true))),
    menuButton("Add to queue", () => albumSongs(id, songs => enqueue(songs, false), true)),
    menuButton("Start a mix", () => albumSongs(id, songs => startMix(songs, name, true))),
  ]);
}

// iOS sends no contextmenu for a finger held still, so it is timed here
{
  let timer = 0, from = null, held = false;
  const itemOf = e => {
    if (e.target.closest?.(".row-more, .q-acts")) return null;
    const el = e.target.closest?.('.songs button.song-play, a[href^="#album/"], button.disc');
    return el && !el.closest(".marking") ? el : null;
  };
  const cancel = () => clearTimeout(timer);
  const fire = el => { cancel(); if (!$("menu").open) itemMenu(el); };
  document.addEventListener("pointerdown", e => {
    held = false;
    cancel();
    const el = itemOf(e);
    if (!el || e.button) return;
    from = [e.clientX, e.clientY];
    timer = setTimeout(() => { held = true; fire(el); }, 500);
  });
  document.addEventListener("pointermove", e => from && Math.hypot(e.clientX - from[0], e.clientY - from[1]) > 10 && cancel());
  for (const event of ["pointerup", "pointercancel", "scroll"]) document.addEventListener(event, cancel, true);
  document.addEventListener("contextmenu", e => {
    const el = itemOf(e);
    if (!el) return;
    e.preventDefault();
    fire(el);
  });
  // the tap that ends a hold must not also open or play what was held
  window.addEventListener("click", e => {
    if (held && !$("menu").contains(e.target)) { e.preventDefault(); e.stopPropagation(); }
    held = false;
  }, true);
}

const LYRIC_FONTS = [["", "Plain"], ["serif", "Serif"], ["typewriter", "Typewriter"]];
const LYRIC_SIZES = [70, 85, 100, 115, 130, 145, 160].map(n => [String(n), `${n}%`]);
const LYRIC_ALIGNS = [["", "Automatic"], ["left", "Left"], ["center", "Center"]];
const LYRIC_LINES = [["", "All"], ["1", "1"], ["3", "3"], ["5", "5"]];
function applyLyricStyle() {
  const box = $("lyrics");
  box.style.setProperty("--lyric-size", (Number(store.get("lyricSize")) || 100) / 100);
  for (const [key, name] of [["lyricFont", "font"], ["lyricAlign", "align"], ["lyricLines", "lines"], ["lyricGlow", "glow"]]) {
    const v = store.get(key);
    if (v || v === false) box.dataset[name] = v; else delete box.dataset[name];
  }
}

function applyTheme() {
  const theme = store.get("theme") === "light" ? "light" : "dark";
  document.documentElement.dataset.theme = theme;
  $("logo").src = `icon-${theme}.svg`;
  document.querySelector('meta[name="theme-color"]').content = theme === "light" ? "#f6f4f0" : "#141311";
  viz.setTheme(theme);
  applyAccent();
}

function drawQueue(scroll = true) {
  if (pane !== "queue" || $("player").hidden) return;
  const host = $("queue");
  const prevTop = host.scrollTop;
  const actBtn = (iconName, label, disabled, onclick) => {
    const b = h("button", { type: "button", className: "q-btn", disabled, onclick });
    b.setAttribute("aria-label", label);
    icon(b, iconName);
    return b;
  };
  const head = h("div", { className: "queue-head" },
    h("span", { className: "muted" }, count(queue.length, "song")),
    queue.length > index + 1 && h("button", { type: "button", className: "quiet", onclick: clearUpcoming }, "Clear upcoming"));
  const list = queue.length
    ? h("ol", { className: "songs queue-list" }, queue.map((song, i) => {
        const main = h("button", {
          type: "button",
          className: `song-play${i === index ? " now" : ""}`,
          onclick: () => load(i),
        },
          h("img", { src: cover(song, 80), alt: "", loading: "lazy", decoding: "async" }),
          h("span", {},
            h("b", { className: "labeled" }, h("span", {}, song.title), labelBadges(songLabels(song))),
            h("small", {}, [song.artist, fmt(song.duration)].filter(Boolean).join(" · "))));
        main.dataset.song = song.id;
        main.song = song;
        const acts = h("div", { className: "q-acts" },
          actBtn("up", "Move up", i === 0, () => moveQueueItem(i, i - 1)),
          actBtn("arrowDown", "Move down", i === queue.length - 1, () => moveQueueItem(i, i + 1)),
          actBtn("close", "Remove from queue", false, () => removeQueueItem(i)),
          actBtn("more", "More actions", false, () => queueMenu(i)));
        return h("li", { className: i === index ? "now-row" : "" }, main, acts);
      }))
    : empty("Nothing queued.");
  host.replaceChildren(head, list);
  if (scroll) host.querySelector(".now")?.scrollIntoView({ block: "center" });
  else host.scrollTop = prevTop;
}

const lyricOffsets = () => store.get("lyricOffsets") || {};
const lyricOffset = id => (id ? Number(lyricOffsets()[id]) || 0 : 0);
const fmtOffset = s => `${s > 0 ? "+" : ""}${s.toFixed(1)}s`;

function setLyricOffset(id, value) {
  if (!id) return;
  const all = { ...lyricOffsets() };
  const rounded = Math.round(value * 10) / 10;
  if (!rounded) delete all[id];
  else all[id] = Math.max(-30, Math.min(30, rounded));
  store.set("lyricOffsets", all);
  drawLyricOffsets();
  activeLine = -2;
  animate();
}

function drawLyricOffsets() {
  const song = current();
  const off = song ? lyricOffset(song.id) : 0;
  document.querySelectorAll("[data-lyric-offset]").forEach(el => { el.textContent = fmtOffset(off); });
  document.querySelectorAll("[data-lyric-reset]").forEach(el => { el.disabled = off === 0; });
  const bar = $("lyricOffset");
  if (bar) {
    const show = pane === "lyrics" && !!song && lyrics.synced;
    bar.hidden = !show;
    if (show && !bar.firstChild) bar.replaceChildren(lyricTimingRow(song));
  }
}

function lyricTimingRow(song, className = "lyric-offset-pill") {
  const readout = h("span", { className: "lyric-offset-val" }, fmtOffset(lyricOffset(song.id)));
  readout.dataset.lyricOffset = "1";
  const reset = h("button", {
    type: "button",
    className: "lyric-offset-reset",
    disabled: lyricOffset(song.id) === 0,
    onclick: () => setLyricOffset(song.id, 0),
  }, "Reset");
  reset.dataset.lyricReset = "1";
  const minus = h("button", { type: "button", onclick: () => setLyricOffset(song.id, lyricOffset(song.id) - 0.5) }, "-0.5s");
  minus.setAttribute("aria-label", "Shift lyrics 0.5 seconds earlier");
  const plus = h("button", { type: "button", onclick: () => setLyricOffset(song.id, lyricOffset(song.id) + 0.5) }, "+0.5s");
  plus.setAttribute("aria-label", "Shift lyrics 0.5 seconds later");
  const controls = h("div", { className: "lyric-offset-btns" }, minus, readout, plus, reset);
  if (className.includes("item")) return h("div", { className }, h("span", {}, "Lyric timing"), controls);
  return h("div", { className, role: "group", ariaLabel: "Lyric timing offset" }, controls);
}

async function loadLyrics() {
  const song = current();
  if (!song) return;
  if (lyricsFor === song.id) { drawLyricOffsets(); return animate(); }
  lyricsFor = song.id;
  lyrics = { synced: false, lines: [] };
  $("lyricOffset").hidden = true;
  $("lyrics").replaceChildren(h("p", { className: "empty" }, "Loading lyrics…"));
  try {
    const list = saved.lyricsOf(song.id) ?? (await fetchLyrics(song));
    if (lyricsFor !== song.id) return;
    lyrics = lyricLines(list);
  } catch (e) {
    lyricsFor = null;
    return $("lyrics").replaceChildren(h("p", { className: "empty" }, e.message));
  }
  activeLine = -2;
  $("lyrics").scrollTop = 0;
  if (!lyrics.lines.length) {
    $("lyricOffset").hidden = true;
    return $("lyrics").replaceChildren(h("p", { className: "empty" }, "No lyrics for this song."));
  }
  const linesEl = h("div", { className: lyrics.synced ? "lines synced" : "lines" }, lyrics.lines.map(line =>
    h(lyrics.synced ? "button" : "p", {
      onclick: lyrics.synced ? () => {
        audio.currentTime = Math.max(0, line.start - lyricOffset(song.id));
        audio.play().catch(() => {});
      } : null,
    }, line.words.length && lookMode() === "complex" ? line.words.map(w => h("span", {}, w.text))
      : line.words.map(w => w.text).join("") || line.text || "♪")));
  $("lyrics").replaceChildren(linesEl);
  if (lyrics.synced) $("lyricOffset").replaceChildren(lyricTimingRow(song));
  drawLyricOffsets();
  animate();
}

// runs only while synced lyrics are on screen
function animate() {
  cancelAnimationFrame(frame);
  frame = 0;
  if (pane !== "lyrics" || $("player").hidden || !lyrics.synced || document.hidden) return;
  const song = current();
  const time = audio.currentTime + lyricOffset(song?.id);
  const i = lineAt(lyrics.lines, time);
  const rows = $("lyrics").querySelector(".lines")?.children;
  if (!rows?.length) return;
  if (i !== activeLine) {
    const prev = rows[activeLine];
    if (prev) {
      prev.classList.remove("on");
      for (const span of prev.children) {
        span.classList.remove("word-on");
        span.style.removeProperty("--p");
      }
    }
    activeLine = i;
    rows[i]?.classList.add("on");
    for (let k = 0; k < rows.length; k++) {
      const dist = i >= 0 ? Math.abs(k - i) : 99;
      if (dist <= 2) rows[k].dataset.near = String(dist);
      else delete rows[k].dataset.near;
    }
    const calm = matchMedia("(prefers-reduced-motion: reduce)").matches;
    rows[Math.max(0, i)].scrollIntoView({ block: "center", behavior: calm ? "auto" : "smooth" });
  }
  if (lookMode() !== "complex") return; // Simple lights the whole line; timeupdate moves it on
  lyrics.lines[i]?.words.forEach((w, k) => {
    const el = rows[i].children[k];
    if (!el) return;
    const p = sweep(w, time);
    el.style.setProperty("--p", `${p * 100}%`);
    el.classList.toggle("word-on", p > 0 && p < 1);
  });
  if (!audio.paused) frame = requestAnimationFrame(animate);
}
audio.addEventListener("seeked", animate);
document.addEventListener("visibilitychange", () => {
  animate();
  if (!document.hidden && !$("player").hidden) { drawPlaying(); drawLook(); }
});
window.addEventListener("pageshow", () => {
  if (!$("player").hidden) { drawPlaying(); drawLook(); }
});
window.addEventListener("focus", () => {
  if (!$("player").hidden) { drawPlaying(); drawLook(); }
});

/* ---------- full screen: the machine, the cover or the visualizer, with what Settings lets it show ---------- */

const FULL_AFTER = [["0", "Never"], ["15", "15 seconds"], ["30", "30 seconds"], ["60", "1 minute"], ["120", "2 minutes"], ["300", "5 minutes"]];
const shows = key => store.get(key) ?? true;
let fullTick = 0, touched = Date.now(), screenOn = null;

function full(kind) {
  const player = $("player");
  if (!kind) {
    if (!player.dataset.full) return;
    delete player.dataset.full;
    clearInterval(fullTick);
    $("full").hidden = true;
    screenOn?.release().catch(() => {});
    screenOn = null;
    touched = Date.now();
    return;
  }
  if (player.hidden) showPlayer(true);
  showPane("cover");
  if (!lyricsFor && shows("fullLyrics")) loadLyrics();
  player.dataset.full = kind;
  $("full").hidden = false;
  drawFull();
  clearInterval(fullTick);
  fullTick = setInterval(drawFull, 500);
  navigator.wakeLock?.request("screen").then(lock => { if (player.dataset.full) screenOn = lock; else lock.release(); }).catch(() => {});
}

function drawFull() {
  const song = current();
  if (!song) return full(null);
  if (shows("fullLyrics") && lyricsFor !== song.id) loadLyrics();
  const put = (id, text) => { $(id).hidden = !text; if ($(id).textContent !== text) $(id).textContent = text || ""; };
  put("fullClock", shows("fullClock") && new Date().toLocaleTimeString([], { hour: "numeric", minute: "2-digit" }));
  put("fullTitle", shows("fullDetails") && song.title);
  put("fullArtist", shows("fullDetails") && [song.artist, song.album].filter(Boolean).join(" · "));
  const at = lyrics.synced && lyricsFor === song.id ? lineAt(lyrics.lines, audio.currentTime + lyricOffset(song.id)) : -1;
  put("fullLine", shows("fullLyrics") && lyrics.lines[at]?.text);
  put("fullQuality", shows("fullQuality") && [song.suffix?.toUpperCase(), detail(song)].filter(Boolean).join(" · "));
  put("fullNext", shows("fullNext") && queue[index + 1] && `Next: ${queue[index + 1].title}`);
}

for (const event of ["pointerdown", "keydown"]) document.addEventListener(event, e => {
  touched = Date.now();
  if (!$("player").dataset.full) return;
  e.preventDefault();
  e.stopPropagation();
  // the tap that wakes it must not also press what lies under it
  if (event === "pointerdown") window.addEventListener("click", c => { c.preventDefault(); c.stopPropagation(); }, { capture: true, once: true });
  full(null);
}, true);
setInterval(() => {
  const after = Number(store.get("fullAfter") || 0);
  if (after && !audio.paused && !$("player").hidden && !$("player").dataset.full && !$("menu").open && !document.hidden && Date.now() - touched > after * 1000)
    full("stage");
}, 1000);

function showPane(name) {
  pane = name;
  $("player").dataset.pane = name;
  for (const id of ["cover", "lyrics", "queue"]) $(id).hidden = id !== name;
  document.querySelectorAll("[data-pane]").forEach(b => b.setAttribute("aria-selected", b.dataset.pane === name));
  drawQueue();
  if (name === "lyrics") { activeLine = -2; loadLyrics(); }
  else $("lyricOffset").hidden = true;
}

function showPlayer(open) {
  if (!open) full(null);
  $("player").hidden = !open;
  $("app").inert = open;
  if (open) { drawTime(); drawLook(); showPane(pane); if (current()) setTimeout(() => $("player").hidden || tour("player"), 450); } // once it has slid up
  else { cancelAnimationFrame(frame); viz.setActive(false); }
}

// what each step of the feature tour points at
const tour = createTour(h, store, key => ({
  library: () => $("libraryTab"),
  settings: () => $("gear"),
  play: () => ($("mini").hidden ? document.querySelector("#view .bar .primary") : $("mini")),
  modes: () => $("more"),
  lyrics: () => document.querySelector('[data-pane="lyrics"]'),
  labels: () => $("badge"),
}[key]()));

const SLIDE = { duration: 380, easing: "cubic-bezier(.4, 0, .2, 1)" };

// the player slides up while the mini player's art grows into the big one
function openPlayer() {
  const from = $("miniCover").getBoundingClientRect();
  showPlayer(true);
  if (calm()) return;
  const height = $("player").offsetHeight;
  const art = pane !== "cover" ? null : analogOn() ? $("stage") : $("bigCover");
  const to = art?.getBoundingClientRect();
  $("player").animate([{ transform: `translateY(${height}px)` }, { transform: "none" }], SLIDE);
  const side = to && Math.min(to.width, to.height); // the picture is fitted inside its box
  if (!side || !from.width) return;
  const x = from.x + from.width / 2 - (to.x + to.width / 2);
  // less the player's own travel, which carries the art along
  const y = from.y + from.height / 2 - (to.y + to.height / 2) - height;
  $("cover").classList.add("growing");
  art.animate([{ transform: `translate(${x}px, ${y}px) scale(${from.width / side})` }, { transform: "none" }], SLIDE)
    .finished.finally(() => $("cover").classList.remove("growing")).catch(() => {});
}

// Play on an album's page with Analog on: the player opens and the disc comes out of its sleeve onto the machine
function playFromSleeve(songs, mix, art) {
  playSongs(songs, 0, mix);
  if (!songs.length || !art || !analogOn() || calm()) return;
  pane = "cover";
  showPlayer(true);
  deck.load(cover(art, 400));
}

/* ---------- offline songs ---------- */

async function fetchLyrics(song) {
  if (song.radio) return [];
  const ours = (await api("getLyricsBySongId", { id: song.id, enhanced: true })).lyricsList?.structuredLyrics || [];
  if (!store.get("onlineLyrics") || ours.some(l => l.synced)) return ours;
  // off until it is turned on in Settings: this is the one thing that leaves for another site
  const q = new URLSearchParams({ track_name: song.title || "", artist_name: song.artist || "", album_name: song.album || "", duration: Math.round(song.duration || 0) });
  const found = await fetch(`https://lrclib.net/api/get?${q}`, { signal: AbortSignal.timeout(8000), referrerPolicy: "no-referrer" })
    .then(res => (res.ok ? res.json() : null)).catch(() => null);
  const theirs = fromLrclib(found);
  return theirs.length ? theirs : ours;
}

const FROM = {
  song: song => url("stream", streamParams(song)),
  size: song => (native(song) ? song.size : 0), // a converted file has no size to compare with
  cover: id => url("getCoverArt", { id, size: 800 }),
  lyrics: fetchLyrics,
};

const jobs = new Map(); // key -> { controller, done, total }
let line = Promise.resolve(); // one set downloads at a time

function drawSave(button) {
  const key = button.dataset.save, job = jobs.get(key);
  const have = saved.songsOf(key).length, total = saved.sets.get(key)?.songIds.length;
  button.textContent = job ? `Saving ${job.done} of ${job.total} (stop)`
    : !total ? "Save offline"
    : have < total ? `Finish saving (${have} of ${total})`
    : "Saved (remove)";
}
const drawSaves = () => document.querySelectorAll("[data-save]").forEach(drawSave);

// the playing song's saved copy was deleted: carry on from the server at the same spot
function refreshSource() {
  const song = current();
  if (!song || !audio.src.startsWith("blob:") || saved.songUrl(song.id)) return;
  const at = audio.currentTime, playing = !audio.paused;
  audio.src = streamUrl(song);
  audio.addEventListener("loadedmetadata", () => { audio.currentTime = at; }, { once: true });
  if (playing) audio.play().catch(() => {});
}

async function forget(key) {
  jobs.get(key)?.controller.abort();
  jobs.delete(key);
  await line;
  await saved.removeSet(key);
  refreshSource();
}

// an iPhone that locks itself stops a download, so hold the screen on while saving
let awake = null;
async function stayAwake(on) {
  if (on) awake ??= await navigator.wakeLock?.request("screen").catch(() => null);
  else if (!jobs.size) { await awake?.release().catch(() => {}); awake = null; }
}
document.addEventListener("visibilitychange", () => {
  if (!document.hidden && jobs.size) { awake = null; stayAwake(true); }
});

function save(key, name, list, art) {
  if (jobs.has(key)) return;
  const job = { controller: new AbortController(), done: 0, total: list.length };
  jobs.set(key, job);
  stayAwake(true);
  const { signal } = job.controller;
  const set = { key, name, coverArt: art?.coverArt, songIds: list.map(s => s.id) };
  drawSaves();
  line = line.then(async () => {
    if (signal.aborted) return;
    await saved.addSet(set);
    await saved.fill(key, list.map(slim), FROM, signal, done => { job.done = done; drawSaves(); });
    toast(`${name} is saved.`);
  }).catch(e => {
    if (signal.aborted) return;
    toast(e.name === "QuotaExceededError" ? "The phone has no more room for this app."
      : e.name === "TypeError" ? "Saving stopped: can't reach the server." : e.message);
  }).finally(() => {
    if (jobs.get(key) === job) jobs.delete(key);
    drawSaves();
    stayAwake(false);
  });
}

function saveButton(key, name, list, art) {
  const button = h("button", {
    onclick: async () => {
      const complete = saved.sets.has(key) && saved.songsOf(key).length === saved.sets.get(key).songIds.length;
      if (jobs.has(key) || complete) {
        if (complete && !confirm(`Remove “${name}” from this phone?`)) return;
        await forget(key);
        drawSaves();
      } else save(key, name, list, art);
    },
  });
  button.dataset.save = key;
  drawSave(button);
  return button;
}

async function setOffline(on) {
  if (!on && saved.sets.size && !confirm("Turn off offline songs and delete the saved ones from this phone?")) return;
  offline = on;
  store.set("offline", on);
  seen.clear();
  if (on) {
    store.set("owner", auth.u);
    navigator.storage?.persist?.().catch(() => {});
    await navigator.serviceWorker?.register("sw.js").catch(() => toast("This browser can't open the app without a connection."));
  } else await dropOffline();
}

async function dropOffline() {
  for (const job of jobs.values()) job.controller.abort();
  jobs.clear();
  await line;
  await saved.wipe().catch(() => {});
  refreshSource();
  stayAwake(false);
  store.del("plays");
  await (await navigator.serviceWorker?.getRegistration())?.unregister();
  await window.caches?.delete("discus-shell");
}

// plays heard without a connection, sent with the time they happened
let sending = false;
async function sendPlays() {
  if (sending || !auth) return;
  sending = true;
  try {
    for (let plays; (plays = store.get("plays"))?.length; ) {
      // a play the server refuses (a deleted song) is dropped, so it does not hold up the rest
      await api("scrobble", { ...plays[0], submission: true }).catch(e => { if (e.unreachable) throw e; });
      store.set("plays", store.get("plays").slice(1));
    }
  } catch {} // next time
  sending = false;
}
window.addEventListener("online", sendPlays);

/* ---------- library views ---------- */

const artImage = (item, size, lazy = true) => {
  const img = h("img", { src: cover(item, size), alt: "", loading: lazy ? "lazy" : "eager", decoding: "async" });
  if (item?.id) img.dataset.art = item.id;
  return img;
};

const labelBadges = labels => labels.map(l => h("span", { className: `edition-badge edition-${l.toLowerCase().replace(/\s+/g, "-")}` }, l));
const albumBadges = a => labelBadges(albumLook(a).labels);

const RELEASE_FILTERS = [["all", "All"], ["Album", "Albums"], ["EP", "EPs"], ["Single", "Singles"]];

function releasePills(value, onPick) {
  const group = h("div", { className: "filter-pills", role: "group", ariaLabel: "Release type" }, RELEASE_FILTERS.map(([v, label]) => {
    const btn = h("button", {
      type: "button",
      className: "filter-pill",
      onclick: () => {
        for (const other of group.children) other.setAttribute("aria-pressed", String(other === btn));
        onPick(v);
      },
    }, label);
    btn.setAttribute("aria-pressed", String(v === value));
    return btn;
  }));
  return group;
}

function songList(songs, onPick, nowAt) {
  // on an album's own page the page says what the release is
  const one = songs.length > 0 && songs.every(s => s.albumId && s.albumId === songs[0].albumId);
  return h("ol", { className: "songs" }, songs.map((song, i) => {
    const button = h("button", {
      className: `song-play${(nowAt != null ? i === nowAt : song.id === current()?.id) ? " now" : ""}`,
      onclick: () => onPick(songs, i),
    },
      h("img", { src: cover(song, 80), alt: "", loading: "lazy", decoding: "async" }),
      h("span", {}, h("b", { className: "labeled" }, h("span", {}, song.title), labelBadges(one ? versions(song.title) : songLabels(song))), h("small", {}, [song.artist, song.album].filter(Boolean).join(" · "))),
      h("time", {}, fmt(song.duration)));
    button.dataset.song = song.id;
    button.song = song;
    const more = h("button", { type: "button", className: "row-more", onclick: () => songMenu(song) });
    more.setAttribute("aria-label", `Actions for ${song.title}`);
    icon(more, "more");
    return h("li", {}, button, more);
  }));
}

const detail = song => (song.bitDepth && song.samplingRate ? `${song.bitDepth}-bit ${song.samplingRate / 1000} kHz` : song.bitRate && `${song.bitRate} kbps`) || "";
// one line for the whole list, so it only says what every song shares
function quality(songs) {
  const formats = new Set(songs.map(s => s.suffix?.toUpperCase() || ""));
  if (formats.size > 1) return "Mixed formats";
  const details = new Set(songs.map(detail));
  return [...formats, details.size === 1 ? [...details][0] : ""].filter(Boolean).join(" ");
}

/** The one album or playlist page, wherever it was opened from. `key` is given where the list can be saved for offline: [key, name] */
const collection = (songs, { art, line, key, extra, name, artistId }) => [
  h("div", { className: "head" },
    art && artImage(art, 600, false),
    line && (line instanceof Node ? line : h("p", { className: "by" }, line)),
    h("p", { className: "muted" }, [count(songs.length, "song"), quality(songs)].filter(Boolean).join(" · ")),
    h("div", { className: "actions" },
      h("button", { className: "primary", onclick: () => playFromSleeve(songs, false, art) }, "Play"),
      h("button", { onclick: () => playFromSleeve(songs, true, art) }, "Shuffle"),
      h("button", { onclick: () => enqueue(songs, false) }, "Add"),
      h("button", { onclick: () => showMenu(name || "This list", [
        menuButton("Play next", () => enqueue(songs, true)),
        menuButton("Start a mix", () => startMix(songs, name || "this list", true)),
        menuButton("Burn to CD on the PC", () => askBurn(name || "Songs", songs)),
        artistId && menuButton("Go to artist", () => goTo(`#artist/${encodeURIComponent(artistId)}`)),
      ]) }, "More"),
      offline && key && saveButton(key[0], key[1], songs, art), extra)),
  songList(songs, (all, i) => playSongs(all, i)),
];

const albumLine = a => h("p", { className: "by" },
  a.artistId ? h("a", { href: `#artist/${encodeURIComponent(a.artistId)}` }, a.artist || "") : a.artist || "",
  a.year ? ` · ${a.year}` : "",
  albumBadges(a));

const albumTile = a => h("a", { href: `#album/${encodeURIComponent(a.id)}` },
  artImage(a, 300), h("b", {}, a.name), h("small", {}, a.artist || "", albumBadges(a)));
const albumGrid = (albums, className = "grid") => h("div", { className }, albums.map(albumTile));
const albumRow = a => h("li", {}, h("a", { href: `#album/${encodeURIComponent(a.id)}` },
  artImage(a, 80), h("span", {}, h("b", {}, a.name, albumBadges(a)), h("small", {}, a.artist || ""))));

const rows = (items, to, label, detail) => h("ul", { className: "rows" }, items.map(x =>
  h("li", {}, h("a", { href: to(x) }, h("span", {}, h("b", {}, label(x))), h("small", {}, detail(x))))));

const empty = text => h("p", { className: "empty" }, text);
const emptyLibrary = () => empty("No music on the server yet. Add some to it and it shows up here.");

function segment(label, options, value, onPick) {
  const group = h("div", { className: "seg", role: "group", ariaLabel: label }, options.map(([v, text]) => {
    const button = h("button", { onclick: () => {
      for (const other of group.children) other.setAttribute("aria-pressed", other === button);
      onPick(v);
    } }, text);
    button.setAttribute("aria-pressed", v === value);
    return button;
  }));
  return group;
}

/** A list that grows with a button. `load(offset)` returns the next `size` items. */
async function paged(load, size, add, label) {
  let offset = 0;
  const more = h("button", { className: "wide", hidden: true }, label);
  const page = async () => {
    more.disabled = true;
    const items = await load(offset, size);
    add(items);
    offset += items.length;
    more.hidden = items.length < size;
    more.disabled = false;
  };
  more.onclick = () => page().catch(e => { more.disabled = false; toast(e.message); });
  await page();
  return { more, total: () => offset };
}

const albumList = async params => (await api("getAlbumList2", params)).albumList2.album || [];

async function allAlbums() {
  const all = [];
  for (let page = [null]; page.length; ) {
    page = await albumList({ type: "alphabeticalByName", size: 500, offset: all.length });
    all.push(...page);
    if (page.length < 500) break;
  }
  return all;
}

async function shuffleAll() {
  // iOS only allows play() after a wait if the element was touched during the tap
  if (audio.paused) audio.load();
  try {
    await readMarks();
    const songs = (await api("getRandomSongs", { size: 200 })).randomSongs.song || [];
    playSongs(songs.filter(s => stateOf(s) !== "disliked"), 0, true);
  } catch (e) { toast(e.message); }
}

const savedSongs = (set, remove) => collection(saved.songsOf(set.key), { art: set, line: "Saved on this phone", name: set.name, extra: remove });

let albumSort = "newest", albumRelease = "all", searchText = "", drawn = 0, shown = null;
const seen = new Map(); // pages already drawn, so Back returns to the same list at the same place

/** One album to put on: at random from those not heard for longest. */
async function spinTonight() {
  try {
    const albums = await albumList({ type: "random", size: 60 });
    const waited = a => (a.played ? Date.parse(a.played) : 0);
    const pool = albums.sort((a, b) => waited(a) - waited(b)).slice(0, 20);
    const pick = pool[Math.floor(Math.random() * pool.length)];
    if (!pick) return toast("No albums on the server yet.");
    showMenu("Spin tonight", [
      h("div", { className: "spin-pick" }, artImage(pick, 300, false), h("b", {}, pick.name), h("small", {}, [pick.artist, pick.year].filter(Boolean).join(" · "))),
      menuButton("Play", () => albumSongs(pick.id, songs => playSongs(songs))),
      menuAction("Another one", spinTonight),
    ]);
  } catch (e) { toast(e.message); }
}

// A disc played from the shelf goes on the machine of its kind, as on the PC.
function playOnMachine(songs, kind) {
  if (!songs.length) return toast("Nothing to play here.");
  store.set("machine", { record: "vinyl", cd: "cd", tape: "cassette" }[kind]);
  store.set("analog", true);
  store.set("look", "complex"); // the machines are part of Complex
  playSongs(songs);
  drawDeck();
  pane = "cover";
  showPlayer(true);
}

/** A page that was changed from another one is drawn again, at the same place. */
function stale(key) {
  const page = seen.get(key);
  if (page) page.stale = true;
}

const events = diary({ h, store, toast, api, playSongs });
const discs = discCollection({ h, store, cover, count, segment, toast, allAlbums, showMenu, menuButton, albumSongs, playSongs, enqueue, startMix, playOnMachine, stale });

/** Puts a saved copy, or Disctop's backup, back. It only adds. */
function loadCopy() {
  const file = h("input", { type: "file", onchange: async () => {
    const chosen = file.files[0];
    file.value = "";
    if (!chosen) return;
    try {
      const copy = await readCopy(store, await chosen.arrayBuffer());
      if (!copy.lines && !copy.photos) return toast("Everything in that copy is here already.");
      const photos = copy.photos ? ` and ${count(copy.photos, "picture")}` : "";
      if (!confirm(`Add ${count(copy.lines, "thing")}${photos} from that copy? Nothing here is replaced.`)) return;
      await copy.apply();
      seen.clear();
      toast("Added to this phone.");
    } catch (e) { toast(e.message); }
  } });
  return h("label", { className: "quiet button wide file" }, "Load a copy", file);
}

/** A row of Settings with a list to pick from, or with a switch; both keep the choice and then run `then`. */
function choice(text, key, options, value, then = () => {}) {
  const pick = h("select", { onchange: () => { store.set(key, pick.value); then(pick.value); } },
    options.map(([v, name]) => h("option", { value: v, selected: v === value }, name)));
  return h("label", {}, h("span", {}, text), pick);
}
function toggleRow(text, key, then = () => {}, otherwise = false) {
  const box = h("input", { type: "checkbox", checked: store.get(key) ?? otherwise, onchange: () => { store.set(key, box.checked); then(box.checked); } });
  return h("label", {}, h("span", {}, text), box);
}

const views = {
  discs: async () => ["Discs", await discs.shelf()],
  title: id => discs.title(id),
  disc: id => discs.disc(id),
  lend: id => discs.lend(id),
  loans: () => discs.loans(),
  stats: () => discs.stats(),
  diary: () => events.list(),
  event: id => events.page(id),

  async home() {
    const [recent, newest] = await Promise.all([albumList({ type: "recent", size: 12 }), albumList({ type: "newest", size: 12 })]);
    return ["Home", [
      newest.length ? h("div", { className: "bar" }, h("button", { className: "primary", onclick: shuffleAll }, "Shuffle all")) : emptyLibrary(),
      recent.length && h("h2", {}, "Recently played"),
      recent.length && albumGrid(recent, "shelf"),
      newest.length && h("h2", {}, "Recently added"),
      newest.length && albumGrid(newest),
      newest.length && h("h2", {}, "Mixes"),
      newest.length && h("ul", { className: "rows" }, HOME_MIXES.map(([name, nothing, gather]) =>
        h("li", {}, h("button", { onclick: () => homeMix(name, nothing, gather) }, h("span", {}, name))))),
      newest.length && h("ul", { className: "rows" }, [
        h("li", {}, h("button", { onclick: spinTonight }, h("span", {}, "Spin tonight"))),
        h("li", {}, h("a", { href: "#wall" }, h("span", {}, "Turntable wall"))),
        h("li", {}, h("a", { href: "#listening" }, h("span", {}, "Listening stats"))),
      ]),
      offline && h("a", { className: "row edge", href: "#saved" }, "Saved offline"),
    ].filter(Boolean)];
  },

  async songs() {
    const list = songList([], () => {}), all = [];
    const { more } = await paged(
      async (offset, size) => (await api("search3", { query: "", songCount: size, songOffset: offset, albumCount: 0, artistCount: 0 })).searchResult3.song || [],
      100,
      songs => { all.push(...songs); list.append(...songList(songs, (_, i) => playSongs(all, all.indexOf(songs[i]))).children); },
      "More songs");
    return ["Songs", all.length ? [list, more] : [emptyLibrary()]];
  },

  async albums(wanted) {
    const view = store.get("albumsView") === "list" ? "list" : "covers";
    const chooser = segment("Albums view", [["covers", "Covers"], ["discs", "Discs"], ["list", "List"]], view, v => {
      if (v === "discs") return (location.hash = "#discs"); // the collection has one place
      store.set("albumsView", v);
      route(true);
    });
    const pills = releasePills(albumRelease, v => { albumRelease = v; route(true); });
    const select = h("select", { ariaLabel: "Sort albums", onchange: () => { albumSort = select.value; route(true); } },
      [["newest", "Newest"], ["alphabeticalByName", "By name"], ["recent", "Recently played"], ["frequent", "Most played"]]
        .map(([value, text]) => h("option", { value, selected: value === albumSort }, text)));
    const list = view === "list" ? h("ul", { className: "rows" }) : h("div", { className: "grid" });
    const { more, total } = await paged(
      (offset, size) => albumList({ type: albumSort, size, offset }), 60,
      albums => {
        const shown = albumRelease === "all" ? albums : albums.filter(a => releaseGroup(a) === albumRelease);
        list.append(...shown.map(view === "list" ? albumRow : albumTile));
      },
      "More albums");
    return ["Albums", [chooser, h("div", { className: "tools" }, select, pills), total() ? list : emptyLibrary(), more]];
  },

  async album(id) {
    const set = saved.sets.get(`album/${id}`);
    let a;
    try {
      a = (await api("getAlbum", { id })).album;
    } catch (e) {
      if (!set || !e.unreachable) throw e;
      return [set.name, savedSongs(set)];
    }
    const more = h("div");
    // filled in when it arrives, so a slow answer does not hold the songs back
    if (a.artistId) api("getArtist", { id: a.artistId }).then(r => {
      const others = (r.artist.album || []).filter(x => x.id !== a.id);
      if (others.length) more.replaceChildren(h("h2", {}, `More by ${a.artist}`), albumGrid(others, "shelf"));
    }).catch(() => {});
    return [a.name, [...collection(a.song || [], { art: a, line: albumLine(a), key: [`album/${a.id}`, a.name], name: a.name, artistId: a.artistId }), more]];
  },

  async artists() {
    const all = ((await api("getArtists")).artists.index || []).flatMap(i => i.artist || []);
    return ["Artists", [all.length ? rows(all, a => `#artist/${encodeURIComponent(a.id)}`, a => a.name, a => count(a.albumCount, "album")) : emptyLibrary()]];
  },

  async artist(id) {
    const a = (await api("getArtist", { id })).artist;
    const all = a.album || [];
    let filter = "all";
    const area = h("div");
    const draw = () => {
      const shown = filter === "all" ? all : all.filter(item => releaseGroup(item) === filter);
      area.replaceChildren(shown.length ? albumGrid(shown) : empty(`No ${filter === "all" ? "releases" : `${filter}s`} by this artist.`));
    };
    const pills = releasePills(filter, v => { filter = v; draw(); });
    draw();
    // filled in when it arrives; the server only has it when it is set up to ask Last.fm or the like
    const about = h("div");
    ask("getArtistInfo2", { id, count: 12 }).then(r => {
      const info = r?.artistInfo2, bio = plainBio(info?.biography), like = (info?.similarArtist || []).filter(x => x.id && x.albumCount !== 0);
      about.replaceChildren(...[
        bio && h("h2", {}, "About"), bio && h("p", { className: "bio" }, bio),
        like.length && h("h2", {}, "Similar artists"),
        like.length && rows(like, x => `#artist/${encodeURIComponent(x.id)}`, x => x.name, () => ""),
      ].filter(Boolean));
    });
    return [a.name, [all.length ? h("div", { className: "tools" }, pills) : null, area, about].filter(Boolean)];
  },

  async genres() {
    const all = ((await api("getGenres")).genres.genre || []).filter(g => g.albumCount)
      .sort((a, b) => a.value.localeCompare(b.value));
    return ["Genres", [all.length
      ? rows(all, g => `#genre/${encodeURIComponent(g.value)}`, g => g.value, g => count(g.albumCount, "album"))
      : empty("No genres yet. They come from the tags in your music files.")]];
  },

  async genre(name) {
    const list = h("div", { className: "grid" });
    const { more } = await paged((offset, size) => albumList({ type: "byGenre", genre: name, size, offset }), 60,
      albums => list.append(...albums.map(albumTile)), "More albums");
    return [name, [list, more]];
  },

  async hearted() {
    const songs = (await api("getStarred2")).starred2.song || [];
    return ["Favorites", songs.length
      ? collection(songs, { key: ["hearted", "Favorites"], name: "Favorites" })
      : [empty("No favorites yet. Tap the heart in the player.")]];
  },

  async random() {
    const songs = (await api("getRandomSongs", { size: 50 })).randomSongs.song || [];
    return ["Random", songs.length
      ? [...collection(songs, { name: "these songs", extra: h("button", { onclick: () => route(true) }, "Another 50") })]
      : [emptyLibrary()]];
  },

  async playlists() {
    const all = ((await api("getPlaylists")).playlists.playlist || []).filter(p => !isOwnList(p.name));
    const list = offline ? [{ name: "Saved offline", local: true }, ...all] : all;
    return ["Playlists", [list.length
      ? rows(list, p => p.local ? "#saved" : `#playlist/${encodeURIComponent(p.id)}`, p => p.name, p => p.local ? "" : count(p.songCount, "song"))
      : empty("No playlists yet. Ones made on your server or in Disctop show up here.")]];
  },

  async playlist(id) {
    const set = saved.sets.get(`playlist/${id}`);
    let p;
    try {
      p = (await api("getPlaylist", { id })).playlist;
    } catch (e) {
      if (!set || !e.unreachable) throw e;
      return [set.name, savedSongs(set)];
    }
    const mine = !p.owner || p.owner.toLowerCase() === auth.u.toLowerCase();
    const edit = mine && h("button", { onclick: () => playlistMenu(p) }, "Edit");
    return [p.name, p.entry?.length ? collection(p.entry, { art: p, key: [`playlist/${p.id}`, p.name], name: p.name, extra: edit })
      : [empty("This playlist is empty."), edit && h("div", { className: "bar" }, edit)]];
  },

  /** Move or take out a playlist's songs; nothing changes on the server until Save. */
  async arrange(id) {
    const p = (await api("getPlaylist", { id })).playlist;
    const songs = [...(p.entry || [])];
    const list = h("ol", { className: "songs queue-list" });
    const paint = () => list.replaceChildren(...songs.map((song, i) => {
      const act = (name, label, disabled, run) => {
        const b = h("button", { type: "button", className: "q-btn", disabled, onclick: () => { run(); save.disabled = false; paint(); } });
        b.setAttribute("aria-label", `${label}: ${song.title}`);
        icon(b, name);
        return b;
      };
      const move = to => songs.splice(to, 0, ...songs.splice(i, 1));
      return h("li", {}, h("div", { className: "song-play" }, h("img", { src: cover(song, 80), alt: "", loading: "lazy" }), h("span", {}, h("b", {}, song.title), h("small", {}, song.artist || ""))),
        h("div", { className: "q-acts" }, act("up", "Move up", !i, () => move(i - 1)), act("arrowDown", "Move down", i === songs.length - 1, () => move(i + 1)), act("close", "Take out", false, () => songs.splice(i, 1))));
    }));
    const save = h("button", { className: "primary", disabled: true, onclick: async () => {
      save.disabled = true;
      try {
        // an empty list can't be written in one go, so its songs are taken out instead
        if (songs.length) await api("createPlaylist", { playlistId: id, songId: songs.map(s => s.id) });
        else await api("updatePlaylist", { playlistId: id, songIndexToRemove: p.entry.map((_, i) => i) });
        seen.delete("#playlists");
        seen.delete(`#playlist/${encodeURIComponent(id)}`);
        toast("Playlist saved.");
        location.hash = `#playlist/${encodeURIComponent(id)}`;
      } catch (e) { toast(e.message); save.disabled = false; }
    } }, "Save");
    paint();
    return [p.name, [h("div", { className: "bar" }, save), list]];
  },

  /** Disctop's turntable wall: records turning, one tap from playing. */
  async wall() {
    const albums = await albumList({ type: "random", size: 40 });
    return ["Turntable wall", [
      h("div", { className: "bar" }, h("button", { onclick: () => route(true) }, "Another 40")),
      albums.length ? h("div", { className: "wall" }, albums.map((a, i) => {
        const b = h("button", { onclick: () => albumSongs(a.id, songs => playOnMachine(songs, "record")) }, h("span", { className: "platter" }, artImage(a, 160)), h("small", {}, a.name));
        b.setAttribute("aria-label", `Play ${a.name} by ${a.artist || "unknown artist"}`);
        b.style.setProperty("--turn", `${-(i % 7) * 0.3}s`);
        return b;
      })) : emptyLibrary(),
    ]];
  },

  async listening() {
    const albums = [];
    for (let page = [null]; page.length; ) {
      page = await albumList({ type: "frequent", size: 500, offset: albums.length });
      albums.push(...page);
      if (page.length < 500 || !page.at(-1).playCount) break;
    }
    const top = albums.filter(a => a.playCount).slice(0, 40);
    const songs = (await Promise.all(top.map(a => ask("getAlbum", { id: a.id })))).flatMap(r => r?.album.song || []);
    const s = listening(albums, songs);
    if (!s.plays) return ["Listening stats", [empty("Nothing has been played yet. Plays from every device signed in as you are counted.")]];
    return ["Listening stats", [
      h("p", { className: "stat-line" }, h("b", {}, s.plays.toLocaleString()), ` plays of songs from ${count(s.heard, "album")}`),
      h("h2", {}, "Songs"), h("ul", { className: "rows" }, s.songs.map(x => h("li", {}, h("button", { onclick: () => playSongs(s.songs, s.songs.indexOf(x)) }, h("span", {}, h("b", {}, x.title), h("small", {}, x.artist || "")), h("small", {}, count(x.playCount, "play")))))),
      h("h2", {}, "Albums"), albumGrid(s.albums),
      h("h2", {}, "Artists"), rows(s.artists.filter(a => a.id), a => `#artist/${encodeURIComponent(a.id)}`, a => a.name, a => count(a.plays, "play")),
    ]];
  },

  async radio() {
    const stations = (await api("getInternetRadioStations")).internetRadioStations?.internetRadioStation || [];
    const play = i => playSongs(stations.map(s => ({ id: `radio-${s.id}`, title: s.name, artist: "Radio", radio: s.streamUrl })), i);
    const name = h("input", { type: "text", placeholder: "Name", required: true }), address = h("input", { type: "url", placeholder: "https://…", required: true });
    const form = h("form", { className: "menu-form", onsubmit: async e => {
      e.preventDefault();
      try { await api("createInternetRadioStation", { name: name.value.trim(), streamUrl: address.value.trim() }); route(true); }
      catch (ex) { toast(ex.message); }
    } }, h("h2", {}, "Add a station"), name, address, h("button", { className: "primary" }, "Add"));
    return ["Radio", [
      stations.length ? h("ul", { className: "rows" }, stations.map((s, i) => h("li", {}, h("button", { onclick: () => play(i) }, h("span", {}, h("b", {}, s.name)),
        location.protocol === "https:" && s.streamUrl.startsWith("http:") ? h("small", {}, "Not from a secure page") : h("small", {}, "")))))
        : empty("No stations yet. They are kept on your server, so every device sees them."),
      form,
    ]];
  },

  async saved(key) {
    if (!key) {
      const all = [...saved.sets.values()];
      const held = s => saved.songsOf(s.key).length;
      return ["Saved offline", [all.length
        ? rows(all, s => `#saved/${encodeURIComponent(s.key)}`, s => s.name, s => held(s) < s.songIds.length ? `${held(s)} of ${s.songIds.length} songs` : count(held(s), "song"))
        : empty("Nothing saved yet. Open an album or playlist and tap Save offline.")]];
    }
    const set = saved.sets.get(key);
    if (!set) return ["Saved offline", [empty("This is no longer saved.")]];
    const remove = h("button", {
      onclick: async () => {
        if (!confirm(`Remove “${set.name}” from this phone?`)) return;
        await forget(key);
        location.hash = "#saved";
      },
    }, "Remove");
    return [set.name, savedSongs(set, remove)];
  },

  async settings() {
    const box = h("input", { type: "checkbox", checked: offline, onchange: async () => { box.disabled = true; await setOffline(box.checked); route(true); } });
    const used = offline && (await navigator.storage?.estimate?.().catch(() => null));
    const size = n => (n > 1e9 ? `${(n / 1e9).toFixed(1)} GB` : `${Math.round(n / 1e6)} MB`);
    return ["Settings", [h("div", { className: "settings" },
      h("label", {}, h("span", {}, "Offline songs"), box),
      h("p", { className: "muted" }, "Save albums, playlists and favorites on this phone and play them with no connection. Keep Discus open while it saves."),
      offline && h("a", { className: "row", href: "#saved" }, "Saved offline"),
      used && h("p", { className: "muted" }, `${size(used.usage)} used of about ${size(used.quota)} the phone allows.`),
      h("h2", {}, "Your collection"),
      h("p", { className: "muted" }, "Discs, shelves, loans and the diary are kept only on this phone, and Safari can delete them. Save a copy now and then."),
      offerFile(h, "Save a copy", () => makeCopy(store)),
      loadCopy(),
      h("h2", {}, "Colours"),
      segment("Colours", [["dark", "Warm black"], ["light", "Light"]], store.get("theme") || "dark", v => { store.set("theme", v); applyTheme(); seen.clear(); }),
      h("h2", {}, "Playback"),
      h("label", {}, h("span", {}, "Artist's Intent"), h("input", {
        type: "checkbox", checked: artistIntent(),
        onchange: e => setArtistIntent(e.target.checked),
      })),
      toggleRow("Keep playing", "keepPlaying", () => {}, true),
      h("p", { className: "muted" }, "Adds similar songs when the queue runs out."),
      toggleRow("Continue on other devices", "shareQueue", on => on && readHandoff(), true),
      h("p", { className: "muted" }, "Keeps the queue and your place in it on the server, for Disctop and the phone app signed in as you."),
      h("p", { className: "muted" }, "Artist's Intent prefers original release track order and surfaces original master indicators."),
      h("h2", {}, "Player look"),
      h("p", { className: "muted" }, "Simple is the plain player. Complex adds the visualizer, moving colours, lyrics that light up word by word and the Analog machines."),
      segment("Player look", [["simple", "Simple"], ["complex", "Complex"]], lookMode(), v => { setLook(v); route(true); }),
      choice("Accent", "accent", accentsNow(), accentMode() === "album" && lookMode() !== "complex" ? "copper" : accentMode(), () => { applyAccent(); drawLook(); }),
      ...(lookMode() === "complex" ? [
        choice("Visualizer", "viz", VISUALIZERS, vizMode(), drawLook),
        toggleRow("Change style by itself", "vizAuto", () => {}),
        h("p", { className: "muted" }, "Goes to the next style every 20 seconds."),
        segment("Reactivity", INTENSITIES, vizIntensity(), v => { store.set("vizIntensity", v); drawLook(); }),
        segment("Visualizer quality", VIZ_QUALITIES, vizQuality(), v => { store.set("vizQuality", v); drawLook(); }),
        segment("Cover style", COVER_STYLES, coverStyle(), v => { store.set("coverStyle", v); drawLook(); }),
        segment("Controls", DECK_STYLES, deckStyle(), v => { store.set("deckStyle", v); drawLook(); }),
        toggleRow("Reduced effects", "reduced", () => { drawLook(); }),
        h("p", { className: "muted" }, "Turns the visualizer, the glow and the blur off and holds the background still."),
        toggleRow("Analog", "analog", () => { redrawPlayer(); route(true); }),
        store.get("analog") && toggleRow("Era-dependent analog", "eraAnalog", redrawPlayer),
      ] : []),
      lookMode() === "complex" && h("h2", {}, "Turntable"),
      lookMode() === "complex" && h("p", { className: "muted" }, "Shows in Analog mode with Vinyl."),
      ...(lookMode() === "complex" ? [["finish", "Finish", FINISHES], ["record", "Record", RECORDS]] : []).map(([key, text, options]) =>
        choice(text, key, options, store.get(key) || "", () => { drawDeck(); drawTime(); })),
      h("h2", {}, "Lyrics"),
      toggleRow("Find lyrics online", "onlineLyrics", () => { lyricsFor = null; }),
      h("p", { className: "muted" }, "Off until you turn it on. Then a song without timed lyrics on your server is looked up at LRCLIB, which gets its title, artist, album and length."),
      choice("Text size", "lyricSize", LYRIC_SIZES, String(store.get("lyricSize") || 100), applyLyricStyle),
      choice("Font", "lyricFont", LYRIC_FONTS, store.get("lyricFont") || "", applyLyricStyle),
      choice("Side", "lyricAlign", LYRIC_ALIGNS, store.get("lyricAlign") || "", applyLyricStyle),
      choice("Lines shown", "lyricLines", LYRIC_LINES, store.get("lyricLines") || "", applyLyricStyle),
      lookMode() === "complex" && toggleRow("Glow", "lyricGlow", applyLyricStyle, true),
      h("h2", {}, "Full screen"),
      choice("By itself, after", "fullAfter", FULL_AFTER, store.get("fullAfter") || "0"),
      h("p", { className: "muted" }, "While music plays with the player open. Tap anywhere to leave it."),
      ...[["Clock", "fullClock"], ["Title and artist", "fullDetails"], ["Lyrics", "fullLyrics"], ["Sound quality", "fullQuality"], ["Next song", "fullNext"]]
        .map(([text, key]) => toggleRow(text, key, () => {}, true)),
      h("h2", {}, "Help"),
      h("button", { className: "wide", onclick: () => { store.set("tour", "home"); location.hash = "#home"; } }, "Feature tour"),
      h("h2", {}, "Origins & Credits"),
      h("div", { className: "origins-panel" },
        h("p", {}, h("strong", {}, "Ultrasonic Heritage (GPLv3)"), " — Honoring the 2009 Ultrasonic Subsonic client and its open-source GPLv3 lineage."),
        h("p", {}, h("strong", {}, "Human Art & Original Masters"), " — Built to preserve physical sleeves, liner notes, human credits, and albums in the artist's intended order."),
        h("p", { className: "origins-by" }, "AI-Coded (Claude & Gemini), Human-Backed")),
      h("button", {
        className: "wide",
        onclick: async () => {
          if (saved.sets.size && !confirm("Sign out and delete the saved songs from this phone?")) return;
          await dropOffline();
          store.set("offline", false);
          offline = false;
          signOut();
        },
      }, "Sign out"))]];
  },

  async search() {
    const results = h("div");
    let timer, latest = 0;
    const run = async () => {
      const mine = ++latest;
      searchText = input.value.trim();
      if (!searchText) return results.replaceChildren(empty("Find an artist, album or song in your music."));
      try {
        const r = (await api("search3", { query: searchText, songCount: 50, albumCount: 18, artistCount: 8 })).searchResult3;
        if (mine !== latest) return;
        const parts = [
          r.artist && h("h2", {}, "Artists"),
          r.artist && rows(r.artist, a => `#artist/${encodeURIComponent(a.id)}`, a => a.name, a => count(a.albumCount || 0, "album")),
          r.album && h("h2", {}, "Albums"),
          r.album && albumGrid(r.album),
          r.song && h("h2", {}, "Songs"),
          r.song && songList(r.song, (all, i) => playSongs(all, i)),
        ].filter(Boolean);
        results.replaceChildren(...(parts.length ? parts : [empty(`Nothing in your library matches “${searchText}”.`)]));
      } catch (e) { if (mine === latest) results.replaceChildren(empty(e.message)); }
    };
    const input = h("input", {
      type: "search", value: searchText, placeholder: "Songs, albums, artists", ariaLabel: "Search",
      oninput: () => { clearTimeout(timer); timer = setTimeout(run, 250); },
    });
    run();
    return ["Search", [input, results]];
  },
};

/* ---------- places and moving between them ---------- */

const LIBRARY = { songs: "Songs", albums: "Albums", discs: "Discs", diary: "Concerts", artists: "Artists", genres: "Genres", hearted: "Favorites", random: "Random", playlists: "Playlists", radio: "Radio" };
const FRESH = ["arrange", "wall", "listening", "radio", "home", "hearted", "saved", "settings", "title", "disc", "lend", "loans", "diary", "event", "stats"]; // asked again each time
$("sub").append(...Object.entries(LIBRARY).map(([name, text]) => h("a", { href: `#${name}` }, text)));

let place = "home"; // which of the three tabs is lit: a page opened from one keeps it
let here = null; // { label } of the page on screen, for the next page's back button
let flying = null; // the art that was tapped, to grow into its page

document.addEventListener("click", e => {
  const link = e.target.closest?.('a[href^="#album/"]');
  if (link) flying = link.querySelector("img");
}, true);

const calm = () => matchMedia("(prefers-reduced-motion: reduce)").matches;

// Swaps the page. Where the browser can, the page rises in and the tapped art grows into the album's (and back).
async function swap(paint, artId) {
  const from = flying?.isConnected ? flying : artId && $("view").querySelector(`.head img[data-art="${CSS.escape(artId)}"]`);
  flying = null;
  if (!document.startViewTransition || calm() || document.hidden) return paint();
  let to;
  if (from) from.style.viewTransitionName = "art";
  const moving = document.startViewTransition(() => {
    if (from) from.style.viewTransitionName = "";
    paint();
    const id = from?.dataset.art;
    to = id && $("view").querySelector(`img[data-art="${CSS.escape(id)}"]`);
    if (to) to.style.viewTransitionName = "art";
  });
  moving.finished.finally(() => { if (to) to.style.viewTransitionName = ""; }).catch(() => {});
  moving.ready.catch(() => {});
  await moving.updateCallbackDone;
}

function frameFor(name, id) {
  const inLibrary = name in LIBRARY;
  const top = !id && (inLibrary || name === "home" || name === "search");
  if (top) place = inLibrary ? "library" : name;
  else if (name === "settings") place = "home";
  if (inLibrary) { store.set("libtab", name); $("libraryTab").setAttribute("href", `#${name}`); }
  document.querySelectorAll("#tabs a").forEach(a => a.toggleAttribute("aria-current", a.dataset.place === place));
  $("sub").hidden = !(inLibrary && !id);
  document.querySelectorAll("#sub a").forEach(a => a.toggleAttribute("aria-current", a.hash === `#${name}`));
  $("sub").querySelector("[aria-current]")?.scrollIntoView({ block: "nearest", inline: "nearest" });
  // one way back, saying where it goes
  const from = history.state?.from;
  $("back").hidden = top;
  if (!top) {
    const parent = name === "settings" ? "Home" : name === "saved" ? (id ? "Saved offline" : "Playlists") : place === "library" ? LIBRARY[store.get("libtab")] || "Albums" : place === "search" ? "Search" : "Home";
    $("backTo").textContent = from || parent;
    $("back").dataset.to = from ? "" : name === "saved" ? (id ? "#saved" : "#playlists") : place === "library" ? `#${store.get("libtab") || "albums"}` : `#${place}`;
  }
  $("gear").hidden = !(name === "home" && !id);
  return inLibrary && !id ? "Library" : null;
}

// the page's shape while it is fetched
function skeleton(name, id, art) {
  const bone = className => h("span", { className: "bone " + (className || "") });
  const note = () => h("img", { src: cover(null), alt: "" });
  const row = () => h("li", {}, h("div", {}, note(), h("span", {}, bone(), bone("short"))));
  const tile = () => h("div", {}, note(), bone(), bone("short"));
  const list = () => h("ul", { className: "rows" }, Array.from({ length: 7 }, row));
  const head = name === "album" || name === "playlist";
  const grid = !id && (name === "home" || (name === "albums" && store.get("albumsView") !== "list")) || name === "artist" || name === "genre";
  return h("div", { className: "skeleton", ariaHidden: "true" },
    head ? [h("div", { className: "head" }, art || note(), bone("short")), list()]
      : grid ? h("div", { className: "grid" }, Array.from({ length: 6 }, tile)) : list());
}

async function route(fresh) {
  if (!auth) return;
  if (shown) seen.set(shown, { title: $("title").textContent, nodes: [...$("view").childNodes], scroll: $("view").scrollTop });
  const leaving = shown?.startsWith("#album/") ? decodeURIComponent(shown.slice(7)) : null;
  shown = null;
  const key = location.hash || "#home";
  let [name, id] = key.slice(1).split("/");
  if (name === "collection") name = "discs";
  if (!views[name]) name = "home";
  // remember where this page was reached from, so Back says so even after a reload
  if (!history.state) history.replaceState({ from: here && here.key !== key ? here.label : "" }, "");
  const mine = ++drawn;
  const heading = frameFor(name, id);
  const label = title => (name in LIBRARY && !id ? LIBRARY[name] : title);
  const changed = seen.get(key)?.stale ? seen.get(key).scroll : 0;
  const old = !fresh && !FRESH.includes(name) && !seen.get(key)?.stale && seen.get(key);
  if (old) {
    await swap(() => {
      $("title").textContent = old.title;
      $("view").replaceChildren(...old.nodes);
      $("view").scrollTop = old.scroll;
    }, leaving);
    if (mine !== drawn) return;
    drawSaves(); // a download may have moved on while this page was away
    $("view").removeAttribute("aria-busy");
    $("view").querySelectorAll("[data-song]").forEach(el => el.classList.toggle("now", el.dataset.song === current()?.id));
    shown = key;
    here = { key, label: label(old.title) };
    return;
  }
  $("view").setAttribute("aria-busy", "true");
  const plain = heading || { home: "Home", search: "Search", settings: "Settings" }[name];
  if (plain) $("title").textContent = plain;
  let painting = null;
  const wait = setTimeout(() => {
    if (mine !== drawn || name === "search" || name === "settings") return;
    // the tapped cover stands in, so it can still grow into the page's
    let art = null;
    if (name === "album" && flying?.isConnected) {
      art = h("img", { src: flying.currentSrc || flying.src, alt: "" });
      art.dataset.art = flying.dataset.art;
    }
    painting = swap(() => {
      if (id) $("title").textContent = ""; // not the last page's name over this one's shape
      $("view").replaceChildren(skeleton(name, id, art));
      $("view").scrollTop = 0;
    }).then(() => { if (art) flying = art; });
  }, 200);
  try {
    const [title, content] = await view(id && decodeURIComponent(id)).finally(() => clearTimeout(wait));
    await painting;
    if (mine !== drawn) return;
    await swap(() => {
      $("title").textContent = heading || title;
      $("view").replaceChildren(...content.filter(Boolean));
      $("view").scrollTop = changed;
    }, leaving);
    if (mine !== drawn) return;
    shown = key;
    here = { key, label: label(title) };
  } catch (e) {
    await painting;
    if (mine !== drawn) return;
    if (!plain) $("title").textContent = "";
    $("view").replaceChildren(empty(e.message), h("button", { className: "wide", onclick: () => route(true) }, "Try again"),
      ...(offline ? [h("a", { className: "row edge", href: "#saved" }, "Saved songs")] : []));
  }
  $("view").removeAttribute("aria-busy");
  if (shown === "#home" && $("player").hidden) tour("home");

  function view(arg) { return views[name](arg); }
}

/* ---------- sign in ---------- */

async function start() {
  $("login").hidden = !!auth;
  $("app").hidden = !auth;
  if (!auth) return;
  const last = store.get("queue");
  for (const kind of Object.keys(LISTS)) marks[kind] = new Set(store.get("marks")?.[kind]);
  if (offline) {
    // someone else signing in does not get the last person's songs
    if (store.get("owner") !== auth.u) { await saved.wipe().catch(() => {}); store.set("owner", auth.u); }
    await saved.read().catch(() => toast("The saved songs could not be read."));
    navigator.serviceWorker?.register("sw.js").catch(() => {});
    navigator.storage?.persist?.().catch(() => {});
    if (!navigator.onLine) history.replaceState(null, "", "#saved");
  }
  const marked = readMarks().then(sendPlays);
  if (!offline) await marked; // a shuffle must know the dislikes; offline, the stored ones serve
  if (last?.songs?.length && !current()) {
    ({ songs: queue, index, shuffle, repeat } = last);
    autoDj = !!last.autoDj;
    queueIsMix = !!last.isMix;
    order = last.order.map(i => queue[i]).filter(Boolean);
    load(index, false);
  }
  readHandoff();
  readShelves();
  route();
}

let sharing = "", sent = "", sendTimer;

/** This browser's own lines, into its own files in the synced folder, so that Disctop, the phone and the TV have them. */
async function writeShelves() {
  if (!auth || sharing !== auth.u) return;
  try {
    const { own, device } = lineStore(store);
    const files = Object.fromEntries(["discs", "wishes", "titles", "notes", "belongings", "diary"].map(kind => [kind, own(kind)]));
    const body = JSON.stringify({ device: device(), files });
    if (body === sent || Object.values(files).every(lines => !lines.length)) return;
    const res = await fetch(`shelves?${url("ping").split("?")[1]}`, {
      method: "POST", headers: { "Content-Type": "application/json" }, body, signal: AbortSignal.timeout(20000),
    });
    if (res.status === 200) sent = body;
  } catch {} // offline: sent at the next start or change
}
addEventListener("discus-saved", () => { clearTimeout(sendTimer); sendTimer = setTimeout(writeShelves, 2000); });

/** What Disctop and the phone have on their shelves, where the server shares the synced folder (shelves/server.mjs).
 * The last answer is kept, so the shelves also show without it; where there is no such service, nothing happens. */
async function readShelves() {
  const who = auth.u;
  try {
    const res = await fetch(`shelves?${url("ping").split("?")[1]}`, { signal: AbortSignal.timeout(10000) });
    if (res.status !== 200) return; // 204: no such service here
    sharing = who;
    writeShelves();
    const files = await res.json();
    if (auth?.u !== who || JSON.stringify(files) === JSON.stringify(store.get("shared"))) return;
    store.set("shared", files);
    stale("#discs");
    if (location.hash === "#discs") route();
  } catch {} // offline, or not set up
}

function signOut() {
  auth = null;
  store.del("auth");
  store.del("queue");
  store.del("marks");
  store.del("shared"); // the next person does not see this one's loans and prices
  sharing = sent = "";
  queue = []; order = []; index = -1;
  audio.removeAttribute("src");
  audio.load();
  marks.liked.clear();
  marks.disliked.clear();
  seen.clear();
  shown = null;
  $("mini").hidden = true;
  showPlayer(false);
  start();
}

$("login").addEventListener("submit", async e => {
  e.preventDefault();
  const form = e.target, button = form.querySelector("button");
  button.disabled = true;
  $("loginError").textContent = "";
  try {
    const res = await fetch(`${API}/auth/login`, {
      method: "POST", headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ username: form.u.value.trim(), password: form.p.value }),
    }).catch(() => null);
    if (!res) throw new Error("Can't reach the server.");
    if (res.status === 401) throw new Error("Wrong username or password.");
    if (res.status === 429) throw new Error("Too many tries. Wait a minute.");
    const body = res.ok && await res.json();
    if (!body?.subsonicToken) throw new Error("The server did not answer as Navidrome.");
    // only the salted token is kept, never the password
    auth = { u: body.username, t: body.subsonicToken, s: body.subsonicSalt };
    store.set("auth", auth);
    form.reset();
    await start();
  } catch (error) {
    $("loginError").textContent = error.message;
  }
  button.disabled = false;
});

/* ---------- controls ---------- */

$("back").onclick = () => ($("back").dataset.to ? (location.hash = $("back").dataset.to) : history.back());
$("open").onclick = openPlayer;
$("more").onclick = openMenu;
$("menu").onclick = e => { if (e.target === $("menu")) $("menu").close(); }; // a tap beside the sheet
$("close").onclick = () => showPlayer(false);
$("play").onclick = $("miniPlay").onclick = toggle;
document.querySelectorAll('[data-act="next"]').forEach(b => (b.onclick = () => next()));
document.querySelector('[data-act="prev"]').onclick = prev;
$("shuffle").onclick = toggleShuffle;
$("repeat").onclick = () => {
  repeat = { off: "all", all: "one", one: "off" }[repeat];
  saveQueue();
  drawModes();
};
$("heart").onclick = () => press("hearted");
$("like").onclick = () => press("liked");
$("dislike").onclick = () => press("disliked");
document.querySelectorAll("[data-pane]").forEach(b => (b.onclick = () => showPane(b.dataset.pane)));
$("seek").addEventListener("input", () => {
  seeking = true;
  $("pos").textContent = fmt($("seek").value);
  $("seekbox").style.setProperty("--p", `${($("seek").value / (length() || 1)) * 100}%`);
});
$("seek").addEventListener("change", () => { seeking = false; audio.currentTime = +$("seek").value; drawTime(); });
window.addEventListener("hashchange", () => route());
// a tap on a tab asks the server again
document.querySelectorAll("#tabs a, #sub a, #gear").forEach(a => (a.onclick = () => {
  seen.delete(a.hash);
  if (location.hash === a.hash) route(true);
}));
document.addEventListener("keydown", e => e.key === "Escape" && !$("menu").open && showPlayer(false));

applyTheme();
applyLyricStyle();
if (store.get("libtab")) $("libraryTab").setAttribute("href", `#${store.get("libtab")}`);
drawDeck();
showPane("cover");
start();
