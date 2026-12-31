// Stream Deck keys for Disctop. No packages: Node's own WebSocket talks to Stream Deck and a
// loopback socket talks to the app, which writes its port and secret to control.json at each start.
"use strict";
const fs = require("node:fs");
const net = require("node:net");
const path = require("node:path");

const arg = (name) => process.argv[process.argv.indexOf(name) + 1];
const controlFile = process.env.DISCUS_CONTROL_FILE ||
    path.join(process.env.APPDATA || "", "DiscusDesktop", "control.json");

const keys = new Map(); // context -> { action, settings }
let state = null;       // what the app last said; null while it is not there

// ---- the app ----

let app = null;
let nextId = 1;
let retry = 1000;
const waiting = new Map(); // request id -> resolve

function connectApp() {
    let info;
    try {
        info = JSON.parse(fs.readFileSync(controlFile, "utf8"));
    } catch {
        return later();
    }
    const socket = net.connect(info.port, "127.0.0.1");
    let buffer = "";
    socket.setEncoding("utf8");
    socket.on("connect", () => socket.write(JSON.stringify({ token: info.token }) + "\n"));
    socket.on("data", (data) => {
        buffer += data;
        let end;
        while ((end = buffer.indexOf("\n")) >= 0) {
            const line = buffer.slice(0, end);
            buffer = buffer.slice(end + 1);
            let message;
            try {
                message = JSON.parse(line);
            } catch {
                continue;
            }
            if (message.state) {
                state = message.state;
                renderAll();
            } else if (message.reply !== undefined) {
                waiting.get(message.reply)?.(message);
                waiting.delete(message.reply);
            } else if (message.ok) {
                app = socket;
                retry = 1000;
            }
        }
    });
    socket.on("error", () => {});
    socket.on("close", () => {
        app = null;
        state = null;
        for (const resolve of waiting.values()) resolve({ ok: false });
        waiting.clear();
        renderAll();
        later();
    });
}

function later() {
    setTimeout(connectApp, retry);
    retry = Math.min(retry * 2, 5000);
}

function ask(cmd, extra) {
    if (!app) return Promise.resolve({ ok: false });
    const id = nextId++;
    return new Promise((resolve) => {
        waiting.set(id, resolve);
        app.write(JSON.stringify({ id, cmd, ...extra }) + "\n");
    });
}

// ---- pictures ----

const shapes = {
    playpause: '<path d="M18 18l22 18-22 18z"/><path d="M45 18h5v36h-5zM55 18h5v36h-5z"/>',
    next: '<path d="M16 18l28 18-28 18zM48 18h7v36h-7z"/>',
    previous: '<path d="M56 18L28 36l28 18zM17 18h7v36h-7z"/>',
    volumeup: '<path d="M10 28h10l14-12v40L20 44H10z"/><path d="M42 33h8v-8h6v8h8v6h-8v8h-6v-8h-8z"/>',
    volumedown: '<path d="M10 28h10l14-12v40L20 44H10z"/><path d="M42 33h22v6H42z"/>',
    shuffle: '<path fill="none" stroke="#fff" stroke-width="5" d="M12 22h10l26 28h10M12 50h10l8-9M40 31l8-9h10"/>' +
        '<path d="M55 14l11 8-11 8zM55 42l11 8-11 8z"/>',
    repeat: '<path fill="none" stroke="#fff" stroke-width="5" d="M16 42V30a8 8 0 018-8h30M56 30v12a8 8 0 01-8 8H18"/>' +
        '<path d="M50 13l13 9-13 9zM22 41L9 50l13 9z"/>',
    one: '<path d="M34 30l6-2v17h-5V34l-3 1z"/>',
    star: '<path d="M36 12l7.4 15.6 16.6 2.2-12.2 11.8 3.1 16.9L36 50.200000000000003 21.1 58.500000000000007l3.1-16.9L12 29.8l16.6-2.2z"/>',
    hollowStar: '<path fill="none" stroke="#fff" stroke-width="4" d="M36 14l6.8 14.3 15.2 2-11.2 10.8 2.8 15.4L36 49l-13.600000000000001 7.500000000000001 2.8-15.4L14 30.3l15.2-2z"/>',
    playlist: '<path d="M12 18h38v6H12zM12 32h38v6H12zM12 46h22v6H12z"/><path d="M46 42l18 11-18 11z"/>',
};

function picture(shape, opacity) {
    const svg = `<svg xmlns="http://www.w3.org/2000/svg" width="72" height="72" viewBox="0 0 72 72">` +
        `<g fill="#fff" opacity="${opacity}">${shape}</g></svg>`;
    return "data:image/svg+xml;base64," + Buffer.from(svg).toString("base64"); // Stream Deck documents base64 only
}

/** The picture and words for one key; an undefined title leaves whatever the person typed. */
function face(action, settings) {
    const off = state ? 1 : 0.3; // dim: the app is not running
    switch (action) {
        case "playpause":
            if (state?.cover) return { image: state.cover, title: state.playing ? undefined : "Paused" };
            return { image: picture(shapes.playpause, off) };
        case "shuffle":
            return { image: picture(shapes.shuffle, state?.shuffle ? 1 : 0.3) };
        case "repeat": {
            const on = state && state.repeat !== "off";
            return { image: picture(shapes.repeat + (state?.repeat === "one" ? shapes.one : ""), on ? 1 : 0.3) };
        }
        case "star":
            return { image: picture(state?.starred ? shapes.star : shapes.hollowStar, off) };
        case "playlist":
            return { image: picture(shapes.playlist, off), title: settings.name };
        default:
            return { image: picture(shapes[action], off) };
    }
}

// ---- Stream Deck ----

let deck = null;
const shown = new Map(); // context -> the last face sent, so an unchanged key is left alone

const send = (message) => deck.send(JSON.stringify(message));

function render(context) {
    const key = keys.get(context);
    if (!key) return;
    const { image, title } = face(key.action, key.settings);
    const next = JSON.stringify([image, title]);
    if (shown.get(context) === next) return;
    shown.set(context, next);
    send({ event: "setImage", context, payload: { image } });
    send({ event: "setTitle", context, payload: title === undefined ? {} : { title } });
}

const renderAll = () => { for (const context of keys.keys()) render(context); };

async function press(context) {
    const key = keys.get(context);
    if (!key) return;
    const reply = key.action === "volumeup" ? await ask("volume", { delta: 5 })
        : key.action === "volumedown" ? await ask("volume", { delta: -5 })
        : key.action === "playlist" ? await ask("play", { list: key.settings.list })
        : await ask(key.action === "playpause" ? "playPause" : key.action); // action ids must be lower case
    if (!reply.ok) send({ event: "showAlert", context });
}

async function sendLists(context) {
    const reply = await ask("lists");
    send({ event: "sendToPropertyInspector", context, payload: { lists: reply.lists ?? null } });
}

function received(message) {
    const { event, context, payload } = message;
    const action = message.action?.slice(message.action.lastIndexOf(".") + 1);
    switch (event) {
        case "willAppear":
        case "didReceiveSettings":
            keys.set(context, { action, settings: payload.settings ?? {} });
            shown.delete(context);
            render(context);
            break;
        case "willDisappear":
            keys.delete(context);
            shown.delete(context);
            break;
        case "keyDown":
            press(context);
            break;
        case "propertyInspectorDidAppear":
        case "sendToPlugin":
            sendLists(context);
            break;
    }
}

deck = new WebSocket(`ws://127.0.0.1:${arg("-port")}`);
deck.addEventListener("open", () => {
    send({ event: arg("-registerEvent"), uuid: arg("-pluginUUID") });
    connectApp();
});
deck.addEventListener("message", (e) => received(JSON.parse(e.data)));
deck.addEventListener("close", () => process.exit(0));
