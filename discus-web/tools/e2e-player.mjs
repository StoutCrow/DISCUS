// The player's modes and newer features, end to end, in a throwaway headless Chromium.
// Needs the test server running. BROWSER=path picks the browser, SHOTS=folder keeps pictures.
import { spawn } from "node:child_process";
import { mkdtempSync, rmSync, writeFileSync, mkdirSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";

const browser = process.env.BROWSER || "C:/Program Files/BraveSoftware/Brave-Browser/Application/brave.exe";
const PORT = Number(process.env.PORT) || 45351, DEBUG = PORT + 1;
const app = `http://127.0.0.1:${PORT}/discus/`, shots = process.env.SHOTS;
const sleep = ms => new Promise(r => setTimeout(r, ms));
const server = spawn(process.execPath, [join(import.meta.dirname, "serve.mjs")], { stdio: "ignore", env: { ...process.env, PORT } });
const profile = mkdtempSync(join(tmpdir(), "discus-e2e-"));
const chrome = spawn(browser, ["--headless=new", `--remote-debugging-port=${DEBUG}`, `--user-data-dir=${profile}`,
  "--autoplay-policy=no-user-gesture-required", "--no-first-run", "--mute-audio", "about:blank"], { stdio: "ignore" });

let ws, id = 0, failed = 0;
const waiting = new Map(), problems = [];
const send = (method, params = {}) => new Promise((done, fail) => { waiting.set(++id, { done, fail }); ws.send(JSON.stringify({ id, method, params })); });
async function run(body) {
  const r = await send("Runtime.evaluate", { awaitPromise: true, returnByValue: true, expression: `(async () => {
    const $ = i => document.getElementById(i), w = ms => new Promise(x => setTimeout(x, ms)), q = s => document.querySelector(s), all = s => [...document.querySelectorAll(s)];
    const set = (k, v) => localStorage.setItem("discus." + k, JSON.stringify(v)), get = k => JSON.parse(localStorage.getItem("discus." + k));
    const go = async h => { location.hash = h; await w(900); };
    const until = async (f, what) => { for (let i = 0; i < 100; i++) { const v = await f(); if (v) return v; await w(100); } throw new Error("timed out: " + what); };
    const ok = (v, what) => { if (!v) throw new Error(what); };
    const item = text => all("#menu .item, #menu button").find(b => b.textContent.includes(text));
    const album = async name => { await go("#albums"); (await until(() => all("#view .grid a").find(a => a.querySelector("b").textContent === name), name)).click(); await until(() => q(".head .primary"), "album page"); };
    const pick = async (sel, v) => { sel.value = v; sel.dispatchEvent(new Event("change")); await w(150); };
    ${body}
  })()` });
  if (r.exceptionDetails) throw new Error(r.exceptionDetails.exception?.description || r.exceptionDetails.text);
  return r.result.value;
}
const shot = async name => {
  if (!shots) return;
  mkdirSync(shots, { recursive: true });
  writeFileSync(join(shots, `${name}.jpg`), Buffer.from((await send("Page.captureScreenshot", { format: "jpeg", quality: 70 })).data, "base64"));
};
const step = async (what, body, picture) => {
  try { const said = await run(body); console.log("ok -", what, said ?? ""); }
  catch (e) { failed++; console.log("NOT OK -", what, "-", e.message.split("\n").slice(0, 3).join(" ")); }
  if (picture) await shot(picture);
};

try {
  let targets;
  for (let i = 0; i < 60 && !targets; i++) { await sleep(200); targets = await fetch(`http://127.0.0.1:${DEBUG}/json/list`).then(r => r.json()).catch(() => null); }
  ws = new WebSocket(targets.find(t => t.type === "page").webSocketDebuggerUrl);
  await new Promise(r => (ws.onopen = r));
  ws.onmessage = e => {
    const m = JSON.parse(e.data);
    if (m.id) { const p = waiting.get(m.id); waiting.delete(m.id); m.error ? p.fail(new Error(m.error.message)) : p.done(m.result); }
    else if (m.method === "Runtime.exceptionThrown") problems.push(m.params.exceptionDetails.exception?.description || m.params.exceptionDetails.text);
    else if (m.method === "Log.entryAdded" && m.params.entry.level === "error") problems.push(m.params.entry.text + " " + (m.params.entry.url || ""));
  };
  await send("Runtime.enable"); await send("Log.enable"); await send("Page.enable");
  await send("Emulation.setDeviceMetricsOverride", { width: 390, height: 844, deviceScaleFactor: 2, mobile: true });
  await send("Page.navigate", { url: app }); await sleep(1500);

  await step("sign in", `const f = $("login"); f.u.value = "admin"; f.p.value = "discus-test"; f.requestSubmit(); await until(() => !$("app").hidden && q("#tabs"), "signed in"); for (let i = 0; i < 6 && !q("#view .grid"); i++) { await w(1500); await go("#home"); q("#tabs a").click(); } ok(q("#view .grid"), "empty library");`, "home");
  await step("the tour opens on Home and points at each control", `
    await until(() => q("#tour"), "tour"); const at = () => { const r = q("#tour .ring").getBoundingClientRect(); return [r.x + r.width / 2, r.y + r.height / 2]; };
    for (const [n, sel] of [["Library", "#libraryTab"], ["Settings", "#gear"], ["Play something", "#view .bar .primary"]]) {
      ok($("tourTitle").textContent === n, n + ", said: " + $("tourTitle").textContent); const r = q(sel).getBoundingClientRect(), [x, y] = at(); ok(Math.abs(x - r.x - r.width / 2) < 2 && Math.abs(y - r.y - r.height / 2) < 2, "ring is off " + sel);
      const c = q("#tour .card").getBoundingClientRect(); ok(c.x >= 0 && c.right <= innerWidth && c.y >= 0 && c.bottom <= innerHeight, "label off screen at " + n);
      if (n !== "Play something") q("#tour .primary").click();
    }
    q("#tour .moves button:nth-of-type(2)").click(); ok($("tourTitle").textContent === "Settings", "Back");`, "tour-home");
  await step("and goes on in the player", `q("#tour .primary").click(); q("#tour .primary").click(); await w(100); ok(!q("#tour") && get("tour") === "player", "closed"); await album("Tones"); q(".head .primary").click(); await until(() => !$("audio").paused, "playing"); $("open").click(); await until(() => q("#tour"), "tour"); ok($("tourTitle").textContent === "Simple and Complex", $("tourTitle").textContent); ok(!$("audio").paused, "the music plays on"); q("#tour .primary").click(); await w(200);`, "tour-player");
  await send("Input.dispatchKeyEvent", { type: "keyDown", key: "Escape", code: "Escape", windowsVirtualKeyCode: 27 });
  await step("Esc skips it for good, and only it", `await w(200); ok(!q("#tour") && get("tour") === "done" && !$("player").hidden, get("tour")); $("close").click(); $("open").click(); await w(700); ok(!q("#tour"), "again"); $("close").click();`);
  await step("Settings plays it again", `await go("#settings"); all("button").find(b => b.textContent === "Feature tour").click(); await until(() => q("#tour"), "tour"); all("#tour button").find(b => b.textContent === "Skip").click(); await w(100); ok(get("tour") === "done", "skipped"); await go("#albums"); await go("#home"); await w(500); ok(!q("#tour"), "again");`);
  await step("Simple: plain cover, no Analog, no sweep", `
    set("analog", true); await album("Tones"); q(".head .primary").click(); await until(() => !$("audio").paused, "playing");
    $("open").click(); await w(700);
    ok(q("#player").dataset.look === "simple", "look"); ok($("stage").hidden, "machine shows in Simple"); ok(!$("bigCover").hidden, "no cover");
    ok(getComputedStyle($("bigCover")).borderRadius === "0px", "round corners"); ok(getComputedStyle($("wave")).display === "none", "waveform in Simple");
    $("more").click(); ok(!item("Analog") && !item("Visualizer"), "Complex options in Simple's menu"); $("menu").close();`, "simple");
  await step("Simple lyrics: the line is bold and nothing else", `
    q('[data-pane="lyrics"]').click(); const line = await until(() => q("#lyrics .synced > .on"), "a line");
    ok(!line.children.length, "word parts"); ok(getComputedStyle(line).transform === "none", "moved"); ok(+getComputedStyle(line).fontWeight === 700, "weight");
    q('.top [data-pane="cover"]').click();`);
  await step("Complex: the song's own waveform, from the real sound", `
    set("analog", false); $("more").click(); all("#menu .seg button").find(b => b.textContent === "Complex").click(); $("menu").close();
    ok(q("#player").dataset.look === "complex", "look"); const first = await until(() => $("wave").dataset.at, "stand-in");
    await until(() => $("wave").dataset.at !== first, "the song's own"); ok(!$("viz").hidden, "no visualizer");`, "complex");
  for (const v of ["grooves", "orbit", "landscape", "ink", "aurora", "ripples", "pixels", "particles", "bars"])
    await step("visualizer " + v, `$("more").click(); await pick(item("Visualizer").querySelector("select"), "${v}"); $("menu").close(); await w(900);
      const c = $("viz"), d = c.getContext("2d").getImageData(0, 0, c.width, c.height).data; let lit = 0; for (let i = 3; i < d.length; i += 400) if (d[i]) lit++; ok(lit > 5, "empty"); return lit;`, "viz-" + v);
  await step("cover styles", `$("more").click(); all("#menu .seg button").find(b => b.textContent === "Spinning disc").click(); $("menu").close(); await w(300);
    const r = $("bigCover").getBoundingClientRect(); ok(Math.abs(r.width - r.height) < r.width * 0.45, "not round " + r.width + "x" + r.height); ok(getComputedStyle($("bigCover")).borderRadius === "50%", "corner");`, "cover-disc");
  await step("Complex lyrics light up word by word", `q('[data-pane="lyrics"]').click(); await until(() => q("#lyrics .synced > .on span"), "words");`, "complex-lyrics"); await step("back to the cover", `q('.top [data-pane="cover"]').click();`);
  await step("Analog in Complex", `$("more").click(); item("Analog").querySelector("input").click(); await w(200); $("menu").close(); ok(!$("stage").hidden, "no machine");`, "analog");
  await step("full screen shows the clock and leaves on a tap", `$("more").click(); item("Full screen").click(); await w(1200); ok(q("#player").dataset.full, "not full"); ok($("fullClock").textContent, "clock"); ok(getComputedStyle(q(".deck")).display === "none", "controls");`, "full");
  await step("leave full screen", `document.body.dispatchEvent(new PointerEvent("pointerdown", { bubbles: true, cancelable: true })); await w(100); ok(!q("#player").dataset.full, "still full"); document.body.click();`);
  await step("speed keeps for the next song", `$("more").click(); await pick(item("Speed").querySelector("select"), "1.5"); $("menu").close(); q('[data-act="next"]').click(); await w(800); ok($("audio").playbackRate === 1.5, "speed " + $("audio").playbackRate);
    $("more").click(); await pick(item("Speed").querySelector("select"), "1"); $("menu").close();`);
  await step("sleep timer at the end of the song", `$("more").click(); await pick(item("Sleep timer").querySelector("select"), "end"); $("menu").close(); const t = $("nowTitle").textContent;
    $("audio").currentTime = $("audio").duration - 0.6; await until(() => $("nowTitle").textContent !== t, "next song ready"); await w(400); ok($("audio").paused, "plays on"); $("play").click(); await w(500);`);
  await step("rate a song", `$("more").click(); item("Rate").click(); await w(150); item("4 stars").click(); await w(700); ok(get("queue").songs.some(s => s.userRating === 4), "not kept");`);
  await step("Auto DJ fills the queue", `$("more").click(); item("Auto DJ").click(); await until(() => get("queue").songs.length > 3, "more songs"); ok(get("queue").autoDj, "off"); return get("queue").songs.length + " songs";`);
  await step("keep playing adds songs on the last one", `$("close").click(); await album("Tones"); q("#view .songs .song-play").click(); $("open").click(); q('.top [data-pane="queue"]').click(); (await until(() => q(".queue-head button"), "clear")).click(); q('.top [data-pane="cover"]').click(); $("close").click(); await until(() => get("queue").songs.length > 1, "similar songs"); return get("queue").songs.length + " songs";`);
  await step("no list left from an earlier run", `const a = get("auth"); const ask = async (m, more = {}) => (await (await fetch("/music/rest/" + m + "?" + new URLSearchParams({ u: a.u, t: a.t, s: a.s, v: "1.16.1", c: "e2e", f: "json", ...more }))).json())["subsonic-response"];
    for (const p of (await ask("getPlaylists")).playlists.playlist || []) if (p.name.startsWith("E2E")) await ask("deletePlaylist", { id: p.id });`);
  await step("a song's labels come from its title", `await album("Tones"); ok(all("#view .songs .edition-badge").map(b => b.textContent).join() === "Remaster,Live", all("#view .songs .edition-badge").map(b => b.textContent).join());`, "labels");
  await step("a CD asked of the PC is a hidden list", `await album("Tones"); (await until(() => all(".head .actions button").find(b => b.textContent === "More"), "More")).click(); (await until(() => item("Burn to CD"), "burn")).click();
    const a = get("auth"), ask = async (m, more = {}) => (await (await fetch("/music/rest/" + m + "?" + new URLSearchParams({ u: a.u, t: a.t, s: a.s, v: "1.16.1", c: "e2e", f: "json", ...more }))).json())["subsonic-response"];
    const list = await until(async () => ((await ask("getPlaylists")).playlists.playlist || []).find(p => p.name === "Discus burn: Tones"), "list"); ok(list.songCount === 4, "songs " + list.songCount);
    await go("#playlists"); await w(500); ok(!$("view").textContent.includes("burn"), "shown"); await ask("deletePlaylist", { id: list.id });`);
  await step("playlist: make, arrange, rename, delete", `
    await album("Tones"); (await until(() => q("#view .songs .row-more"), "songs")).click(); (await until(() => item("Add to playlist"), "song menu")).click(); (await until(() => item("New playlist"), "picker")).click(); await w(150);
    (await until(() => q("#menu input"), "name")).value = "E2E list"; q("#menu form").requestSubmit(); await until(() => !$("menu").open || item("E2E list"), "made"); $("menu").close(); await w(300);
    all("#view .songs .row-more")[1].click(); (await until(() => item("Add to playlist"), "second song menu")).click(); (await until(() => item("E2E list"), "list")).click(); await w(700);
    await go("#playlists"); (await until(() => all("#view .rows a").find(a => a.textContent.includes("E2E list")), "listed")).click(); await until(() => all("#view .songs li").length === 2, "two songs");
    const first = q("#view .songs b").textContent; (await until(() => all(".head .actions button").find(b => b.textContent === "Edit"), "Edit")).click(); (await until(() => item("Move or remove"), "edit menu")).click(); await until(() => q(".queue-list"), "arrange");
    (await until(() => q('#view [aria-label^="Move down"]'), "Move down")).click(); (await until(() => all("#view button").find(b => b.textContent === "Save"), "Save")).click(); await until(() => location.hash.startsWith("#playlist/") && all("#view .songs li").length === 2, "saved");
    ok(q("#view .songs b").textContent !== first, "same order");
    (await until(() => all(".head .actions button").find(b => b.textContent === "Edit"), "Edit")).click(); item("Rename").click(); q("#menu input").value = "E2E renamed"; q("#menu form").requestSubmit(); await until(() => $("title").textContent === "E2E renamed", "renamed");
    window.confirm = () => true; (await until(() => all(".head .actions button").find(b => b.textContent === "Edit"), "Edit")).click(); item("Delete").click(); await until(() => location.hash === "#playlists", "deleted"); await w(600); ok(!$("view").textContent.includes("E2E renamed"), "still listed");`);
  await step("listening stats", `await go("#listening"); await until(() => !q("#view .skeleton") && $("view").textContent.length > 20, "stats"); return $("view").textContent.slice(0, 60);`, "listening");
  await step("turntable wall", `await go("#wall"); await until(() => all(".wall button").length > 5, "records");`, "wall");
  await step("spin tonight", `await go("#home"); (await until(() => all("#view .rows button").find(b => b.textContent === "Spin tonight"), "row")).click(); await until(() => q(".spin-pick b"), "a pick"); $("menu").close();`);
  await step("radio: add a station and see it", `await go("#radio"); const f = await until(() => q("#view form"), "form"); if (!$("view").textContent.includes("E2E FM")) { f.querySelectorAll("input")[0].value = "E2E FM"; f.querySelectorAll("input")[1].value = "https://127.0.0.1:1/x"; f.requestSubmit(); } await until(() => q("#view .rows")?.textContent.includes("E2E FM"), "station");`, "radio");
  await step("artist page opens", `await go("#artists"); (await until(() => q("#view .rows a"), "artists")).click(); await until(() => q("#view .grid a"), "albums");`);
  await step("another device's queue is offered", `
    const a = get("auth"), id = get("queue").songs[0].id; $("audio").pause(); await w(1500);
    await fetch("/music/rest/savePlayQueue?" + new URLSearchParams({ u: a.u, t: a.t, s: a.s, v: "1.16.1", c: "Disctop test", f: "json", id, current: id, position: 30000 }));
    document.dispatchEvent(new Event("visibilitychange")); await until(() => !$("handoff").hidden && $("handoff").textContent.includes("Continue from Disctop test"), "offer, shown: " + $("handoff").textContent);`, "handoff");
  await step("and carries on at its place", `q("#handoff .primary").click(); await until(() => $("audio").currentTime > 29, "place"); return $("audio").currentTime;`);
  await step("the offer leaves when another song starts here", `
    const a = get("auth"), songs = get("queue").songs; $("audio").pause(); await w(1500); $("close").click(); await album("Tones"); const other = all("#view .songs .song-play").at(-1), id = all("#view .songs [data-song]")[0].dataset.song;
    await fetch("/music/rest/savePlayQueue?" + new URLSearchParams({ u: a.u, t: a.t, s: a.s, v: "1.16.1", c: "Disctop test", f: "json", id, current: id, position: 9000 }));
    document.dispatchEvent(new Event("visibilitychange")); await until(() => !$("handoff").hidden, "offer");
    other.click(); await until(() => $("handoff").hidden, "gone"); $("audio").pause(); document.dispatchEvent(new Event("visibilitychange")); await w(900); ok($("handoff").hidden, "offered twice"); $("open").click();`);
  await step("settings page", `await go("#settings"); await until(() => q(".settings"), "settings"); ok($("view").textContent.includes("Reactivity") || q('[aria-label="Reactivity"]'), "options");`, "settings");
  await step("light theme and a fixed accent", `set("theme", "light"); set("accent", "teal"); location.reload();`);
  await sleep(2000);
  await step("accent on the whole app", `await until(() => q("#view .grid, #view .settings"), "page"); const c = getComputedStyle(document.documentElement).getPropertyValue("--accent"); ok(c.includes("18 134 140"), c); $("open").click(); await w(800);`, "light");
} finally {
  const noise = /127\.0\.0\.1:1\/|ERR_CONNECTION_REFUSED|favicon/;
  const real = [...new Set(problems)].filter(p => !noise.test(p));
  if (real.length) { failed++; console.log("page errors:\n" + real.join("\n")); }
  console.log(failed ? `${failed} FAILED` : "all passed");
  ws?.close(); chrome.kill(); server.kill();
  await sleep(500);
  try { rmSync(profile, { recursive: true, force: true }); } catch {}
  process.exit(failed ? 1 : 0);
}
