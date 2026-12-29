import assert from "node:assert/strict";
import { test } from "node:test";
import { longRuns } from "./runs.ts";

const at = (id, parentId, status = "Explored") => ({ id, parentId, status });
/** A Start, then one Concept after another. */
const line = (...ids) => ids.map((id, i) => at(id, ids[i - 1] ?? "start"));
const start = at("start", null);

test("four in a row are a long run, and three are not", () => {
  assert.equal(longRuns([start, ...line("a", "b", "c")], "start").size, 0);
  assert.deepEqual(
    [...longRuns([start, ...line("a", "b", "c", "d")], "start")],
    [["a", ["a", "b", "c", "d"]]],
  );
});

test("a run ends where the map branches, and another may start there", () => {
  const map = [
    start,
    ...line("a", "b", "c", "d"),
    at("e", "d"),
    at("f", "d"),
    at("g", "f"),
    at("h", "g"),
    at("i", "h"),
  ];
  assert.deepEqual(
    [...longRuns(map, "start").values()],
    [
      ["a", "b", "c", "d"],
      ["f", "g", "h", "i"],
    ],
  );
});

test("a run may start from a stone of a Bridge that nobody has explored", () => {
  const map = [
    start,
    at("stone", "start", "Unexplored"),
    at("a", "stone"),
    at("b", "a"),
    at("c", "b"),
    at("d", "c"),
  ];
  assert.deepEqual([...longRuns(map, "start").keys()], ["a"]);
});

test("topics not explored neither break a run nor lengthen one", () => {
  const topic = (id, parentId) => at(id, parentId, "Unexplored");
  const map = [start, ...line("a", "b", "c"), topic("x", "b"), topic("y", "c")];
  assert.equal(longRuns(map, "start").size, 0);
  assert.deepEqual(longRuns([...map, at("d", "c")], "start").get("a"), [
    "a",
    "b",
    "c",
    "d",
  ]);
});
