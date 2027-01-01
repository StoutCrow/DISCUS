// Hands the shelves in the synced folder to the web player, read only. Disctop and the phone write the files
// (../../disctop/docs/owned-discs.md); this only reads them. A request needs a Navidrome sign-in, checked with
// Navidrome, by a user named in SHELF_USERS: the files hold loans and prices.
import http from "node:http";
import { readdir, readFile, stat } from "node:fs/promises";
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

/** {dir, navidrome, users}: users is who may read, by Navidrome user name. */
export function handler({ dir, navidrome, users }) {
  return async (req, res) => {
    const send = (status, body) => {
      res.writeHead(status, { "Content-Type": "application/json", "Cache-Control": "no-store" });
      res.end(JSON.stringify(body));
    };
    try {
      if (req.method !== "GET") return send(405, {});
      const q = new URL(req.url, "http://x").searchParams;
      const [u, t, s] = ["u", "t", "s"].map(k => q.get(k));
      if (!u || !t || !s) return send(401, {});
      if (!users.includes(u)) return send(403, {});
      // Navidrome answers 200 to a wrong password too: the status inside is what says
      const ping = await fetch(`${navidrome}/rest/ping?${new URLSearchParams({ u, t, s, v: "1.16.1", c: "discus-shelves", f: "json" })}`,
        { signal: AbortSignal.timeout(5000) });
      if ((await ping.json())["subsonic-response"]?.status !== "ok") return send(401, {});
      send(200, await sharedFiles(dir));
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
