import assert from "node:assert/strict";
import { test } from "node:test";
import { whenOf } from "./eventDate.ts";
import { byEra, conceptsByEra, readTimeline } from "./timelines.ts";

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

test("what happened in a year two Eras share lights up only the later", () => {
  const eras = [
    { id: 1, ...dated("Early", "1607/1663") },
    { id: 2, ...dated("Late", "1663/1689") },
  ];
  const events = [
    { conceptId: "colony", ...dated("Before both", "1600/1670") },
    // Somewhere in the decade, and so not under way as the later one began.
    { conceptId: "decade", ...dated("Some time then", "166X") },
    { conceptId: "charter", ...dated("The charter", "1663") },
    { conceptId: "war", ...dated("The war", "1663/1670") },
  ];
  const lit = conceptsByEra({ events, eras });
  assert.deepEqual(lit.get(1), new Set(["colony", "decade"]));
  assert.deepEqual(lit.get(2), new Set(["charter", "colony", "war"]));
});

test("an Era lights up the Concepts with an Event during it", () => {
  const eras = [
    { id: 1, ...dated("Early", "1789-04-30/1829-03-04") },
    { id: 2, ...dated("Middle", "1829-03-04/1861") },
    { id: 3, ...dated("Late", "1900/1910") },
  ];
  const events = [
    // Ends as the next Era starts, so it was not during that one.
    { conceptId: "adams", ...dated("A term", "1825-03-04/1829-03-04") },
    { conceptId: "jackson", ...dated("Another term", "1829-03-04/1837-03-04") },
    // Under way in the second, though it began before.
    { conceptId: "bank", ...dated("The bank", "1816/1836") },
    { conceptId: "bank", ...dated("Its veto", "1832-07-10") },
    { conceptId: "gap", ...dated("Between the eras", "1870") },
  ].toSorted((a, b) => a.when.start - b.when.start);
  const lit = conceptsByEra({ events, eras });
  assert.deepEqual(lit.get(1), new Set(["adams", "bank"]));
  assert.deepEqual(lit.get(2), new Set(["bank", "jackson"]));
  assert.deepEqual(lit.get(3), new Set());
});

test("dates are named in full when all of them are within a year, and by their years otherwise", () => {
  const names = (...dates) =>
    readTimeline({
      events: dates.map((date, id) => ({ id, date })),
      eras: [],
    }).events.map((e) => e.when.years);
  assert.deepEqual(names("2026-12-12", "2027-01-02"), [
    "12 December 2026",
    "2 January 2027",
  ]);
  assert.deepEqual(names("1215-06-15", "1297"), ["1215", "1297"]);
  assert.deepEqual(names(), []);
});
