import test from "node:test";
import assert from "node:assert/strict";
import { PARTS, due, after, place } from "../public/tour.js";

test("opens once: Home first, then the player, and never again after Skip or the end", () => {
  assert.equal(due(null), "home");
  assert.equal(due(after("home", false)), "player");
  assert.equal(due(after("player", false)), null);
  assert.equal(due(after("home", true)), null);
  assert.equal(due(after("player", true)), null);
});

test("seven steps at most, each in a few words", () => {
  const all = Object.values(PARTS).flat();
  assert.ok(all.length <= 7);
  for (const [, , text] of all) assert.ok(text.length <= 75, text);
});

test("the label stays on the screen and off its control", () => {
  const room = { width: 390, height: 844 }, card = { width: 300, height: 150 };
  for (const at of [{ x: 340, y: 10, width: 40, height: 40 }, { x: 130, y: 790, width: 130, height: 50 }, { x: 0, y: 400, width: 390, height: 48 }]) {
    const p = place(at, card, room);
    assert.ok(p.x >= 0 && p.x + card.width <= room.width && p.y >= 0 && p.y + card.height <= room.height);
    assert.ok(p.y >= at.y + at.height || p.y + card.height <= at.y);
  }
});
