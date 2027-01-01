// Draws one MilkDrop frame for each message from Disctop, which sends the sound as it is heard. Nothing runs on its own.
"use strict";
const api = window.butterchurn.default || window.butterchurn;
const presets = (window.butterchurnPresets.default || window.butterchurnPresets).getPresets();
const names = Object.keys(presets);
const canvas = document.querySelector("canvas");
const size = () => {
  const scale = Math.min(window.devicePixelRatio, 1920 / Math.max(1, innerWidth));
  return [Math.max(2, Math.round(innerWidth * scale)), Math.max(2, Math.round(innerHeight * scale))];
};
[canvas.width, canvas.height] = size();
const view = api.createVisualizer(new AudioContext(), canvas, { width: canvas.width, height: canvas.height });
const every = 20, blend = 2.7; // seconds
let at = -1, shown = 0;
function next(seconds) {
  let pick = Math.floor(Math.random() * names.length);
  if (pick === at) pick = (pick + 1) % names.length;
  at = pick;
  shown = 0;
  view.loadPreset(presets[names[at]], seconds);
}
next(0);
addEventListener("resize", () => {
  [canvas.width, canvas.height] = size();
  view.setRendererSize(canvas.width, canvas.height);
});
const mono = new Uint8Array(1024), left = new Uint8Array(1024), right = new Uint8Array(1024);
window.chrome.webview.addEventListener("message", e => {
  if (e.data === "next") return next(blend);
  const [seconds, sound] = e.data.split(":");
  const bytes = atob(sound);
  for (let i = 0; i < 1024; i++) {
    mono[i] = bytes.charCodeAt(i);
    left[i] = bytes.charCodeAt(1024 + i);
    right[i] = bytes.charCodeAt(2048 + i);
  }
  const dt = Number(seconds);
  shown += dt;
  if (shown > every) next(blend);
  view.render({ elapsedTime: dt, audioLevels: { timeByteArray: mono, timeByteArrayL: left, timeByteArrayR: right } });
});