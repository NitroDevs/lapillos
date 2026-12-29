import assert from "node:assert/strict";
import test from "node:test";
import {
  addTopic,
  branchOf,
  moveTopic,
  removeTopic,
  renameTopic,
} from "./planEdits.ts";

const map = {
  grouping: "By use",
  inventory: ["B", "C"],
  concepts: [
    { name: "A", parent: "Root", why: "?" },
    { name: "B", parent: "A", why: "?" },
    { name: "C", parent: "Root", why: "?" },
  ],
};
const tree = (m) => m.concepts.map((c) => `${c.parent}>${c.name}`);

test("renaming follows into children and the coverage", () => {
  assert.deepEqual(tree(renameTopic(map, "A", " Z ")), [
    "Root>Z",
    "Z>B",
    "Root>C",
  ]);
  assert.deepEqual(renameTopic(map, "B", "Bee").inventory, ["Bee", "C"]);
  assert.equal(renameTopic(map, "A", " "), map);
});

test("moving keeps parents first and never makes a loop", () => {
  assert.deepEqual(tree(moveTopic(map, "A", "C")), ["Root>C", "C>A", "A>B"]);
  assert.equal(moveTopic(map, "A", "B"), map);
  assert.deepEqual([...branchOf(map.concepts, "A")], ["A", "B"]);
});

test("removing lifts what hung from it and narrows the coverage", () => {
  assert.deepEqual(tree(removeTopic(map, "A")), ["Root>B", "Root>C"]);
  assert.deepEqual(removeTopic(map, "B").inventory, ["C"]);
});

test("adding covers the topic once and keeps the rest of the plan", () => {
  const more = addTopic(addTopic(map, "D", "B"), "c", "Root");
  assert.deepEqual(more.inventory, ["B", "C", "D"]);
  assert.equal(more.grouping, "By use");
});
