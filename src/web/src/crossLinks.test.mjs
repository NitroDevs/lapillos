import assert from "node:assert/strict";
import { test } from "node:test";
import { curveBetween, placeLabels, pointAt } from "./crossLinks.ts";

const stone = (x, y) => ({
  x,
  y,
  w: 264,
  h: 128,
  folded: false,
  parentId: null,
});
const root = stone(0, 0);
const apart = (a, b) =>
  Math.abs(a.x - b.x) >= (a.w + b.w) / 2 ||
  Math.abs(a.y - b.y) >= (a.h + b.h) / 2;

test("a link to the root keeps to one side while the stones move", () => {
  for (const ends of [
    (other, middle) => [middle, other],
    (other, middle) => [other, middle],
  ]) {
    const sides = new Set();
    for (let i = 0; i < 200; i++) {
      const middle = stone(i * 0.137, i * -0.291);
      const [from, to] = ends(stone(900 + i * 0.713, -160 + i * 1.37), middle);
      const { bow } = curveBetween(from, to, middle);
      sides.add(
        Math.sign(
          (to.x - from.x) * (bow.y - from.y) -
            (to.y - from.y) * (bow.x - from.x),
        ),
      );
    }
    assert.equal(sides.size, 1);
  }
});

test("links that run side by side get labels that do not cover each other", () => {
  const ends = [stone(900, -400), stone(900, -260), stone(900, -120)];
  const labels = ends.map((to, i) => ({
    id: `${i}`,
    curve: curveBetween(root, to, root),
    w: 190,
    h: 28,
    near: 0.5,
  }));
  const spots = placeLabels(labels, []);
  const boxes = labels.map((l) => ({
    ...pointAt(l.curve, spots.get(l.id)),
    w: l.w,
    h: l.h,
  }));
  boxes.forEach((a, i) =>
    boxes.slice(i + 1).forEach((b) => assert.ok(apart(a, b))),
  );
});

test("a label with no free spot covers a dimmed pebble and keeps clear of the linked ones", () => {
  const from = stone(0, 300);
  const to = stone(0, 600);
  const curve = curveBetween(from, to, root);
  const dimmed = { x: 0, y: 450, w: 2000, h: 160 };
  const spots = placeLabels(
    [{ id: "a", curve, w: 150, h: 28, near: 0.5 }],
    [
      { ...from, cost: 150 },
      { ...to, cost: 150 },
      { ...dimmed, cost: 20 },
    ],
  );
  const box = { ...pointAt(curve, spots.get("a")), w: 150, h: 28 };
  assert.ok(apart(box, from) && apart(box, to));
});
