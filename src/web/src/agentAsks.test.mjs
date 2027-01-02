import assert from "node:assert/strict";
import { test } from "node:test";
import { askedTopics, askLine, exploreTarget, isOpenAsk } from "./agentAsks.ts";

const ask = (state, more) => ({
  id: "a",
  state,
  by: null,
  note: null,
  ...more,
});

test("a Bridge's topics say which one is being written, and those with text say nothing", () => {
  const bridge = (state) =>
    ask(state, {
      kind: "writeBridge",
      conceptIds: ["c1", "c2", "c3"],
      by: state === "taken" ? "Claude Code" : null,
      progress: state === "taken" ? { done: 1, of: 3 } : null,
    });
  const waiting = "Waiting for your agent…";
  assert.deepEqual(
    askedTopics(bridge("waiting"), () => false),
    [
      ["c1", waiting],
      ["c2", waiting],
      ["c3", waiting],
    ],
  );
  assert.deepEqual(
    askedTopics(bridge("taken"), (id) => id === "c1"),
    [
      ["c2", "Claude Code is writing…"],
      ["c3", "Your agent writes it after the one before."],
    ],
  );
});

test("an ask says what it waits for, who is writing and how it went", () => {
  assert.equal(askLine(ask("waiting")), "Waiting for your agent…");
  assert.equal(
    askLine(ask("taken", { by: "Claude Code" })),
    "Claude Code is writing…",
  );
  assert.equal(
    askLine(
      ask("taken", {
        by: "Codex",
        progress: { done: 3, of: 12 },
        note: "Reading two papers",
      }),
    ),
    "Codex is writing… 3 of 12. Reading two papers",
  );
  assert.equal(
    askLine(ask("done", { by: "Claude Code" })),
    "Claude Code wrote it.",
  );
  assert.equal(
    askLine(ask("failed", { by: "Codex", note: "No sources." })),
    "Codex didn’t write it. No sources.",
  );
  assert.equal(
    askLine(ask("failed", { note: "It is no longer on the map." })),
    "Your agent didn’t write it. It is no longer on the map.",
  );
});

test("only waiting and taken asks can be cancelled", () => {
  assert.deepEqual(
    [
      "waiting",
      "taken",
      "done",
      "declined",
      "failed",
      "cancelled",
      "expired",
    ].filter((state) => isOpenAsk(ask(state))),
    ["waiting", "taken"],
  );
});

test("exploring a topic whose name is on the map already leads there, not to the agent", () => {
  const concepts = {
    c1: { id: "c1", name: "Lava", status: "Reading" },
    c2: { id: "c2", name: "lava", status: "Unexplored" },
    c3: { id: "c3", name: "Basalt", status: "Unexplored" },
  };
  assert.equal(exploreTarget(concepts, "c1"), "c1");
  assert.equal(exploreTarget(concepts, "c2"), "c1");
  assert.equal(exploreTarget(concepts, "c3"), "c3");
});
