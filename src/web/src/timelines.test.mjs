import assert from "node:assert/strict";
import { test } from "node:test";
import { whenOf } from "./eventDate.ts";
import { byEra } from "./timelines.ts";

const NOW = 2026.5;
const dated = (name, date) => ({ name, date, when: whenOf(date, NOW) });
/** The Era each Event is listed under, or null outside them all. */
const erasOf = (events, eras) =>
  byEra({
    events: events.map((d) => dated(d, d)),
    eras: eras.map((d) => dated(d, d)),
  }).flatMap((g) => g.events.map(() => g.era?.name ?? null));

test("an Era's last day is part of it", () => {
  const harrison = "1841-03-04/1841-04-04";
  assert.deepEqual(
    erasOf(["1841-03-04", "1841-04-04", "1841-04-05"], [harrison]),
    [harrison, harrison, null],
  );
  // The next Era to start that day has begun.
  const tyler = "1841-04-04/1845-03-04";
  assert.deepEqual(erasOf(["1841-04-04"], [harrison, tyler]), [tyler]);
});

test("an Era that ends with a year has none of the next", () => {
  const era = "1201/1290";
  assert.deepEqual(erasOf(["1290-12-31", "1291-01-01", "1291"], [era]), [
    era,
    null,
    null,
  ]);
  // A single day ends with it too.
  assert.deepEqual(erasOf(["1300-05-06"], ["1300-05-05"]), [null]);
});
