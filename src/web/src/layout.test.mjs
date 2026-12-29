import assert from "node:assert/strict";
import { test } from "node:test";
import { layOut } from "./layout.ts";

const at = (id, parentId, status = "Reading") => ({
  id,
  parentId,
  status,
  side: 1,
});
const lay = (concepts, openId = null, hidden = new Map()) =>
  layOut(
    {
      rootId: "start",
      concepts: Object.fromEntries(concepts.map((c) => [c.id, c])),
    },
    {
      openId,
      card: { w: 400, h: 400, gap: 40 },
      unfolded: new Set(openId ? [openId] : []),
      anchorId: "start",
      previous: new Map(),
      compact: false,
      hidden,
    },
  );

test("what was written stays on the map under a Concept that failed", () => {
  const map = [
    at("start", null),
    at("x", "start"),
    at("y", "x"),
    at("failed", "start", "Unexplored"),
    at("written", "failed"),
    at("waiting", "written", "Unexplored"),
  ];
  const stones = lay(map, "y");
  assert.equal(stones.size, map.length);
  assert.equal(stones.get("failed").folded, false);
  assert.equal(stones.get("written").folded, false);
  assert.equal(stones.get("waiting").folded, true);
});

test("topics nobody explored fold away together", () => {
  const stones = lay([
    at("start", null),
    at("deeper", "topic", "Unexplored"),
    at("topic", "start", "Unexplored"),
  ]);
  assert.equal(stones.get("deeper").folded, true);
  assert.equal(stones.get("deeper").x, stones.get("start").x);
});
