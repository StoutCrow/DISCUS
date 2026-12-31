import { test } from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import * as s from "../public/shelf.js";

test("the doc's loans and prices are read, returned ones included", () => {
  const file = s.parseFile("belongings", readFileSync(new URL("samples/belongings-sample.jsonl", import.meta.url), "utf8"));
  assert.equal(file.lines.length, readFileSync(new URL("samples/belongings-sample.jsonl", import.meta.url), "utf8").trim().split("\n").length - 1);
});

test("prices take a comma, and currencies are never added together", () => {
  assert.equal(s.amountOf("12,5"), "12.50");
  assert.equal(s.amountOf("-1"), "");
  const paid = (amount, currency) => ({ what: "paid", amount, currency });
  assert.deepEqual(s.paidTotals([paid("0.10", "USD"), paid("0.20", "USD"), paid("5.00", "EUR")]), ["5.00 EUR", "0.30 USD"]);
});

test("a DVD corrected to Blu-ray takes its loan along; a returned one keeps no name", () => {
  const dvd = { kind: "movie", format: "dvd", title: "Heat", year: 1995 }, blu = { ...dvd, format: "bluray" };
  let lines = s.put("belongings", [], [s.belongLine(undefined, dvd, "loan", { who: "Sam", date: "2026-01-02" }, 10)]);
  const map = () => s.winners("belongings", lines);
  lines = s.put("belongings", lines, s.movedBelongings(map(), dvd, blu, 20));
  assert.equal(map().get(s.belongKey({ ...blu, what: "loan" })).who, "Sam");
  const old = map().get(s.belongKey({ ...dvd, what: "loan" }));
  assert.ok(old.removed && !old.who && !old.date);
});
