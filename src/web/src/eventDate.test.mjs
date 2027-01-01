import assert from "node:assert/strict";
import { test } from "node:test";
import { nameOfYear, whenOf } from "./eventDate.ts";

const NOW = 2026.5;
const near = (a, b) =>
  assert.ok(Math.abs(a - b) < 0.002, `${a} should be close to ${b}`);

test("each way of writing a date reads as people say it", () => {
  for (const [date, text] of [
    ["1841-03-04", "4 March 1841"],
    ["1841-03", "March 1841"],
    ["1841", "1841"],
    ["163X", "1630s"],
    // Not "1700s", which could be the century.
    ["170X", "1700 to 1709"],
    ["17XX", "18th century"],
    ["20XX", "21st century"],
    ["10XX", "11th century"],
    ["1617~", "about 1617"],
    ["1617?", "1617 (disputed)"],
    ["1789/1801", "1789 to 1801"],
    ["1789/..", "1789 to now"],
    ["0079-08-24", "24 August 79 CE"],
    ["0000", "1 BCE"],
    ["-0043-03-15", "15 March 44 BCE"],
    ["-01XX", "2nd century BCE"],
    ["-004X", "50 BCE to 41 BCE"],
    ["-0508~/-0026", "about 509 BCE to 27 BCE"],
  ])
    assert.equal(whenOf(date, NOW).text, text, date);
  assert.equal(nameOfYear(1000), "1000");
});

test("a date is as wide as what it leaves open", () => {
  const day = whenOf("1841-03-04", NOW);
  assert.equal(day.kind, "day");
  near(day.start, 1841 + 62 / 365);
  near(day.end - day.start, 1 / 365);
  const month = whenOf("1841-12", NOW);
  assert.equal(month.kind, "within");
  near(month.start, 1841 + 334 / 365);
  assert.equal(month.end, 1842);
  assert.equal(whenOf("17XX", NOW).end, 1800);
  // The day after 31 December is 1 January.
  assert.equal(whenOf("1841-12-31", NOW).end, 1842);
  // Years before the common era run the same way.
  const early = whenOf("-004X", NOW);
  assert.deepEqual([early.start, early.end], [-49, -39]);
  // 1700 had a 29 February in the Julian calendar.
  assert.ok(whenOf("1700-02-29", NOW).start < whenOf("1700-03-01", NOW).start);
});

test("a stretch ends on its last day, or with its last year, or now", () => {
  assert.equal(
    whenOf("1841-03-04/1841-04-04", NOW).end,
    whenOf("1841-04-04", NOW).start,
  );
  assert.equal(whenOf("1789/1801", NOW).end, 1802);
  const open = whenOf("1789/..", NOW);
  assert.equal(open.end, NOW);
  assert.ok(open.isOpen);
  // One that starts after today still has a length.
  assert.equal(whenOf("2030/..", NOW).end, 2031);
});

test("how long it lasted is said only as closely as its ends are known", () => {
  assert.equal(whenOf("1841-03-04/1841-04-04", NOW).lasted, "31 days");
  assert.equal(whenOf("1789-04-30/1797-03-04", NOW).lasted, "7.8 years");
  assert.equal(whenOf("1789/1801", NOW).lasted, "about 12 years");
  assert.equal(whenOf("1789/1790", NOW).lasted, null);
  assert.equal(whenOf("1789", NOW).lasted, null);
});

test("each end says for itself whether it is about", () => {
  assert.deepEqual(whenOf("1617~/1650", NOW).about, {
    start: true,
    end: false,
  });
  assert.deepEqual(whenOf("1617~", NOW).about, { start: true, end: true });
  assert.ok(whenOf("1617/1650?", NOW).isDisputed);
});

test("what the server refuses isn't read either", () => {
  // As in EventDateTests.cs, and as somebody may type it.
  for (const date of [
    "1841-13",
    "1841-00",
    "1841-03-00",
    "1841-04-31",
    "1841-02-29",
    "2100-02-29",
    "184X-03",
    "1801/1789",
    "1801-06/1801-05",
    "-0000",
  ])
    assert.equal(whenOf(date, NOW), null, date);
  for (const date of ["1700-02-29", "2000-02-29", "1801-06/1801", "-01XX/0014"])
    assert.ok(whenOf(date, NOW), date);
});

test("what can't be read is left out, not guessed", () => {
  for (const date of [
    "",
    "soon",
    "1841/1842/1843",
    "1841-03-04T10:00",
    "../1841",
  ])
    assert.equal(whenOf(date, NOW), null, date);
});
