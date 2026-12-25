import assert from "node:assert/strict";
import { test } from "node:test";
import { caughtUp, conceptFrom, standing, without } from "./caughtUp.ts";

const view = (id, name, parentId, more = {}) => ({
  id,
  name,
  why: "",
  parentId,
  origin: parentId ? "Suggested" : "Start",
  side: 1,
  tone: 1,
  status: "Reading",
  summary: "",
  opened: true,
  writing: false,
  exploredAt: "2026-12-25T10:00:00Z",
  ...more,
});
const saved = (rootId, concepts, crossLinks = []) => ({
  id: "j",
  rootId,
  concepts,
  crossLinks,
});
const opened = ({ id, rootId, concepts, crossLinks }) => ({
  id,
  rootId,
  concepts: Object.fromEntries(concepts.map((c) => [c.id, conceptFrom(c)])),
  crossLinks,
  heirs: {},
});
const NOBODY = new Set();

const before = saved(
  "big",
  [
    view("big", "Big", null, { tone: 0 }),
    view("film", "Big (1988 film)", "big"),
    view("hanks", "Tom Hanks", "big"),
    view("piano", "Floor piano", "hanks", { side: -1 }),
  ],
  [{ id: "l1", from: "big", to: "piano", label: "features" }],
);

test("a merge elsewhere takes the start away, and moves what grew from it", () => {
  const journey = opened(before);
  const now = caughtUp(
    journey,
    saved(
      "film",
      [
        view("film", "Big (1988 film)", null, {
          tone: 0,
          origin: "Start",
          otherNames: ["Big"],
        }),
        view("hanks", "Tom Hanks", "film"),
        view("piano", "Floor piano", "hanks", { side: -1 }),
      ],
      [{ id: "l1", from: "film", to: "piano", label: "features" }],
    ),
    NOBODY,
    journey,
  );
  assert.deepEqual(Object.keys(now.concepts), ["film", "hanks", "piano"]);
  assert.equal(now.rootId, "film");
  assert.equal(now.concepts.film.parentId, null);
  assert.equal(now.concepts.film.origin, "Start");
  assert.equal(now.concepts.hanks.parentId, "film");
  // The same Cross-link, from where it leads from now.
  assert.deepEqual(
    now.crossLinks.map((l) => l.from),
    ["film"],
  );
  // Who was at the one that went is at the one it went into.
  assert.equal(standing(now, "big"), "film");
  // What didn't move is the same object, so that it isn't drawn again.
  assert.equal(now.concepts.piano, journey.concepts.piano);
});

test("a branch deleted elsewhere leaves the reader at the nearest Concept above it", () => {
  const journey = opened(before);
  const now = caughtUp(
    journey,
    saved("big", before.concepts.slice(0, 2)),
    NOBODY,
    journey,
  );
  assert.deepEqual(Object.keys(now.concepts), ["big", "film"]);
  assert.deepEqual(now.crossLinks, []);
  assert.equal(standing(now, "piano"), "big");
  assert.equal(standing(now, "film"), "film");
});

test("one stands in for another that went later", () => {
  const journey = opened(before);
  const first = caughtUp(
    journey,
    saved("big", [
      before.concepts[0],
      view("film", "Big (1988 film)", "big", { otherNames: ["Tom Hanks"] }),
    ]),
    NOBODY,
    journey,
  );
  const second = caughtUp(
    first,
    saved("big", [before.concepts[0]]),
    NOBODY,
    first,
  );
  assert.equal(standing(second, "hanks"), "big");
});

test("a Concept that only shares the name of a deleted one doesn't stand in for it", () => {
  const known = saved("big", [
    before.concepts[0],
    view("film", "Big (1988 film)", "big", { otherNames: ["Floor piano"] }),
    ...before.concepts.slice(2),
    view("other", "Tom Hanks", "film", { status: "Unexplored" }),
  ]);
  const journey = opened(known);
  const now = caughtUp(
    journey,
    saved(
      "big",
      known.concepts.filter((c) => c.id !== "hanks" && c.id !== "piano"),
    ),
    NOBODY,
    journey,
  );
  assert.equal(standing(now, "hanks"), "big");
  assert.equal(standing(now, "piano"), "big");
});

test("a merge shows by what moved, whatever has the name already", () => {
  const known = saved("big", [
    ...before.concepts,
    view("alias", "Actor", "film", { otherNames: ["Tom Hanks"] }),
  ]);
  const journey = opened(known);
  // Tom Hanks went into the film, and what grew from it with it.
  const now = caughtUp(
    journey,
    saved("big", [
      before.concepts[0],
      view("film", "Big (1988 film)", "big", { otherNames: ["Tom Hanks"] }),
      view("piano", "Floor piano", "film"),
      known.concepts.at(-1),
    ]),
    NOBODY,
    journey,
  );
  assert.equal(standing(now, "hanks"), "film");
});

test("text on screen leads to nothing that has gone", () => {
  const journey = opened(before);
  const hanks = { id: "hanks", name: "Tom Hanks" };
  const film = { id: "film", name: "Big (1988 film)" };
  journey.concepts.big = {
    ...journey.concepts.big,
    sections: [
      {
        text: "A film.",
        topic: hanks,
        highlights: [
          { words: "Hanks", start: 0, topic: hanks },
          { words: "film", start: 2, topic: film },
        ],
      },
    ],
  };
  const now = caughtUp(
    journey,
    saved("big", before.concepts.slice(0, 2)),
    NOBODY,
    journey,
  );
  const [section] = now.concepts.big.sections;
  assert.equal(section.topic, null);
  assert.deepEqual(
    section.highlights.map((h) => h.topic.id),
    ["film"],
  );
});

test("one deleted here after another was merged into it leaves what stood above it", () => {
  const journey = { ...opened(before), heirs: { gone: "piano" } };
  const now = without(journey, ["hanks", "piano"]);
  assert.equal(standing(now, "gone"), "big");
  assert.equal(standing(now, "hanks"), "big");
  assert.deepEqual(now.crossLinks, []);
});

test("what a merge left to be written can still be asked for once someone else's writing ends", () => {
  const journey = opened(before);
  const unwritten = { how: "section", joined: ["hanks"] };
  journey.concepts.film = {
    ...journey.concepts.film,
    writing: true,
    error: "Busy",
    unwritten,
  };
  const now = caughtUp(journey, before, NOBODY, journey);
  assert.equal(now.concepts.film.writing, false);
  assert.equal(now.concepts.film.unwritten, unwritten);
  assert.equal(now.concepts.film.error, "Busy");
});

test("what came to the map after the server was asked stays, and so does what is being heard", () => {
  const asked = opened(before);
  const journey = {
    ...asked,
    concepts: {
      ...asked.concepts,
      new: conceptFrom(view("new", "Zoltar", "big", { status: "Unexplored" })),
    },
    crossLinks: [
      ...asked.crossLinks,
      { id: "l2", from: "new", to: "film", label: "grants" },
    ],
  };
  const now = caughtUp(
    journey,
    saved("big", before.concepts.slice(0, 2)),
    new Set(["hanks"]),
    asked,
  );
  assert.deepEqual(Object.keys(now.concepts), ["big", "film", "hanks", "new"]);
  assert.deepEqual(
    now.crossLinks.map((l) => l.id),
    ["l2"],
  );
});

test("text on screen stays when the rest of a Concept changes", () => {
  const journey = opened(before);
  const sections = [{ text: "A film." }];
  journey.concepts.film = { ...journey.concepts.film, sections };
  const now = caughtUp(
    journey,
    saved("big", [
      before.concepts[0],
      view("film", "Big (1988 film)", "big", {
        summary: "Now with a summary",
        side: -1,
      }),
      ...before.concepts.slice(2),
    ]),
    NOBODY,
    journey,
  );
  assert.equal(now.concepts.film.sections, sections);
  assert.equal(now.concepts.film.side, -1);
  assert.equal(now.concepts.film.summary, "Now with a summary");
});
