// Offline songs, end to end, in a throwaway headless Chromium (service workers, IndexedDB, audio).
// Needs the test server running and port 45341 (or PORT) free. BROWSER=path picks the browser.
import { spawn } from "node:child_process";
import { mkdtempSync, rmSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import assert from "node:assert/strict";

const browser = process.env.BROWSER || "C:/Program Files/BraveSoftware/Brave-Browser/Application/brave.exe";
const sleep = ms => new Promise(r => setTimeout(r, ms));
const app = `http://127.0.0.1:${Number(process.env.PORT) || 45341}/discus/`;

let server;
const serverOn = async (env = {}) => {
  server = spawn(process.execPath, [join(import.meta.dirname, "serve.mjs")], { stdio: "ignore", env: { ...process.env, ...env } });
  await sleep(800);
};
const serverOff = async () => { server.kill(); await sleep(500); };

const profile = mkdtempSync(join(tmpdir(), "discus-e2e-"));
const chrome = spawn(browser, ["--headless=new", "--remote-debugging-port=45342", `--user-data-dir=${profile}`,
  "--autoplay-policy=no-user-gesture-required", "--no-first-run", "--mute-audio", "about:blank"], { stdio: "ignore" });

let ws, id = 0;
const waiting = new Map();
const problems = [];
const send = (method, params = {}) => new Promise((done, fail) => {
  waiting.set(++id, { done, fail });
  ws.send(JSON.stringify({ id, method, params }));
});
async function run(body) {
  const r = await send("Runtime.evaluate", { awaitPromise: true, returnByValue: true, expression: `(async () => {
    const $ = i => document.getElementById(i), w = ms => new Promise(x => setTimeout(x, ms));
    const q = s => document.querySelector(s);
    const go = async h => { location.hash = h; await w(700); };
    const until = async (f, what) => { for (let i = 0; i < 150; i++) { const v = await f(); if (v) return v; await w(100); } throw new Error("timed out: " + what); };
    const count = store => new Promise(done => { const o = indexedDB.open("discus"); o.onsuccess = () => {
      const db = o.result; if (!db.objectStoreNames.contains(store)) { db.close(); return done(0); }
      const r = db.transaction(store).objectStore(store).count(); r.onsuccess = () => { db.close(); done(r.result); }; }; });
    const album = async name => { await go("#albums"); return (await until(() => [...document.querySelectorAll("#view .grid a")].find(a => a.querySelector("b").textContent === name), name)).hash; };
    ${body}
  })()` });
  if (r.exceptionDetails) throw new Error(r.exceptionDetails.exception?.description || r.exceptionDetails.text);
  return r.result.value;
}
const open = async url => { await send("Page.navigate", { url }); await sleep(1500); };
const reload = async () => { await send("Page.reload"); await sleep(1800); };
const network = (offline, downloadThroughput = -1) =>
  send("Network.emulateNetworkConditions", { offline, latency: 0, downloadThroughput, uploadThroughput: -1 });
const step = text => console.log("ok -", text);

try {
  await serverOn();
  let targets;
  for (let i = 0; i < 50 && !targets; i++) { await sleep(200); targets = await fetch("http://127.0.0.1:45342/json/list").then(r => r.json()).catch(() => null); }
  ws = new WebSocket(targets.find(t => t.type === "page").webSocketDebuggerUrl);
  await new Promise(r => (ws.onopen = r));
  ws.onmessage = e => {
    const m = JSON.parse(e.data);
    if (m.id) { const p = waiting.get(m.id); waiting.delete(m.id); m.error ? p.fail(new Error(m.error.message)) : p.done(m.result); }
    else if (m.method === "Page.javascriptDialogOpening") send("Page.handleJavaScriptDialog", { accept: true });
    else if (m.method === "Runtime.exceptionThrown") problems.push(m.params.exceptionDetails.exception?.description);
  };
  for (const domain of ["Page", "Runtime", "Network"]) await send(domain + ".enable");

  await open(app);
  await run(`const f = $("login"); f.u.value = "admin"; f.p.value = "discus-test"; f.requestSubmit(); await until(() => q("#view .grid a"), "sign in");`);
  const off = await run(`await go(await album("Tones"));
    return { buttons: document.querySelectorAll("[data-save]").length, sw: !!(await navigator.serviceWorker.getRegistration()) };`);
  assert.deepEqual(off, { buttons: 0, sw: false });
  step("off by default: no save button, no service worker");

  await run(`await go("#settings"); q(".settings input").click(); await navigator.serviceWorker.ready;
    await go(await album("Tones")); (await until(() => q("[data-save]"), "save button")).click();
    await until(() => q("[data-save]").textContent === "Saved (remove)", "saving Tones");`);
  assert.deepEqual(await run(`return [await count("songs"), await count("sets"), await count("covers") > 0];`), [4, 1, true]);
  step("turned on; album saved");

  // a second set sharing one song
  await run(`const a = JSON.parse(localStorage.getItem("discus.auth")); const base = "/music/rest/";
    const k = "u=" + a.u + "&t=" + a.t + "&s=" + a.s + "&v=1.16.1&c=e2e&f=json";
    const api = async (e, p = "") => (await (await fetch(base + e + "?" + k + p)).json())["subsonic-response"];
    for (const p of (await api("getPlaylists")).playlists.playlist || []) if (p.name === "E2E") await api("deletePlaylist", "&id=" + p.id);
    const song = (await api("search3", "&query=Word+Times")).searchResult3.song[0];
    await api("createPlaylist", "&name=E2E&songId=" + song.id);
    await go("#playlists"); [...document.querySelectorAll("#view .rows a")].find(x => x.textContent.startsWith("E2E")).click();
    (await until(() => q("[data-save]"), "playlist save button")).click();
    await until(() => q("[data-save]").textContent === "Saved (remove)", "saving E2E");`);
  assert.deepEqual(await run(`return [await count("songs"), await count("sets")];`), [4, 2]);
  step("a shared song is stored once");

  await serverOff();
  await reload();
  const gone = await run(`await go("#saved"); const list = $("view").textContent;
    [...document.querySelectorAll("#view .rows a")].find(x => x.textContent.startsWith("Tones")).click();
    (await until(() => q(".actions .primary"), "saved album")).click();
    const a = $("audio"); await until(() => a.currentTime > 0.5, "playing");
    const r = { list, blob: a.src.startsWith("blob:") };
    a.currentTime = 20; await w(600); r.seek = a.currentTime >= 20;
    $("open").click(); q('[data-pane="lyrics"]').click(); await until(() => q(".lines"), "lyrics"); r.lyrics = q(".lines").textContent.includes("Word by word");
    r.art = $("bigCover").src.startsWith("blob:") && $("bigCover").naturalWidth > 0;
    r.titles = [];
    for (let i = 0; i < 3; i++) { const before = $("nowTitle").textContent; a.currentTime = a.duration - 0.5;
      await until(() => $("nowTitle").textContent !== before && a.currentTime > 0.3 && !a.paused, "next song"); r.titles.push($("nowTitle").textContent.slice(0, 9)); }
    a.currentTime = 0; await w((a.duration / 2 + 2) * 1000); // a play counts only when really heard
    r.plays = JSON.parse(localStorage.getItem("discus.plays") || "[]").length;
    $("close").click(); return r;`);
  assert.match(gone.list, /Tones4 songs.*E2E1 song|E2E1 song.*Tones4 songs/);
  assert.ok(gone.blob && gone.seek && gone.lyrics && gone.art, JSON.stringify(gone));
  assert.deepEqual(gone.titles, ["Plain Lin", "Opus Song", "A very lo"]);
  assert.ok(gone.plays > 0, "a play heard offline is kept");
  step("server off: app opens, saved album plays, advances, seeks, shows lyrics and cover");

  await network(true);
  await reload();
  assert.equal(await run(`await w(500); return location.hash + " " + $("title").textContent;`), "#saved Saved offline");
  await network(false);
  step("no connection: opens on the saved list");

  await serverOn();
  await reload();
  await run(`await until(() => !JSON.parse(localStorage.getItem("discus.plays") || "[]").length, "plays sent");`);
  step("server back: kept plays are sent");

  await run(`await go("#saved"); [...document.querySelectorAll("#view .rows a")].find(x => x.textContent.startsWith("Tones")).click();
    (await until(() => [...document.querySelectorAll(".actions button")].find(b => b.textContent === "Remove"), "remove")).click();
    await until(async () => await count("sets") === 1, "removed");`);
  assert.equal(await run(`await w(500); return await count("songs");`), 1);
  step("removing a set keeps the shared song");

  // slow network: stop a download, then finish it; no format is playable here, so the server converts
  await run(`$("audio").pause(); $("audio").canPlayType = () => "";`);
  await network(false, 60000);
  const stopped = await run(`await go(await album("Tones")); const b = await until(() => q("[data-save]"), "button");
    b.click(); await until(() => /^Saving [1-9]/.test(b.textContent), "first song in"); b.click();
    await until(() => b.textContent === "Save offline", "stopped"); await w(500);
    return [await count("songs"), await count("sets")];`);
  assert.deepEqual(stopped, [1, 1]);
  await network(false);
  await run(`q("[data-save]").click(); await until(() => q("[data-save]").textContent === "Saved (remove)", "saved converted");`);
  assert.equal(await run(`return await count("songs");`), 4);
  step("a download can be stopped; converted songs save whole");

  // leave a page while it saves and come back after it is done
  await reload();
  await network(false, 60000);
  await run(`await go("#saved"); const t = await album("Tones"); await go(t);
    (await until(() => [...document.querySelectorAll("[data-save]")][0], "button"));
    q("[data-save]").click(); await until(() => q("[data-save]").textContent === "Save offline", "removed");
    q("[data-save]").click(); await w(300); await go("#albums"); await until(async () => await count("songs") === 4, "done away"); await w(500);
    await go(t); await until(() => q("[data-save]").textContent === "Saved (remove)", "button caught up");`);
  await network(false);
  step("a page left during a save shows the right button on return");

  // one refused play must not hold up the others
  await run(`const id = JSON.parse(localStorage.getItem("discus.queue")).songs[0].id;
    localStorage.setItem("discus.plays", JSON.stringify([{ id: "no-such-song", time: 1 }, { id, time: Date.now() }]));
    dispatchEvent(new Event("online")); await until(() => !JSON.parse(localStorage.getItem("discus.plays")).length, "plays sent past a refused one");`);
  step("a refused play is dropped");

  // keep only Word Times saved, queue the whole album, then let the server stop answering
  await run(`await go(await album("Tones")); (await until(() => q("[data-save]"), "button")).click();
    await until(() => q("[data-save]").textContent === "Save offline", "tones removed");
    q(".actions .primary").click(); await until(() => $("audio").currentTime > 0.3, "album playing");`);
  assert.equal(await run(`return await count("songs");`), 1);
  await serverOff();
  await serverOn({ HANG: "1" });
  await reload();
  const hung = await run(`await go("#saved"); const list = $("view").textContent;
    const a = $("audio"); $("repeat").click(); $("miniPlay").click(); await w(500);
    q('[data-act="next"]').click(); await w(11000); // the request for that song times out
    a.dispatchEvent(new Event("ended")); await until(() => a.src.startsWith("blob:") && a.currentTime > 0.3, "skips to the saved song");
    return { list, title: $("nowTitle").textContent };`);
  assert.match(hung.list, /E2E/);
  assert.equal(hung.title, "Word Times");
  step("server hangs: app opens, saved list is there, queue skips to the saved song");
  await serverOff();
  await serverOn();
  await reload();

  await run(`await go("#settings"); q(".settings input").click(); await until(async () => await count("songs") === 0, "wiped"); await w(800);`);
  assert.deepEqual(await run(`return [await count("songs"), await count("sets"), await count("covers"),
    !!(await navigator.serviceWorker.getRegistration()), await caches.has("discus-shell"), $("audio").src.startsWith("blob:") && !$("audio").paused];`),
    [0, 0, 0, false, false, false]);
  step("turned off: songs, pictures, app copy and service worker are gone");

  assert.deepEqual(problems, [], "page errors");
  console.log("all offline checks passed");
} catch (e) {
  console.error("FAILED:", e.message, problems);
  process.exitCode = 1;
} finally {
  try { await send("Browser.close"); } catch {}
  ws?.close();
  chrome.kill();
  server?.kill();
  await sleep(1000);
  try { rmSync(profile, { recursive: true, force: true }); } catch {}
}
