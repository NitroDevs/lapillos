import type { Stone } from "./layout";

export interface Point {
  x: number;
  y: number;
}
export interface Box extends Point {
  w: number;
  h: number;
}
/** A quadratic curve from `a` to `b`, pulled towards `bow`. */
export interface Curve {
  a: Point;
  bow: Point;
  b: Point;
}

/** Where the line from a stone's centre towards `to` leaves the stone. */
function edgeOf(stone: Stone, to: Point, margin: number): Point {
  const dx = to.x - stone.x;
  const dy = to.y - stone.y;
  const scale = Math.min(
    (stone.w / 2 + margin) / (Math.abs(dx) || 1e-6),
    (stone.h / 2 + margin) / (Math.abs(dy) || 1e-6),
  );
  return {
    x: stone.x + dx * Math.min(1, scale),
    y: stone.y + dy * Math.min(1, scale),
  };
}

export function curveBetween(from: Stone, to: Stone, root: Stone): Curve {
  const dx = to.x - from.x;
  const dy = to.y - from.y;
  const mid = { x: (from.x + to.x) / 2, y: (from.y + to.y) / 2 };
  // Bow away from the root, so that links arc around the map and not through its middle.
  // A link to the root itself has no such side: rounding alone would pick one, and another in every frame.
  const isRootLink = from === root || to === root;
  const outward =
    isRootLink || -dy * (mid.x - root.x) + dx * (mid.y - root.y) >= 0 ? 1 : -1;
  const bow = {
    x: mid.x + outward * -dy * 0.28,
    y: mid.y + outward * dx * 0.28,
  };
  return { a: edgeOf(from, bow, 7), bow, b: edgeOf(to, bow, 7) };
}

export const pathOf = ({ a, bow, b }: Curve) =>
  `M${a.x} ${a.y} Q${bow.x} ${bow.y} ${b.x} ${b.y}`;

/** A label's place: how far along its curve, and how far above or below it. */
export interface LabelSpot {
  t: number;
  dy: number;
}

export const pointAt = ({ a, bow, b }: Curve, { t, dy }: LabelSpot): Point => ({
  x: (1 - t) ** 2 * a.x + 2 * (1 - t) * t * bow.x + t * t * b.x,
  y: (1 - t) ** 2 * a.y + 2 * (1 - t) * t * bow.y + t * t * b.y + dy,
});

/** How much of `box` is covered by `other`, from 0 to 1. Counts a narrow margin as touching. */
function covered(box: Box, other: Box): number {
  const gap = 6;
  const across = Math.min(
    box.w,
    (box.w + other.w) / 2 + gap - Math.abs(box.x - other.x),
  );
  const down = Math.min(
    box.h,
    (box.h + other.h) / 2 + gap - Math.abs(box.y - other.y),
  );
  return across > 0 && down > 0 ? (across * down) / (box.w * box.h) : 0;
}

const LABEL_COST = 400;
const STEPS = Array.from({ length: 19 }, (_, i) => 0.14 + i * 0.04);

/**
 * Gives every label the best spot there is. Nothing is ever left out: when no spot is free, a label
 * covers whatever costs least.
 */
export function placeLabels(
  labels: {
    id: string;
    curve: Curve;
    w: number;
    h: number;
    /** Preferred t. */ near: number;
  }[],
  obstacles: (Box & { cost: number })[],
): Map<string, LabelSpot> {
  const spots = new Map<string, LabelSpot>();
  const taken = [...obstacles];
  const span = ({ curve: { a, b } }: (typeof labels)[number]) =>
    Math.hypot(a.x - b.x, a.y - b.y);
  // The shortest links have the fewest choices, so they choose first.
  for (const label of [...labels].sort((a, b) => span(a) - span(b))) {
    const { id, curve, w, h, near } = label;
    let best = { cost: Infinity, spot: { t: near, dy: 0 } };
    for (const t of STEPS) {
      for (const dy of [0, -h * 1.1, h * 1.1]) {
        const box = { ...pointAt(curve, { t, dy }), w, h };
        let cost = Math.abs(t - near) * 8 + (dy ? 12 : 0);
        for (const other of taken) {
          const share = covered(box, other);
          if (share) cost += other.cost * (0.3 + share);
        }
        if (cost < best.cost) best = { cost, spot: { t, dy } };
      }
    }
    spots.set(id, best.spot);
    taken.push({ ...pointAt(curve, best.spot), w, h, cost: LABEL_COST });
  }
  return spots;
}
