import { test } from "node:test";
import assert from "node:assert/strict";
import http from "node:http";
import { mkdtemp, mkdir, readFile, writeFile, rm } from "node:fs/promises";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { handler } from "../shelves/server.mjs";
import { GOOD, bookResults, bookSearchUrl, coverUrl, deviceKind, parseFile, winners } from "../public/shelf.js";

const listen = server => new Promise(done => server.listen(0, "127.0.0.1", () => done(`http://127.0.0.1:${server.address().port}`)));

test("the synced shelves go only to an allowed, signed-in user, and merge as the player reads them", async t => {
  const dir = await mkdtemp(join(tmpdir(), "shelves-"));
  await mkdir(join(dir, "discs"));
  const file = (device, ...lines) =>
    [{ type: "discus-titles", version: 1, device }, ...lines].map(l => JSON.stringify(l)).join("\n") + "\n";
  await writeFile(join(dir, "discs", "titles-pc.jsonl"), file("pc", { kind: "card", format: "Pokemon", title: "Mew", changedAt: 1 }));
  await writeFile(join(dir, "discs", "titles-phone.sync-conflict-1.jsonl"), file("phone", { kind: "card", format: "x", title: "No", changedAt: 1 }));

  // stands in for Navidrome: 200 either way, as the real one answers
  const navidrome = http.createServer((req, res) =>
    res.end(JSON.stringify({ "subsonic-response": { status: new URL(req.url, "http://x").searchParams.get("t") === "good" ? "ok" : "failed" } })));
  const service = http.createServer(handler({ dir, navidrome: await listen(navidrome), users: ["me"] }));
  const at = await listen(service);
  t.after(async () => { navidrome.close(); service.close(); await rm(dir, { recursive: true }); });

  const ask = (query, init) => fetch(`${at}/shelves?${query}`, init);
  assert.equal((await ask("")).status, 401);
  assert.equal((await ask("u=me&t=bad&s=1")).status, 401);
  assert.equal((await ask("u=other&t=good&s=1")).status, 403);
  assert.equal((await ask("u=me&t=good&s=1", { method: "PUT" })).status, 405);

  const web = "11111111-2222-3333-4444-555555555555";
  const send = (body, type = "application/json", query = "u=me&t=good&s=1") =>
    ask(query, { method: "POST", headers: { "Content-Type": type }, body: JSON.stringify(body) }).then(r => r.status);
  const card = { kind: "card", format: "Pokemon", title: "Eevee", changedAt: 2 };
  const mine = { device: web, files: { titles: [card] } };
  assert.equal(await send(mine, "application/json", "u=me&t=bad&s=1"), 401);
  assert.equal(await send(mine, "text/plain"), 415);
  assert.equal(await send({ device: "../../pc", files: {} }), 400);
  assert.equal(await send({ device: web, files: { steam: [card] } }), 400);
  assert.equal(await send(mine), 200);
  const written = () => readFile(join(dir, "discs", `titles-${web}.jsonl`), "utf8");
  assert.equal(parseFile("titles", await written()).lines[0].title, "Eevee");
  assert.equal(await send({ device: web, files: { titles: [] } }), 200); // an emptied browser
  assert.match(await written(), /Eevee/);
  await writeFile(join(dir, "discs", `titles-${web}.jsonl`), file(web, card)); // now headed as another app's
  assert.equal(await send(mine), 409);
  await rm(join(dir, "discs", `titles-${web}.jsonl`));

  const files = await (await ask("u=me&t=good&s=1")).json();
  assert.equal(files.titles.length, 1);
  assert.deepEqual([...winners("titles", [], files.titles.map(x => parseFile("titles", x)), "web").values()].map(l => l.title), ["Mew"]);
  assert.deepEqual(files.discs, []);
});

test("a device of either kind is shown, and a new line gets the kind of its format", () => {
  assert.ok(GOOD.titles({ kind: "tech", format: "phone", title: "Model T5" }));
  assert.equal(deviceKind("player"), "tech");
  assert.equal(deviceKind("handheld"), "console");
});

test("a book is looked up by ISBN first, and its cover is kept as Open Library's number", () => {
  assert.equal(new URL(bookSearchUrl("9780141036144", "x")).searchParams.get("q"), "isbn:9780141036144");
  assert.equal(new URL(bookSearchUrl(undefined, "Dune")).searchParams.get("q"), "Dune");
  assert.deepEqual(bookResults({ docs: [{ title: "Dune", author_name: ["A", "B"], cover_i: 7 }, {}] }),
    [{ title: "Dune", by: "A, B", year: undefined, pages: undefined, cover: 7 }]);
  assert.match(coverUrl(7), /\/b\/id\/7-M\.jpg/);
  assert.equal(coverUrl("https://example.org/a.jpg"), "https://example.org/a.jpg");
});
