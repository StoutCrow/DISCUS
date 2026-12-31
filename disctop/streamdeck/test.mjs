// Runs the plugin against a pretend Stream Deck and a pretend app: node streamdeck/test.mjs
// With DISCUS_CONTROL_FILE set to a running test copy's control.json, `node streamdeck/test.mjs live`
// presses keys against the real app instead.
import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import { createHash } from "node:crypto";
import { once } from "node:events";
import fs from "node:fs";
import http from "node:http";
import net from "node:net";
import os from "node:os";
import path from "node:path";

const plugin = path.join(import.meta.dirname, "com.olipheus.discus.sdPlugin", "plugin.js");
const live = process.argv[2] === "live";
const dir = fs.mkdtempSync(path.join(os.tmpdir(), "discus-plugin-"));
const controlFile = live ? process.env.DISCUS_CONTROL_FILE : path.join(dir, "control.json");

const got = [];   // messages the plugin sent to Stream Deck
let toPlugin;     // sends one to the plugin
async function until(what, find, ms = 15000) {
    for (const end = Date.now() + ms; Date.now() < end; await new Promise((r) => setTimeout(r, 25))) {
        const found = find();
        if (found) return found;
    }
    throw new Error("timed out waiting for " + what);
}
const sent = (event, context, from = 0) => got.slice(from).filter((m) => m.event === event && m.context === context);

// ---- pretend Stream Deck: just enough of a WebSocket server ----

const deck = http.createServer();
deck.on("upgrade", (req, socket) => {
    const accept = createHash("sha1").update(req.headers["sec-websocket-key"] + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11").digest("base64");
    socket.write("HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: " + accept + "\r\n\r\n");
    let buffer = Buffer.alloc(0);
    socket.on("error", () => {});
    socket.on("data", (data) => {
        buffer = Buffer.concat([buffer, data]);
        for (;;) {
            if (buffer.length < 6) return;
            let length = buffer[1] & 127, at = 2;
            if (length === 126) { length = buffer.readUInt16BE(2); at = 4; }
            else if (length === 127) { length = Number(buffer.readBigUInt64BE(2)); at = 10; }
            if (buffer.length < at + 4 + length) return;
            const mask = buffer.subarray(at, at + 4);
            const body = Buffer.from(buffer.subarray(at + 4, at + 4 + length).map((b, i) => b ^ mask[i % 4]));
            const opcode = buffer[0] & 15;
            buffer = buffer.subarray(at + 4 + length);
            if (opcode === 1) got.push(JSON.parse(body));
        }
    });
    toPlugin = (message) => {
        const body = Buffer.from(JSON.stringify(message));
        const head = body.length < 126 ? Buffer.from([0x81, body.length]) : Buffer.from([0x81, 126, body.length >> 8, body.length & 255]);
        socket.write(Buffer.concat([head, body]));
    };
});

// ---- pretend app ----

const asked = [];
let client;
let server;
const cover = "data:image/png;base64," + "A".repeat(40000); // larger than one network packet
const state = { title: "Song", artist: "Someone", playing: true, shuffle: false, repeat: "off", starred: false, volume: 50, cover };

async function startApp(token) {
    server = net.createServer((socket) => {
        let buffer = "", signedIn = false;
        socket.on("error", () => {});
        socket.on("data", (data) => {
            buffer += data;
            let end;
            while ((end = buffer.indexOf("\n")) >= 0) {
                const message = JSON.parse(buffer.slice(0, end));
                buffer = buffer.slice(end + 1);
                if (!signedIn) {
                    if (message.token !== token) return socket.destroy();
                    signedIn = true;
                    client = socket;
                    socket.write('{"ok":true}\n' + JSON.stringify({ state }) + "\n");
                } else {
                    asked.push(message);
                    const reply = { reply: message.id, ok: message.list !== "gone" };
                    if (message.cmd === "lists") reply.lists = [{ id: "mix:unplayed", name: "Unplayed", mix: true }];
                    socket.write(JSON.stringify(reply) + "\n");
                }
            }
        });
    }).listen(0, "127.0.0.1");
    await once(server, "listening");
    fs.writeFileSync(controlFile, JSON.stringify({ port: server.address().port, token }));
}

// ---- the run ----

const names = ["playpause", "next", "previous", "volumeup", "volumedown", "shuffle", "repeat", "star", "playlist"];
const actionOf = { playpause: "playPause", volumeup: "volumeUp", volumedown: "volumeDown" };
const manifest = JSON.parse(fs.readFileSync(path.join(path.dirname(plugin), "manifest.json"), "utf8"));
assert.deepEqual(manifest.Actions.map((a) => a.UUID.split(".").pop()), names);
for (const action of manifest.Actions)
    for (const file of [action.Icon + ".svg", action.States[0].Image + ".svg", action.PropertyInspectorPath].filter(Boolean))
        assert.ok(fs.existsSync(path.join(path.dirname(plugin), file)), file);

deck.listen(0, "127.0.0.1");
await once(deck, "listening");
if (!live) await startApp("one");
const child = spawn(process.execPath,
    [plugin, "-port", deck.address().port, "-pluginUUID", "id", "-registerEvent", "registerPlugin", "-info", "{}"],
    { env: { ...process.env, DISCUS_CONTROL_FILE: controlFile }, stdio: "inherit" });

const image = (context, from = 0) => {
    const sent_ = sent("setImage", context, from).at(-1)?.payload.image;
    if (sent_ === undefined) return;
    assert.match(sent_, /^data:image\/(png|svg\+xml);base64,/); // the only forms Stream Deck documents
    return sent_.startsWith("data:image/png") ? sent_ : Buffer.from(sent_.split(",")[1], "base64").toString();
};
const title = (context, from = 0) => sent("setTitle", context, from).at(-1)?.payload.title;
const appear = (name, settings = {}, context = name) => toPlugin({
    event: "willAppear", action: "com.olipheus.discus." + name, context, payload: { settings },
});
const press = (context) => toPlugin({ event: "keyDown", action: "x." + context, context, payload: {} });

try {
    await until("registration", () => got.find((m) => m.event === "registerPlugin" && m.uuid === "id"));
    for (const name of names) appear(name, name === "playlist" ? { list: "mix:unplayed", name: "Unplayed" } : {});
    await until("the cover or a lit key", () => image("playpause") && image("next") && !image("next").includes('opacity="0.3"'));

    if (live) {
        toPlugin({ event: "propertyInspectorDidAppear", action: "x.playlist", context: "playlist" });
        const lists = await until("lists", () => sent("sendToPropertyInspector", "playlist").at(-1)?.payload.lists);
        console.log("lists:", lists.map((l) => `${l.mix ? "mix " : ""}${l.name}`).join(", "));
        const chosen = lists.find((l) => !l.mix) ?? lists[0];
        appear("playlist", { list: chosen.id, name: chosen.name }, "chosen");
        for (const context of ["chosen", "playpause", "playpause", "next", "previous", "shuffle", "repeat", "volumedown", "star"]) {
            const from = got.length;
            press(context);
            await new Promise((r) => setTimeout(r, 1500));
            console.log(context.padEnd(10), sent("showAlert", context, from).length ? "REFUSED" : "ok",
                "title:", title("playpause"), "cover:", image("playpause").startsWith("data:image/png"));
        }
    } else {
        assert.equal(image("playpause"), cover);
        assert.equal(title("playpause"), undefined);
        assert.equal(title("playlist"), "Unplayed");
        assert.ok(image("shuffle").includes('opacity="0.3"'));

        for (const name of names) press(name);
        await until("all commands", () => asked.length === names.length);
        assert.deepEqual(asked.map((m) => m.cmd),
            names.map((n) => ({ volumeup: "volume", volumedown: "volume", playlist: "play" }[n] ?? actionOf[n] ?? n)));
        assert.deepEqual(asked.filter((m) => m.cmd === "volume").map((m) => m.delta), [5, -5]);
        assert.equal(asked.at(-1).list, "mix:unplayed");

        appear("playlist", { list: "gone", name: "Old list" }, "stale");
        press("stale");
        await until("an alert for a deleted playlist", () => sent("showAlert", "stale").length);
        assert.equal(sent("showAlert", "next").length, 0);

        toPlugin({ event: "sendToPlugin", action: "x.playlist", context: "playlist", payload: {} });
        await until("lists", () => sent("sendToPropertyInspector", "playlist").at(-1)?.payload.lists?.length === 1);

        let from = got.length;
        client.write(JSON.stringify({ state: { ...state, playing: false, shuffle: true, repeat: "one", starred: true } }) + "\n");
        await until("paused", () => title("playpause", from) === "Paused");
        assert.ok(image("shuffle", from).includes('opacity="1"'));
        assert.equal(sent("setImage", "next", from).length, 0); // unchanged keys are left alone

        // the app closes: keys dim and a press says so
        from = got.length;
        server.close();
        client.destroy();
        await until("dimmed keys", () => image("next", from)?.includes('opacity="0.3"'));
        press("next");
        await until("an alert", () => sent("showAlert", "next", from).length);

        // and comes back on another port with another secret
        from = got.length;
        await startApp("two");
        await until("relit keys", () => image("next", from)?.includes('opacity="1"'));
    }
    console.log("plugin test passed");
} finally {
    child.kill();
    deck.close();
    deck.closeAllConnections();
    server?.close();
    client?.destroy();
    fs.rmSync(dir, { recursive: true, force: true });
}
process.exit(0);
