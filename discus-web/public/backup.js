// A copy of everything entered on this phone, in the shared backup format (docs/backup.md), so that Safari
// clearing the app's data does not lose it and Disctop can put it back. The zip is written without compression;
// Disctop's are compressed and are read too. Tickets and photos go along as extra entries other readers ignore.
import * as s from "./shelf.js";
import { lineStore } from "./store.js";
import { pictures, PICTURE } from "./diary.js";

const ENTRIES = [
  ["discs", "discs.jsonl", "discus-discs", "Discs"],
  ["wishes", "wishes.jsonl", "discus-wishes", "Wish list"],
  ["titles", "titles.jsonl", "discus-titles", "Movies, games, books and other shelves"],
  ["notes", "title-notes.jsonl", "discus-title-notes", "Ratings, statuses and play times"],
  ["belongings", "belongings.jsonl", "discus-belongings", "Loans and prices"],
  ["diary", "diary.jsonl", "discus-diary", "Concerts and events"],
];
const MOST = 64 * 1024 * 1024; // for one entry, as the format says

/* ---------- zip ---------- */

const CRC = Uint32Array.from({ length: 256 }, (_, n) => {
  for (let i = 0; i < 8; i++) n = n & 1 ? 0xedb88320 ^ (n >>> 1) : n >>> 1;
  return n >>> 0;
});
function crc32(bytes) {
  let c = 0xffffffff;
  for (const b of bytes) c = CRC[(c ^ b) & 255] ^ (c >>> 8);
  return (c ^ 0xffffffff) >>> 0;
}

/** [name, bytes] pairs as the parts of a zip file. */
export function zip(entries) {
  const parts = [], central = [];
  let offset = 0;
  const record = (size, numbers) => {
    const out = new Uint8Array(size), view = new DataView(out.buffer);
    for (const [at, value, width] of numbers) width === 2 ? view.setUint16(at, value, true) : view.setUint32(at, value, true);
    return out;
  };
  const DATE = (1 << 5) | 1; // 1 January 1980: the backup says itself when it was made
  for (const [name, bytes] of entries) {
    const label = new TextEncoder().encode(name), crc = crc32(bytes);
    const shared = at => [[at, 20, 2], [at + 2, 0x800, 2], [at + 8, DATE, 2], [at + 10, crc, 4], [at + 14, bytes.length, 4], [at + 18, bytes.length, 4], [at + 22, label.length, 2]];
    parts.push(record(30, [[0, 0x04034b50, 4], ...shared(4)]), label, bytes);
    central.push(record(46, [[0, 0x02014b50, 4], [4, 20, 2], ...shared(6), [42, offset, 4]]), label);
    offset += 30 + label.length + bytes.length;
  }
  const size = central.reduce((sum, p) => sum + p.length, 0);
  return [...parts, ...central, record(22, [[0, 0x06054b50, 4], [8, entries.length, 2], [10, entries.length, 2], [12, size, 4], [16, offset, 4]])];
}

/** A zip's entries by name. `wanted` says which are read. */
export async function unzip(buffer, wanted = () => true) {
  const bytes = new Uint8Array(buffer), view = new DataView(buffer), bad = () => new Error("This is not a Discus or Disctop backup.");
  let end = bytes.length - 22;
  while (end >= 0 && view.getUint32(end, true) !== 0x06054b50) end--;
  if (end < 0) throw bad();
  const found = new Map(), count = view.getUint16(end + 10, true);
  for (let i = 0, at = view.getUint32(end + 16, true); i < count; i++) {
    if (view.getUint32(at, true) !== 0x02014b50) throw bad();
    const method = view.getUint16(at + 10, true), packed = view.getUint32(at + 20, true), size = view.getUint32(at + 24, true);
    const length = view.getUint16(at + 28, true), local = view.getUint32(at + 42, true);
    const name = new TextDecoder().decode(bytes.subarray(at + 46, at + 46 + length));
    at += 46 + length + view.getUint16(at + 30, true) + view.getUint16(at + 32, true);
    if (!wanted(name) || size > MOST) continue;
    const from = local + 30 + view.getUint16(local + 26, true) + view.getUint16(local + 28, true);
    let data = bytes.subarray(from, from + packed);
    if (method === 8) data = new Uint8Array(await new Response(new Blob([data]).stream().pipeThrough(new DecompressionStream("deflate-raw"))).arrayBuffer());
    else if (method !== 0) throw bad();
    if (data.length !== size) throw bad();
    found.set(name, data);
  }
  return found;
}

/* ---------- the copy ---------- */

const text = v => new TextEncoder().encode(v);
const jsonl = rows => text(rows.map(r => JSON.stringify(r)).join("\n") + "\n");

export async function makeCopy(store, now = new Date()) {
  const { device, winning } = lineStore(store);
  const header = { version: 1, device: device(), name: "iPhone" };
  const entries = [], notSaved = [], wanted = [];
  for (const [kind, file, type, label] of ENTRIES) {
    try {
      const lines = [...winning(kind).values()].filter(l => !l.removed);
      entries.push([file, jsonl([{ type, ...header }, ...lines])]);
      if (kind === "diary") wanted.push(...lines.filter(l => l.what === "picture" && PICTURE.test(l.picture)).map(l => l.picture));
    } catch {
      notSaved.push(`${label}: could not be read`);
    }
  }
  let missing = 0;
  for (const name of wanted) {
    const blob = await pictures.get(name).catch(() => null);
    if (blob) entries.push([`diary/pictures/${name}`, new Uint8Array(await blob.arrayBuffer())]);
    else missing++;
  }
  if (missing) notSaved.push(`${missing} tickets or photos: not on this phone`);
  const about = { type: "discus-backup", version: 1, app: "discus", device: header.device, name: header.name, createdAt: now.getTime(), notSaved, leftOut: [] };
  entries.unshift(["backup.json", text(JSON.stringify(about))]);
  const two = n => String(n).padStart(2, "0");
  const name = `Discus ${now.getFullYear()}-${two(now.getMonth() + 1)}-${two(now.getDate())} ${two(now.getHours())}${two(now.getMinutes())}.discusbackup`;
  return new File(zip(entries), name, { type: "application/zip" });
}

/** What loading would add. Nothing is changed until `apply` is called: what is here already stays as it is. */
export async function readCopy(store, buffer, now = Date.now()) {
  const names = new Set(["backup.json", ...ENTRIES.map(e => e[1])]);
  const files = await unzip(buffer, name => names.has(name) || (name.startsWith("diary/pictures/") && PICTURE.test(name.slice(15))));
  let about;
  try { about = JSON.parse(new TextDecoder().decode(files.get("backup.json"))); } catch {}
  if (about?.type !== "discus-backup") throw new Error("This is not a Discus or Disctop backup.");
  if (about.version > 1) throw new Error("This backup was made by a newer version.");
  const { winning, save } = lineStore(store);
  const add = [];
  for (const [kind, file] of ENTRIES) {
    const lines = files.has(file) && s.parseFile(kind, new TextDecoder().decode(files.get(file)))?.lines;
    if (!lines) continue;
    const here = winning(kind), fresh = [];
    for (const line of lines) {
      if (line.removed) continue;
      const old = here.get(s.KEY[kind](line));
      // a loan returned after the copy was made stays returned
      if (old && (!old.removed || (kind === "belongings" && old.changedAt > about.createdAt))) continue;
      fresh.push(old ? { ...line, changedAt: Math.max(now, old.changedAt + 1) } : line);
    }
    if (fresh.length) add.push([kind, fresh]);
  }
  const photos = [];
  for (const [name, data] of files) {
    if (name.startsWith("diary/pictures/") && !(await pictures.get(name.slice(15)).catch(() => null))) photos.push([name.slice(15), data]);
  }
  return {
    lines: add.reduce((sum, [, l]) => sum + l.length, 0),
    photos: photos.length,
    async apply() {
      const before = add.map(([kind]) => [kind, localStorage.getItem("discus.lines." + kind)]);
      try {
        for (const [name, data] of photos) await pictures.put(name, new Blob([data], { type: "image/jpeg" }));
        for (const [kind, lines] of add) save(kind, lines);
      } catch {
        for (const [kind, value] of before) value == null ? localStorage.removeItem("discus.lines." + kind) : localStorage.setItem("discus.lines." + kind, value);
        throw new Error("The phone has no room for this copy, so nothing was added.");
      }
    },
  };
}
