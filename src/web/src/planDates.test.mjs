import assert from "node:assert/strict";
import { test } from "node:test";
import { datesOutcome, hasFailedDates } from "./planDates.ts";

const dates = (now) => ({
  on: true,
  tried: 41,
  total: 41,
  more: false,
  finished: true,
  failed: [],
  erasProblem: null,
  withoutDates: 0,
  events: 0,
  eras: 0,
  ...now,
});
const failed = [
  { id: "c1", name: "Zachary Taylor", problem: "Refused" },
  { id: "c2", name: "Millard Fillmore", problem: "Refused" },
];

test("what was found is counted, and what has no dates", () => {
  assert.equal(
    datesOutcome(dates({ events: 98, eras: 5, withoutDates: 6 })),
    "98 Events and 5 Eras are on the Timeline. 6 Concepts have no dates.",
  );
  assert.equal(
    datesOutcome(dates({ events: 1, withoutDates: 1 })),
    "1 Event is on the Timeline. 1 Concept has no dates.",
  );
  assert.equal(
    datesOutcome(dates({ withoutDates: 41 })),
    "No dates were found, so this journey has no Timeline.",
  );
});

test("what failed is named before what was found", () => {
  const some = dates({ events: 90, failed, erasProblem: "Too slow" });
  assert.equal(
    datesOutcome(some),
    "2 Concepts couldn’t be read for dates, as the call to the model failed: Zachary Taylor, Millard Fillmore.",
  );
  const eras = dates({ events: 90, erasProblem: "Too slow" });
  assert.equal(
    datesOutcome(eras),
    "The Events are on the Timeline. Its Eras couldn’t be looked for.",
  );
  assert.ok(hasFailedDates(some) && hasFailedDates(eras));
});

test("dates left out say only what is there", () => {
  const off = { on: false, failed, withoutDates: 3 };
  assert.equal(datesOutcome(dates(off)), null);
  assert.equal(
    datesOutcome(dates({ ...off, events: 12 })),
    "12 Events are on the Timeline.",
  );
  assert.ok(!hasFailedDates(dates(off)));
});
