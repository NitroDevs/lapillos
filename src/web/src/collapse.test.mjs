import assert from "node:assert/strict";
import { test } from "node:test";
import {
  branchSizes,
  hiddenBehind,
  initialCollapse,
  revealing,
} from "./collapse.ts";

const at = (id, parentId, status = "Reading") => ({ id, parentId, status });
const map = Object.fromEntries(
  [
    at("start", null),
    at("a", "start"),
    at("b", "a"),
    at("c", "b"),
    at("topic", "c", "Unexplored"),
    at("d", "start"),
  ].map((c) => [c.id, c]),
);

test("a branch counts the stones beyond it, not topics nobody explored", () => {
  assert.deepEqual(Object.fromEntries(branchSizes(map)), {
    start: 4,
    a: 2,
    b: 1,
  });
});

test("what is hidden goes behind the outermost collapsed stone", () => {
  assert.equal(hiddenBehind(map, new Set()).size, 0);
  assert.deepEqual(Object.fromEntries(hiddenBehind(map, new Set(["b", "a"]))), {
    b: "a",
    c: "a",
    topic: "a",
  });
});

test("a collapsed stone hides nothing once its branch has gone", () => {
  assert.equal(hiddenBehind(map, new Set(["c"])).size, 0);
});

test("revealing a Concept opens every branch above it and no other", () => {
  const collapsed = new Set(["a", "b", "d"]);
  assert.deepEqual([...revealing(map, collapsed, "c")], ["d"]);
  assert.deepEqual([...revealing(map, collapsed, "b")], ["b", "d"]);
  assert.equal(revealing(map, collapsed, "a"), collapsed);
});

test("a map of 143 Concepts collapses to its branches", () => {
  const big = { start: at("start", null) };
  for (let i = 0; i < 142; i++)
    big[`n${i}`] = at(`n${i}`, i < 7 ? "start" : `n${i % 7}`);
  const collapsed = new Set(Array.from({ length: 7 }, (_, i) => `n${i}`));
  assert.equal(hiddenBehind(big, collapsed).size, 135);
  assert.equal(branchSizes(big).get("start"), 142);
});

test("the opening level follows breadth and keeps the reader's branch open", () => {
  assert.equal(initialCollapse(map, "start").size, 0);
  const wide = { ...map };
  for (let i = 0; i < 30; i++) wide[i] = at(String(i), "b");
  assert.deepEqual([...initialCollapse(wide, "start")], ["b"]);
  assert.equal(initialCollapse(wide, "b").size, 0);
  assert.equal(initialCollapse(wide, "c").size, 0);
  wide.e = at("e", "d");
  for (let i = 0; i < 30; i++) wide[`a${i}`] = at(`a${i}`, "a");
  assert.deepEqual([...initialCollapse(wide, "c")], ["d"]);
});
