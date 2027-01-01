// Only registered while offline songs are on. Keeps the app's own files so it opens without a
// connection. The server is asked first, so an update shows at the next start.
const CACHE = "discus-shell";
// Raise ART when the pictures in art/ change, so that phones fetch them again.
const ART = 2;
const FILES = ["./", "app.js", "lib.js", "offline.js", "discs.js", "shelf.js", "store.js", "give.js", "diary.js", "backup.js", "mix.js", "analog.js", "visualizer.js", "sound.js", "play.js", "tour.js", "scan.js", "style.css", "icon.svg", "note.svg", "note-light.svg", "icon-dark.svg", "icon-light.svg", "icon-180.png", "icon-512.png", "manifest.webmanifest",
  "art/cd-body.png", "art/cd-hub.png", "art/cd-turning.png", "art/cd-well.png", "art/tape-body.png", "art/tape-glass.png", "art/tape-hub.png", "art/tape-next.png", "art/tape-pause.png", "art/tape-play.png", "art/tape-prev.png", "art/tape-inside.png", "art/tape-pack.png", "art/tape-shell.png", "art/vinyl-arm.png", "art/vinyl-body.png", "art/vinyl-platter.png", "art/vinyl-shadow.png", "art/vinyl-turning.png"];

self.addEventListener("install", e => e.waitUntil(caches.open(CACHE).then(c => c.addAll(FILES)).then(() => skipWaiting())));
self.addEventListener("activate", e => e.waitUntil(clients.claim()));

self.addEventListener("fetch", e => {
  const { request } = e;
  if (request.method !== "GET" || !request.url.startsWith(registration.scope)) return;
  if (request.url.includes("/shelves?")) return; // the address carries the sign-in, and app.js keeps the answer itself
  e.respondWith((async () => {
    const cache = await caches.open(CACHE);
    // the machine pictures are large and only change with this file, so the kept copy comes first
    if (request.url.includes("/art/")) {
      const kept = await cache.match(request.url);
      if (kept) return kept;
      const res = await fetch(request.url);
      if (res.ok) await cache.put(request.url, res.clone()).catch(() => {});
      return res;
    }
    try {
      const res = await fetch(request.url, { signal: AbortSignal.timeout(3000) });
      if (!res.ok) throw res;
      // waits for the whole body: one cut off by the time limit falls back to the kept copy
      await cache.put(request.url, res.clone()).catch(e => { if (e.name !== "QuotaExceededError") throw e; });
      return res;
    } catch (failed) {
      // also covers a proxy answering 502 while the server is off
      return (await cache.match(request.url)) || (failed instanceof Response ? failed : Response.error());
    }
  })());
});
