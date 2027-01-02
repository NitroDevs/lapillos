import assert from "node:assert/strict";
import { test } from "node:test";
import {
  agreedTo,
  datesLabel,
  hasGrown,
  hasToRead,
  isAtThreshold,
  leftOf,
  planDatesCost,
  toReadLine,
} from "./findingDates.ts";

const view = (toRead, more = {}) => ({
  toRead: {
    concepts: 0,
    withNewText: 0,
    calls: 0,
    characters: 0,
    eras: false,
    erasToAsk: 0,
    ...toRead,
  },
  concepts: 40,
  price: { input: 2, output: 10 },
  revisesEras: false,
  ...more,
});

test("the button says how many topics are new", () => {
  assert.equal(datesLabel(null), "Find dates");
  assert.equal(datesLabel(view({})), "Find dates");
  assert.equal(datesLabel(view({ concepts: 4 })), "Find dates (4 new)");
});

test("the line before a press says what is read and what it costs", () => {
  const first = { concepts: 32, calls: 4, characters: 160_000 };
  // 40,000 tokens of text and 4 calls of 3,540, with 5,560 out.
  assert.equal(
    toReadLine(view(first), false),
    "32 topics to read, about $0.16",
  );
  assert.equal(
    toReadLine(view({ ...first, eras: true }), false),
    "32 topics to read, then the Eras, about $0.17",
  );
  const later = { concepts: 1, withNewText: 1, calls: 1, characters: 400 };
  assert.equal(
    toReadLine(view(later), false),
    "1 topic with new text, about $0.01",
  );
  assert.equal(
    toReadLine(view({ ...later, withNewText: 0 }, { price: null }), false),
    "1 topic to read, at a cost that isn’t known",
  );
});

test("Eras an agent gave are looked at, and paid for, only with the box ticked", () => {
  const asked = view({ erasToAsk: 5, eras: true });
  assert.equal(hasToRead(asked, false), false);
  assert.equal(hasToRead(asked, true), true);
  assert.equal(toReadLine(asked, true), "The Eras to revise, about $0.01");
  assert.equal(hasToRead(view({ eras: true }), false), true);
  assert.equal(hasToRead(view({}), true), false);
});

test("going on shows the cost again only when there is more to read than was agreed", () => {
  const before = view({ concepts: 20, calls: 3, characters: 9000, eras: true });
  const step = view({ concepts: 12, calls: 2, characters: 5000, eras: true });
  const left = leftOf(agreedTo(before, false), step);
  assert.equal(hasGrown(left, step), false);
  const withMore = (toRead) => view({ ...step.toRead, ...toRead });
  assert.equal(hasGrown(left, withMore({ characters: 5600 })), true);
  // One that failed is read again in a call of its own.
  assert.equal(hasGrown(left, withMore({ calls: 4 })), true);
  // What was explored during the press wasn't agreed to either.
  const grew = withMore({ concepts: 13, characters: 5600 });
  assert.equal(hasGrown(leftOf(left, grew), grew), true);
  // Four thousand read while six hundred came: less is left than was agreed, and still not all of it was.
  const begun = leftOf(agreedTo(before, false), {
    ...before,
    progress: { done: 0, of: 20 },
  });
  const during = { ...step, progress: { done: 8, of: 21 } };
  assert.equal(hasGrown(leftOf(begun, during), during), true);
  const asAgreed = { ...step, progress: { done: 8, of: 20 } };
  assert.equal(hasGrown(leftOf(begun, asAgreed), asAgreed), false);
  const noEras = agreedTo(withMore({ eras: false }), false);
  assert.equal(hasGrown(noEras, step), true);
});

test("a plan's threshold holds dates back once it is reached, or can't be checked", () => {
  assert.equal(isAtThreshold({ stopAt: null, spent: null }), false);
  assert.equal(isAtThreshold({ stopAt: 1, spent: 0.8 }), false);
  assert.equal(isAtThreshold({ stopAt: 1, spent: 1 }), true);
  assert.equal(isAtThreshold({ stopAt: 1, spent: null }), true);
});

test("what dates add to a plan goes by all its Concepts", () => {
  const plan = {
    concepts: Array.from({ length: 25 }, () => ({})),
    detailed: false,
  };
  assert.equal(planDatesCost(view({}), plan), "about $0.14");
});
