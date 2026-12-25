import assert from "node:assert/strict";
import { test } from "node:test";
import { describe, journeyAt, momentsOf } from "./history.ts";

const at = (minute, second = 0) =>
  new Date(Date.UTC(2026, 11, 12, 18, minute, second)).toISOString();
const concept = (id, name, parentId, origin) => ({
  id,
  name,
  parentId,
  origin,
  status: "Reading",
  opened: false,
});

const journey = {
  id: "j",
  rootId: "leaf",
  concepts: Object.fromEntries(
    [
      concept("leaf", "Leaf", null, "Start"),
      concept("stomata", "Stomata", "leaf", "Suggested"),
      concept("green", "Chlorophyll", "leaf", "Highlight"),
      { ...concept("wood", "Wood", "leaf", "Suggested"), status: "Unexplored" },
    ].map((c) => [c.id, c]),
  ),
  crossLinks: [
    { id: "l1", from: "stomata", to: "green", label: "lies beside" },
  ],
};
const history = {
  explored: [
    { conceptId: "leaf", at: at(0, 5), words: null },
    { conceptId: "stomata", at: at(4), words: null },
    { conceptId: "green", at: at(2), words: "the green of it" },
  ],
  visits: [
    { conceptId: "leaf", at: at(0) },
    { conceptId: "wood", at: at(1) }, // Writing it failed.
    { conceptId: "stomata", at: at(3) },
    { conceptId: "leaf", at: at(6) },
    { conceptId: "green", at: at(7) },
  ],
  crossLinks: [{ id: "l1", at: at(5) }],
};
const moments = momentsOf(history);

test("each new Concept and each visit is one step, in order", () => {
  assert.deepEqual(
    moments.map((m) => describe(m, journey, history)),
    [
      "You started with Leaf",
      "Chlorophyll joined in the background, from “the green of it” in Leaf",
      "You explored Stomata, suggested in Leaf",
      "You went back to Leaf",
      "You opened Chlorophyll",
    ],
  );
  assert.deepEqual(
    moments.map((m) => m.placeId),
    ["leaf", "leaf", "stomata", "leaf", "green"],
  );
});

test("the map holds what was there at each step, and its parents always", () => {
  const held = moments.map((_, step) =>
    journeyAt(journey, history, moments, step),
  );
  assert.deepEqual(
    held.map((j) => Object.keys(j.concepts).toSorted().join()),
    [
      "leaf",
      "green,leaf",
      "green,leaf,stomata",
      "green,leaf,stomata",
      "green,leaf,stomata",
    ],
  );
  assert.deepEqual(
    held.map((j) => j.crossLinks.length),
    [0, 0, 1, 1, 1],
  );
});

test("a Bridge's stones are on the map from when it was made, before they are explored", () => {
  const bridged = {
    ...journey,
    concepts: {
      ...journey.concepts,
      wood: { ...journey.concepts.wood, bridgeId: "b", parentId: "leaf" },
      green: { ...journey.concepts.green, bridgeId: "b", parentId: "wood" },
    },
  };
  const story = {
    ...history,
    bridged: [
      { conceptId: "wood", bridgeId: "b", at: at(1) },
      { conceptId: "green", bridgeId: "b", at: at(1) },
    ],
  };
  const steps = momentsOf(story).map((_, step) => {
    const { concepts } = journeyAt(bridged, story, momentsOf(story), step);
    return Object.values(concepts)
      .map((c) => `${c.id} ${c.status}`)
      .toSorted();
  });
  assert.deepEqual(steps.slice(0, 2), [
    ["green Unexplored", "leaf Reading", "wood Unexplored"],
    ["green Reading", "leaf Reading", "wood Unexplored"],
  ]);
});
