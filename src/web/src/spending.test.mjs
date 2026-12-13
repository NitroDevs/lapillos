import assert from "node:assert/strict";
import { test } from "node:test";
import { money, tokens, unpricedNote } from "./spending.ts";

test("money shows cents, and fractions of a cent under a dollar", () => {
  assert.equal(money(0), "$0");
  assert.equal(money(0.00042), "$0.0004");
  assert.equal(money(0.01994975), "$0.0199");
  assert.equal(money(1.5), "$1.50");
  assert.equal(money(1234.567), "$1,234.57");
});

test("token counts are short", () => {
  assert.deepEqual([950, 12_340, 4_500_000, 2000].map(tokens), [
    "950",
    "12.3k",
    "4.5M",
    "2k",
  ]);
});

test("calls with no price set are named, rather than counted as free", () => {
  const cost = (unpriced) => ({
    cost: 1,
    inputTokens: 0,
    outputTokens: 0,
    calls: 3,
    unpriced,
  });
  assert.equal(unpricedNote(cost(0)), null);
  assert.equal(
    unpricedNote(cost(1)),
    "1 call to a model with no price set, not counted",
  );
  assert.equal(
    unpricedNote(cost(2)),
    "2 calls to a model with no price set, not counted",
  );
});
