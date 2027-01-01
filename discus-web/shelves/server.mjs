// Hands the shelves in the synced folder to the web player, and writes the web player's own files there. Each device
// writes only its own (../../disctop/docs/owned-discs.md), and this only ever writes files headed as the web's.
// A request needs a Navidrome sign-in, checked with Navidrome, by a user named in SHELF_USERS: the files hold loans
// and prices.
import http from "node:http";
import { mkdir, readdir, readFile, rename, stat, writeFile } from "node:fs/promises";
import { join } from "node:path";
import { pathToFileURL } from "node:url";

// what the player calls each kind of file: [folder in DiscusEdits, start of the file's name]
const KINDS = {
  discs: ["discs", "discs-"], wishes: ["wishes", "wishes-"], titles: ["discs", "titles-"], notes: ["discs", "title-notes-"],
  steam: ["discs", "steam-"], belongings: ["discs", "belongings-"], diary: ["diary", "diary-"],
};
const MOST = 4 * 1024 * 1024; // one file; a bigger one is not one of ours

export async function sharedFiles(dir) {
  const out = {};
  for (const [kind, [folder, start]] of Object.entries(KINDS)) {
    out[kind] = [];
    const names = await readdir(join(dir, folder)).catch(e => { if (e.code === "ENOENT") return []; throw e; });
    for (const name of names.sort()) {
      if (!name.startsWith(start) || !name.endsWith(".jsonl") || name.includes("sync-conflict")) continue;
      const path = join(dir, folder, name);
      if ((await stat(path)).size <= MOST) out[kind].push(await readFile(path, "utf8"));
    }
  }
  return out;
}

const HEADERS = { discs: "discus-discs", wishes: "discus-wishes", titles: "discus-titles", notes: "discus-title-notes",
  belongings: "discus-belongings", diary: "discus-diary" };
const DEVICE = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i; // nothing else gets into a path
const WEB = "Web"; // the name in the header of every file written here

const parse = line => { try { return JSON.parse(line); } catch { return null; } };
const isObject = x => !!x && typeof x === "object" && !Array.isArray(x);

/** Writes {device, files: {kind: [line, ...]}} and returns a status. Nothing is written unless all of it is good. */
async function writeFiles(dir, body) {
  const { device, files } = isObject(body) ? body : {};
  if (typeof device !== "string" || !DEVICE.test(device) || !isObject(files)) return 400;
  const writes = [];
  for (const [kind, lines] of Object.entries(files)) {
    if (!Object.hasOwn(HEADERS, kind) || !Array.isArray(lines) || !lines.every(isObject)) return 400;
    if (!lines.length) continue; // an emptied browser never empties a file
    const [folder, start] = KINDS[kind];
    const text = [{ type: HEADERS[kind], version: 1, device, name: WEB }, ...lines].map(l => JSON.stringify(l)).join("\n") + "\n";
    if (Buffer.byteLength(text) > MOST) return 413;
    const path = join(dir, folder, `${start}${device}.jsonl`);
    const there = await readFile(path, "utf8").catch(e => { if (e.code === "ENOENT") return null; throw e; });
    if (there !== null && parse(there.split("\n")[0])?.name !== WEB) return 409; // another app's file
    if (there !== text) writes.push({ folder: join(dir, folder), path, temp: join(dir, folder, `~syncthing~${start}${device}.tmp`), text });
  }
  for (const w of writes) {
    await mkdir(w.folder, { recursive: true });
    await writeFile(w.temp, w.text);
    await rename(w.temp, w.path);
  }
  return 200;
}

async function readBody(req) {
  const parts = [];
  let size = 0;
  for await (const part of req) {
    if ((size += part.length) > 2 * MOST) return null;
    parts.push(part);
  }
  return parse(Buffer.concat(parts).toString("utf8"));
}

/** {dir, navidrome, users}: users is who may read and write, by Navidrome user name. */
export function handler({ dir, navidrome, users }) {
  return async (req, res) => {
    const send = (status, body) => {
      res.writeHead(status, { "Content-Type": "application/json", "Cache-Control": "no-store" });
      res.end(JSON.stringify(body));
    };
    try {
      if (req.method !== "GET" && req.method !== "POST") return send(405, {});
      // JSON only: another site's page cannot send that without asking first, and is never told yes
      if (req.method === "POST" && !String(req.headers["content-type"]).startsWith("application/json")) return send(415, {});
      const q = new URL(req.url, "http://x").searchParams;
      const [u, t, s] = ["u", "t", "s"].map(k => q.get(k));
      if (!u || !t || !s) return send(401, {});
      if (!users.includes(u)) return send(403, {});
      // Navidrome answers 200 to a wrong password too: the status inside is what says
      const ping = await fetch(`${navidrome}/rest/ping?${new URLSearchParams({ u, t, s, v: "1.16.1", c: "discus-shelves", f: "json" })}`,
        { signal: AbortSignal.timeout(5000) });
      if ((await ping.json())["subsonic-response"]?.status !== "ok") return send(401, {});
      if (req.method === "GET") return send(200, await sharedFiles(dir));
      const body = await readBody(req);
      send(body === null ? 400 : await writeFiles(dir, body), {});
    } catch (e) {
      console.error(e.code || e.name); // never the request: its address carries the sign-in
      send(502, {});
    }
  };
}

if (import.meta.url === pathToFileURL(process.argv[1] ?? "").href) {
  const { SHARED_DIR, NAVIDROME_URL, SHELF_USERS, PORT = "8080" } = process.env;
  const users = (SHELF_USERS || "").split(",").map(x => x.trim()).filter(Boolean);
  if (!SHARED_DIR || !NAVIDROME_URL || !users.length) throw new Error("Set SHARED_DIR, NAVIDROME_URL and SHELF_USERS.");
  http.createServer(handler({ dir: SHARED_DIR, navidrome: NAVIDROME_URL.replace(/\/$/, ""), users })).listen(Number(PORT));
}
