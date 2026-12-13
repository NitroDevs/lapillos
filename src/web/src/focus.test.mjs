import assert from "node:assert/strict";
import { test } from "node:test";
import { foregroundOf } from "./focus.ts";

const concept = (id, parentId, status = "Reading") => ({
  id,
  parentId,
  status,
});
const journey = {
  rootId: "root",
  concepts: Object.fromEntries(
    [
      concept("root", null),
      concept("limits", "root"),
      concept("proofs", "limits"),
      concept("topic", "limits", "Unexplored"),
      concept("series", "root"),
      concept("sums", "root"),
      concept("hot", "series", "Loading"),
    ].map((c) => [c.id, c]),
  ),
  crossLinks: [
    { id: "l1", from: "limits", to: "series", label: "define" },
    { id: "l2", from: "sums", to: "limits", label: "rest on" },
    { id: "l3", from: "sums", to: "series", label: "become" },
  ],
};
const inFront = (...args) => {
  const { concepts, crossLinks } = foregroundOf(journey, ...args);
  return [[...concepts].toSorted(), [...crossLinks]];
};

test("the focused Concept brings its path, linked Concepts, Related Topics and anything Loading forward", () =>
  assert.deepEqual(inFront("limits", null, null), [
    ["hot", "limits", "root", "series", "sums", "topic"],
    ["l1", "l2"],
  ]));

test("everything attached to the open card stays in front", () =>
  assert.ok(inFront("limits", "limits", null)[0].includes("proofs")));

test("pointing at one Cross-link leaves the others behind", () =>
  assert.deepEqual(inFront("limits", null, "l2"), [
    ["hot", "limits", "root", "sums", "topic"],
    ["l2"],
  ]));
