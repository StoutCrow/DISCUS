// Test stand-in for Tailscale: /discus/* is the app, /music/* goes on to the test Navidrome.
import http from "node:http";
import { readFile } from "node:fs/promises";
import { join, extname, normalize } from "node:path";
import { handler } from "../shelves/server.mjs";

const port = Number(process.env.PORT) || 45341;
// SHARED_DIR=<a DiscusEdits folder> also serves the shelves, as deploy/compose.yaml's "shelves" profile does
const shelves = process.env.SHARED_DIR
  && handler({ dir: process.env.SHARED_DIR, navidrome: `http://127.0.0.1:${Number(process.env.NAVI_PORT) || 45340}/music`, users: ["admin"] });
const root = join(import.meta.dirname, "..", "public");
const types = {
  ".html": "text/html; charset=utf-8", ".js": "text/javascript", ".css": "text/css", ".svg": "image/svg+xml",
  ".png": "image/png", ".webmanifest": "application/manifest+json",
};

http.createServer(async (req, res) => {
  if (req.url.startsWith("/music/")) {
    if (process.env.HANG) return; // accept and never answer: a weak signal
    const up = http.request({ host: "127.0.0.1", port: Number(process.env.NAVI_PORT) || 45340, path: req.url, method: req.method, headers: req.headers }, r => {
      res.writeHead(r.statusCode, r.headers);
      r.pipe(res);
    });
    up.on("error", () => { res.writeHead(502); res.end(); });
    return req.pipe(up);
  }
  const path = new URL(req.url, "http://x").pathname;
  if (path === "/discus/shelves") return shelves ? shelves(req, res) : res.writeHead(204).end();
  if (path !== "/discus" && !path.startsWith("/discus/")) { res.writeHead(404); return res.end(); }
  const file = normalize(join(root, path.slice("/discus".length + 1) || "index.html"));
  try {
    if (!file.startsWith(root)) throw new Error();
    const body = await readFile(file);
    res.writeHead(200, { "Content-Type": types[extname(file)] || "application/octet-stream", "Cache-Control": "no-cache" });
    // DRIP=1: the pictures trickle in over 5 seconds, as on a weak signal
    if (process.env.DRIP && path.includes("/art/")) {
      for (let i = 0; i < 10; i++) { res.write(body.subarray((body.length * i) / 10, (body.length * (i + 1)) / 10)); await new Promise(r => setTimeout(r, 500)); }
      return res.end();
    }
    res.end(body);
  } catch {
    res.writeHead(404);
    res.end();
  }
}).listen(port, "127.0.0.1", () => console.log(`http://127.0.0.1:${port}/discus/`));
