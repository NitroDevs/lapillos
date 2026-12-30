import assert from "node:assert/strict";
import { test } from "node:test";
import { whenOf } from "./eventDate.ts";
import {
  coversRibbon,
  drawTimeline,
  extentOf,
  longestFitting,
  mostPerYear,
  nearestTo,
  pathAlong,
  pitchFor,
  reachOf,
  ribbonOf,
  spotAt,
} from "./ribbon.ts";

const NOW = 2026.5;
const measure = (words, strong, most) => {
  const wide = words.length * (strong ? 7.5 : 6.5);
  return { w: Math.min(wide, most), h: Math.ceil(wide / most) * 16 };
};
const event = (id, date, name = `Event ${id}`) => ({
  id,
  name,
  when: whenOf(date, NOW),
});
const apart = (a, b) =>
  a.x + a.w <= b.x || b.x + b.w <= a.x || a.y + a.h <= b.y || b.y + b.h <= a.y;

/** As many Events as a journey may have, some long, some a day, some on top of each other. */
const many = Array.from({ length: 500 }, (_, i) => {
  const year = 1600 + ((i * 37) % 400);
  return event(
    i,
    i % 5 === 0
      ? `${year}/${year + 1 + (i % 9)}`
      : i % 5 === 1
        ? `${year}~`
        : `${year}-0${1 + (i % 9)}-1${i % 10}`,
    `Something that happened, number ${i}`,
  );
});
const eras = [
  event(1, "1600/1700", "The first era"),
  event(2, "1700/1850", "The second era"),
];

test("the ribbon has no gaps, and its places are in proportion to time", () => {
  const ribbon = ribbonOf(6000, 1000, 204);
  for (let s = 0; s + 5 <= 6000; s += 5) {
    const [a, b] = [spotAt(ribbon, s), spotAt(ribbon, s + 5)];
    const step = Math.hypot(b.x - a.x, b.y - a.y);
    assert.ok(step > 4.9 && step < 5.01, `a step of ${step} at ${s}`);
    assert.ok(a.x > 0 && a.x < 1000 && a.y > 0 && a.y < ribbon.height);
    assert.ok(Math.abs(Math.hypot(a.nx, a.ny) - 1) < 1e-9);
  }
});

test("what fits shows whole, on a desktop and on a phone", () => {
  for (const [width, height] of [
    [1100, 760],
    [390, 420],
  ]) {
    const length = longestFitting(width, height);
    const pitch = pitchFor(width, height);
    assert.ok(ribbonOf(length, width, pitch).height <= Math.max(height, 400));
    // A row more would not.
    assert.ok(ribbonOf(length + width * 1.5, width, pitch).height > height);
  }
});

test("a place on a row is found again from where it is drawn", () => {
  const ribbon = ribbonOf(6000, 1000, 204);
  for (const s of [100, 1200, 2300, 5000]) {
    const at = spotAt(ribbon, s);
    if (at.nx === 0) assert.ok(Math.abs(nearestTo(ribbon, at) - s) < 1);
  }
});

test("a path follows its rows and bends, beside the middle", () => {
  const ribbon = ribbonOf(6000, 1000, 204);
  const path = pathAlong(ribbon, 0, 2500, 7);
  // Two rows and the bends after them, each a single piece.
  assert.match(path, /^M[\d. ]+L[\d. ]+A109\.0 109\.0 0 0 1 [\d. ]+L/);
  assert.match(path, /A95\.0 95\.0 0 0 0 /);
  assert.doesNotMatch(path, /NaN/);
  assert.equal(pathAlong(ribbon, 50, 50).match(/[LA]/), null);
});

test("no label covers the ribbon, another label or a year", () => {
  for (const width of [390, 1100])
    for (const perYear of [8, 60]) {
      const drawn = drawTimeline(many, eras, perYear, width, 204, measure);
      const boxes = [
        ...drawn.labels,
        ...drawn.ticks.flatMap((t) => t.at ?? []),
        ...drawn.eras.flatMap((e) => e.at ?? []),
      ];
      assert.ok(drawn.labels.length > 5, `${drawn.labels.length} labels`);
      for (const [i, a] of boxes.entries()) {
        assert.ok(!coversRibbon(drawn.ribbon, a));
        assert.ok(a.x >= 0 && a.x + a.w <= width);
        for (const b of boxes.slice(i + 1)) assert.ok(apart(a, b));
      }
    }
});

test("a press means the nearest dot, however close they stand", () => {
  // Every second year, a few pixels apart in two lanes, as many of a crowded journey are.
  const close = Array.from({ length: 60 }, (_, i) =>
    event(i, `${1700 + i * 2}-03-04`),
  );
  const { ribbon, marks } = drawTimeline(close, [], 2.6, 390, 176, measure);
  const areas = reachOf(ribbon, marks);
  assert.equal(areas.length, 60);
  const has = ({ area }, p) =>
    area.every((a, i) => {
      const b = area[(i + 1) % area.length];
      return (b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x) > -1e-6;
    });
  for (const dot of areas)
    for (let turn = 0; turn < 6; turn += 0.7)
      for (const away of [0, 3, 6, 10]) {
        const p = {
          x: dot.x + Math.cos(turn) * away,
          y: dot.y + Math.sin(turn) * away,
        };
        const far = (d) => Math.hypot(d.x - p.x, d.y - p.y);
        const least = Math.min(...areas.map(far));
        const found = areas.filter((a) => has(a, p));
        assert.ok(found.length > 0);
        for (const a of found) assert.ok(far(a) < least + 1e-6);
      }
});

test("a dot on its own is easy to press, and one under another keeps its place", () => {
  const { ribbon, marks } = drawTimeline(
    [event(1, "1700-01-01"), event(2, "1800-01-01")],
    [],
    8,
    1100,
    204,
    measure,
  );
  const [one] = reachOf(ribbon, marks);
  for (const p of one.area)
    assert.ok(Math.abs(Math.hypot(p.x - one.x, p.y - one.y) - 11) < 1e-6);
  const same = reachOf(ribbon, [marks[0], { ...marks[0] }]);
  assert.deepEqual(
    same.map((s) => s.area.length),
    [16, 16],
  );
});

test("every Event has a mark on the ribbon, however many overlap", () => {
  const drawn = drawTimeline(many, eras, 8, 1100, 204, measure);
  assert.equal(drawn.marks.length, 500);
  for (const m of drawn.marks)
    assert.ok(Math.abs(m.aside) + 3.5 <= drawn.ribbon.half);
  // Side by side while there is room for it.
  const two = drawTimeline(
    [event(1, "1700/1750"), event(2, "1720/1730")],
    [],
    8,
    1100,
    204,
    measure,
  );
  assert.notEqual(two.marks[0].aside, two.marks[1].aside);
});

test("stretching time shows more labels, then months, then days", () => {
  const near = drawTimeline(many, eras, 60, 1100, 204, measure);
  const far = drawTimeline(many, eras, 8, 1100, 204, measure);
  assert.ok(near.labels.length > far.labels.length * 2);
  const day = [event(1, "1969-07-16"), event(2, "1969-07-20")];
  const texts = (perYear) =>
    drawTimeline(day, [], perYear, 1100, 204, measure).ticks.map((t) => t.text);
  assert.deepEqual(texts(2000), ["Aug"]);
  assert.deepEqual(texts(20_000).slice(0, 4), [
    "3 Jul",
    "5 Jul",
    "7 Jul",
    "9 Jul",
  ]);
  const months = drawTimeline(
    [event(1, "1969-05/1970-02")],
    [],
    2000,
    1100,
    204,
    measure,
  );
  assert.deepEqual(months.ticks.map((t) => t.text).slice(0, 9), [
    "May",
    "Jun",
    "Jul",
    "Aug",
    "Sep",
    "Oct",
    "Nov",
    "Dec",
    "1970",
  ]);
});

test("a single day has time around it, and the longest stretch is bounded", () => {
  const { first, last } = extentOf([event(1, "1969-07-20")]);
  assert.ok(last - first > 0.05);
  assert.equal(mostPerYear(4000, 1), 100);
  assert.equal(mostPerYear(2, 400), 21_900);
  assert.equal(mostPerYear(0.1, 30_000), 30_000);
});

test("500 Events are laid out quickly, at any stretch", () => {
  const { first, last } = extentOf([...many, ...eras]);
  for (const perYear of [8, 60, mostPerYear(last - first, 1)]) {
    const start = performance.now();
    drawTimeline(many, eras, perYear, 1100, 204, measure);
    const took = performance.now() - start;
    // Generous, for a busy computer: it takes far less.
    assert.ok(took < 1500, `took ${took} ms`);
  }
});

test("a journey of a few weeks has a day to spare at each end, and a single day some time around it", () => {
  const days = (first, last) => Math.round((last - first) * 365);
  const weeks = extentOf([event(1, "2026-12-12"), event(2, "2026-12-30")]);
  assert.equal(days(weeks.first, weeks.last), 21);
  const one = extentOf([event(1, "2026-12-12")]);
  assert.ok(days(one.first, one.last) > 28);
});
