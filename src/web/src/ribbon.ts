// The Timeline's ribbon: long rows joined by half circles, each row running the other way from the one above, so that
// time can be stretched as far as wanted while the view scrolls only downward. Distance along it is in proportion to
// time. Every place on it is worked out rather than looked up, so a long ribbon costs no more than a short one.
import { inYears, nameOfYear, type When } from "./eventDate.ts";

export interface Point {
  x: number;
  y: number;
}
export interface Box extends Point {
  w: number;
  h: number;
}
/** A place on the ribbon, with the way across it. */
export interface Spot extends Point {
  nx: number;
  ny: number;
}

export interface Ribbon {
  width: number;
  height: number;
  length: number;
  /** Half of how wide the ribbon is drawn. */
  half: number;
  /** Where its rows start and end, and its bends begin. */
  left: number;
  right: number;
  /** From one row to the next. */
  pitch: number;
}

const EDGE = 34;
/** Room for labels above the first row and below the last. */
const MARGIN = 112;
const LANE = 7;
/** More that overlap than this share lanes: a wider ribbon would leave no room for labels. */
const MOST_LANES = 6;
/** Less than this is drawn as a dot. */
const DOT = 8;
/** The furthest time stretches: a day as wide as this, or the whole ribbon as long as this. */
const WIDEST_DAY = 60;
const LONGEST = 400_000;

/** From one row to the next, so that whole rows fill the height there is. */
export function pitchFor(width: number, height: number) {
  const least = width < 600 ? 176 : 204;
  const room = height - MARGIN * 2;
  return Math.min(
    least * 1.35,
    Math.max(least, room / Math.max(1, Math.floor(room / least))),
  );
}
const lapOf = ({ left, right, pitch }: Ribbon) =>
  right - left + (Math.PI * pitch) / 2;

export function ribbonOf(
  length: number,
  width: number,
  pitch: number,
  half = 12,
): Ribbon {
  const left = EDGE + pitch / 2;
  const right = Math.max(width - EDGE - pitch / 2, left + 60);
  const ribbon = { width, height: 0, length, half, left, right, pitch };
  const lap = lapOf(ribbon);
  const laps = Math.floor(length / lap);
  // Into the last bend, it is on its way to the next row.
  const last = laps + (length - laps * lap > right - left ? 1 : 0);
  return { ...ribbon, height: MARGIN * 2 + last * pitch };
}

/** The longest ribbon that shows whole in this much room, of two rows at least. */
export function longestFitting(width: number, height: number) {
  const one = ribbonOf(0, width, pitchFor(width, height));
  const rows = Math.max(
    2,
    Math.floor((height - MARGIN * 2) / one.pitch + 0.001) + 1,
  );
  return rows * lapOf(one) - (Math.PI * one.pitch) / 2;
}

export function spotAt(ribbon: Ribbon, s: number): Spot {
  const { left, right, pitch } = ribbon;
  const at = Math.min(Math.max(s, 0), ribbon.length);
  const lap = lapOf(ribbon);
  const n = Math.floor(at / lap);
  const into = at - n * lap;
  const y = MARGIN + n * pitch;
  const forward = n % 2 === 0;
  const row = right - left;
  if (into <= row)
    return {
      x: forward ? left + into : right - into,
      y,
      nx: 0,
      ny: forward ? -1 : 1,
    };
  const r = pitch / 2;
  const turn = (into - row) / r;
  const [out, up] = [Math.sin(turn), Math.cos(turn)];
  return forward
    ? { x: right + out * r, y: y + r - up * r, nx: out, ny: -up }
    : { x: left - out * r, y: y + r - up * r, nx: out, ny: up };
}

/** The distance along the ribbon nearest a point, by the row it is closest to. */
export function nearestTo(ribbon: Ribbon, { x, y }: Point) {
  const n = Math.max(0, Math.round((y - MARGIN) / ribbon.pitch));
  const across = Math.min(Math.max(x, ribbon.left), ribbon.right);
  const into = n % 2 === 0 ? across - ribbon.left : ribbon.right - across;
  return Math.min(n * lapOf(ribbon) + into, ribbon.length);
}

/** What stretch of the ribbon the space between two heights can show. */
export function between(ribbon: Ribbon, top: number, bottom: number) {
  const lap = lapOf(ribbon);
  const row = (y: number) => Math.floor((y - MARGIN) / ribbon.pitch);
  return {
    from: Math.max(0, (row(top - ribbon.half) - 1) * lap),
    to: Math.min(ribbon.length, (row(bottom + ribbon.half) + 1) * lap),
  };
}

/** Draws a stretch of the ribbon, moved across it by `aside`. */
export function pathAlong(ribbon: Ribbon, from: number, to: number, aside = 0) {
  const lap = lapOf(ribbon);
  const row = ribbon.right - ribbon.left;
  const place = (s: number) => {
    const p = spotAt(ribbon, s);
    return `${(p.x + p.nx * aside).toFixed(1)} ${(p.y + p.ny * aside).toFixed(1)}`;
  };
  const parts = [`M${place(from)}`];
  let s = from;
  while (s < to - 0.01) {
    const n = Math.floor(s / lap + 1e-9);
    const into = s - n * lap;
    const isRow = into < row - 1e-6;
    const next = Math.min(to, n * lap + (isRow ? row : lap));
    const right = n % 2 === 0;
    const r = (ribbon.pitch / 2 + (right ? aside : -aside)).toFixed(1);
    parts.push(
      isRow
        ? `L${place(next)}`
        : `A${r} ${r} 0 0 ${right ? 1 : 0} ${place(next)}`,
    );
    s = next;
  }
  return parts.join("");
}

// ---- Room for labels --------------------------------------------------------------------------------

export interface Placed extends Box {
  /** Where its line leaves it, and meets the ribbon. */
  from: Point;
  to: Point;
}

const SLIDES = [0, 18, -18, 40, -40, 66, -66, 96, -96];

/** Finds room for labels beside a ribbon, never over it, each other, or another label's line. */
class Room {
  /** What is taken, by how far down it is, so that only what is near is looked at. */
  private readonly near = new Map<number, Placed[]>();
  private readonly ribbon: Ribbon;

  constructor(ribbon: Ribbon) {
    this.ribbon = ribbon;
  }

  private *rowsOf({ from, to, y, h }: Placed | (Box & Partial<Placed>)) {
    const top = Math.min(y, from?.y ?? y, to?.y ?? y) - 5;
    const bottom = Math.max(y + h, from?.y ?? y, to?.y ?? y) + 5;
    for (let n = Math.floor(top / 100); n <= Math.floor(bottom / 100); n++)
      yield n;
  }

  private isTaken(box: Box) {
    for (const n of this.rowsOf(box))
      for (const t of this.near.get(n) ?? [])
        if (
          (box.x < t.x + t.w + 5 &&
            t.x < box.x + box.w + 5 &&
            box.y < t.y + t.h + 3 &&
            t.y < box.y + box.h + 3) ||
          crossesBox(t.from, t.to, box)
        )
          return true;
    return false;
  }

  /** Whether a line from the ribbon is clear of every label, every other line, and the ribbon's other rows. */
  private isClear(line: Placed) {
    for (const n of this.rowsOf(line))
      for (const t of this.near.get(n) ?? [])
        if (
          crossesBox(line.from, line.to, t) ||
          crosses(line.from, line.to, t.from, t.to)
        )
          return false;
    const long = Math.hypot(line.from.x - line.to.x, line.from.y - line.to.y);
    for (let d = this.ribbon.half + 10; d < long; d += 6) {
      const x = line.to.x + ((line.from.x - line.to.x) * d) / long;
      const y = line.to.y + ((line.from.y - line.to.y) * d) / long;
      if (coversRibbon(this.ribbon, { x, y, w: 0, h: 0 })) return false;
    }
    return true;
  }

  place(s: number, w: number, h: number, furthest: number): Placed | null {
    const { width, height, half } = this.ribbon;
    const at = spotAt(this.ribbon, s);
    let best: Placed | null = null;
    let least = Infinity;
    for (const side of [1, -1])
      for (let away = half + 8; away <= furthest && away < least; away += 9)
        for (const slide of SLIDES) {
          const cost = away + Math.abs(slide) * 0.7;
          if (cost >= least) continue;
          const nx = at.nx * side;
          const ny = at.ny * side;
          // Its nearest side faces the ribbon, whichever way the ribbon runs there.
          const x = at.x + nx * away - ny * slide + (nx * w) / 2 - w / 2;
          const y = at.y + ny * away + nx * slide + (ny * h) / 2 - h / 2;
          if (x < 4 || y < 4 || x + w > width - 4 || y + h > height - 4)
            continue;
          const box = { x, y, w, h };
          if (coversRibbon(this.ribbon, box) || this.isTaken(box)) continue;
          const placed = {
            ...box,
            from: {
              x: Math.min(Math.max(at.x, x + 6), x + w - 6),
              y: Math.min(Math.max(at.y, y), y + h),
            },
            to: { x: at.x, y: at.y },
          };
          if (!this.isClear(placed)) continue;
          best = placed;
          least = cost;
        }
    if (best)
      for (const n of this.rowsOf(best)) {
        const row = this.near.get(n);
        if (row) row.push(best);
        else this.near.set(n, [best]);
      }
    return best;
  }
}

/** Whether any of a box is over the ribbon, bends included, with a little to spare. */
export function coversRibbon(ribbon: Ribbon, box: Box) {
  const { left, right, pitch, length } = ribbon;
  const half = ribbon.half + 2;
  const lap = lapOf(ribbon);
  const last = Math.floor(length / lap);
  const first = Math.floor((box.y - half - MARGIN) / pitch);
  const final = Math.ceil((box.y + box.h + half - MARGIN) / pitch);
  for (let n = Math.max(0, first); n <= Math.min(last, final); n++) {
    const y = MARGIN + n * pitch;
    const forward = n % 2 === 0;
    const row = Math.min(right - left, length - n * lap);
    const x0 = forward ? left : right - row;
    if (
      box.y < y + half &&
      box.y + box.h > y - half &&
      box.x < x0 + row &&
      box.x + box.w > x0
    )
      return true;
    if (length - n * lap <= right - left) continue;
    // The bend after the row: half a ring, on the far side of where the row ends.
    const c = { x: forward ? right : left, y: y + pitch / 2 };
    const near = forward ? Math.max(box.x, c.x) : box.x;
    const far = forward ? box.x + box.w : Math.min(box.x + box.w, c.x);
    if (near > far) continue;
    const dx = Math.max(near - c.x, 0, c.x - far);
    const dy = Math.max(box.y - c.y, 0, c.y - box.y - box.h);
    const most = Math.hypot(
      Math.max(Math.abs(near - c.x), Math.abs(far - c.x)),
      Math.max(Math.abs(box.y - c.y), Math.abs(box.y + box.h - c.y)),
    );
    const r = pitch / 2;
    if (Math.hypot(dx, dy) < r + half && most > r - half) return true;
  }
  return false;
}

function crosses(a: Point, b: Point, c: Point, d: Point) {
  const turn = (p: Point, q: Point, r: Point) =>
    (q.x - p.x) * (r.y - p.y) - (q.y - p.y) * (r.x - p.x);
  return turn(a, b, c) * turn(a, b, d) < 0 && turn(c, d, a) * turn(c, d, b) < 0;
}

function crossesBox(a: Point, b: Point, { x, y, w, h }: Box) {
  if (
    Math.max(a.x, b.x) < x ||
    Math.min(a.x, b.x) > x + w ||
    Math.max(a.y, b.y) < y ||
    Math.min(a.y, b.y) > y + h
  )
    return false;
  const inside = (p: Point) => p.x > x && p.x < x + w && p.y > y && p.y < y + h;
  return (
    inside(a) ||
    inside(b) ||
    crosses(a, b, { x, y }, { x: x + w, y: y + h }) ||
    crosses(a, b, { x: x + w, y }, { x, y: y + h })
  );
}

// ---- What is drawn ----------------------------------------------------------------------------------

export interface Dated {
  id: number;
  name: string;
  when: When;
}

export interface Mark<E extends Dated> {
  event: E;
  from: number;
  to: number;
  middle: number;
  isDot: boolean;
  /** How far across the ribbon its lane is. */
  aside: number;
}
export interface Label<E extends Dated> extends Placed {
  event: E;
}
export interface Tick {
  s: number;
  text: string;
  /** None where there is no room for its words. */
  at: Placed | null;
}

/** How far from a dot a press still means it. */
const REACH = 11;

/**
 * Where a press means each dot: around it as far as `REACH`, but no further than halfway to another. They stand closer
 * together than a finger or a pointer is precise, so whole circles would cover each other's dots.
 */
export function reachOf<E extends Dated>(ribbon: Ribbon, marks: Mark<E>[]) {
  const dots = marks
    .filter((m) => m.isDot)
    .map(({ event, middle, aside }) => {
      const p = spotAt(ribbon, middle);
      return { event, x: p.x + p.nx * aside, y: p.y + p.ny * aside };
    });
  return dots.map(({ event, x, y }) => {
    let area: Point[] = Array.from({ length: 16 }, (_, i) => ({
      x: x + REACH * Math.cos((i * Math.PI) / 8),
      y: y + REACH * Math.sin((i * Math.PI) / 8),
    }));
    for (const other of dots) {
      const [dx, dy] = [other.x - x, other.y - y];
      const apart = Math.hypot(dx, dy);
      // Of two in the same place, the one drawn last is on top.
      if (apart >= REACH * 2 || apart < 0.01) continue;
      /** How far past halfway to the other dot. */
      const past = (p: Point) =>
        ((p.x - x) * dx + (p.y - y) * dy) / apart - apart / 2;
      area = area.flatMap((p, i) => {
        const next = area[(i + 1) % area.length];
        const [a, b] = [past(p), past(next)];
        const kept = a <= 0 ? [p] : [];
        if (a <= 0 === b <= 0) return kept;
        const part = a / (a - b);
        return [
          ...kept,
          { x: p.x + (next.x - p.x) * part, y: p.y + (next.y - p.y) * part },
        ];
      });
    }
    return { event, x, y, area };
  });
}

/** How wide and high some words are when wrapped. */
export type Measure = (
  words: string,
  strong: boolean,
  most: number,
) => { w: number; h: number };

export interface Drawing<E extends Dated, R extends Dated> {
  ribbon: Ribbon;
  marks: Mark<E>[];
  labels: Label<E>[];
  eras: { era: R; from: number; to: number; at: Placed | null }[];
  ticks: Tick[];
  placeOf: (year: number) => number;
  yearAt: (s: number) => number;
}

/** From the first of it to the last, with a little to spare, a day at least. A week or less still has some time around it. */
export function extentOf(all: Dated[]) {
  const start = Math.min(...all.map((d) => d.when.start));
  const end = Math.max(...all.map((d) => d.when.end));
  const long = end - start;
  const spare = long < 0.02 ? 0.04 : Math.max(long * 0.01, 1 / 365);
  return { first: start - spare, last: end + spare };
}

/** The most a year can be stretched to, never less than what fits. */
export const mostPerYear = (years: number, fit: number) =>
  Math.max(fit, Math.min(WIDEST_DAY * 365, LONGEST / years));

const YEAR_STEPS = [1, 2, 5, 10, 20, 25, 50, 100, 200, 250, 500, 1000, 2000];
const MONTHS = "Jan Feb Mar Apr May Jun Jul Aug Sep Oct Nov Dec".split(" ");
const APART = 74;

/** Round years, then months and days once there is room for them. */
function ticksBetween(first: number, last: number, perYear: number) {
  const ticks: { year: number; text: string }[] = [];
  const add = (year: number, text: string) => {
    if (year >= first && year <= last) ticks.push({ year, text });
  };
  const months = [1, 3, 6].find((m) => (m / 12) * perYear >= APART);
  if (!months) {
    const step = YEAR_STEPS.find((n) => n * perYear >= APART) ?? 5000;
    for (let year = Math.ceil(first / step) * step; year <= last; year += step)
      add(year, nameOfYear(year));
    return ticks;
  }
  const days = [2, 5, 10].find((d) => (d / 365) * perYear >= APART);
  for (let year = Math.floor(first); year <= last; year++)
    for (let month = 1; month <= 12; month += months) {
      const name = MONTHS[month - 1];
      add(inYears(year, month), month === 1 ? nameOfYear(year) : name);
      // None so late that it would crowd the next month's.
      if (days)
        for (let day = 1 + days; day <= 29 - days / 2; day += days)
          add(inYears(year, month, day), `${day} ${name}`);
    }
  return ticks;
}
/** Where a lane runs. The first is in the middle, and each after it further out on one side or the other. */
const asideOf = (lane: number, lanes: number) =>
  (lane % 2 ? (lane + 1) / 2 : -lane / 2) * LANE - (lanes % 2 ? 0 : LANE / 2);

/** Lays out everything on and around the ribbon for one width and one stretch of time. */
export function drawTimeline<E extends Dated, R extends Dated>(
  events: E[],
  eras: R[],
  perYear: number,
  width: number,
  pitch: number,
  measure: Measure,
): Drawing<E, R> {
  const { first, last } = extentOf([...events, ...eras]);
  const placeOf = (year: number) => (year - first) * perYear;

  // What overlaps in time goes side by side. A dot takes the room it is drawn with, so it doesn't cover its neighbour.
  const ends: number[] = [];
  const laned = events
    .toSorted((a, b) => a.when.start - b.when.start || b.when.end - a.when.end)
    .map((event) => {
      const from = placeOf(event.when.start);
      const to = placeOf(event.when.end);
      const middle = (from + to) / 2;
      const isDot = to - from < DOT;
      const begins = isDot ? middle - DOT / 2 : from;
      let lane = ends.findIndex((end) => end <= begins + 1.5);
      if (lane < 0)
        lane =
          ends.length < MOST_LANES
            ? ends.length
            : ends.indexOf(Math.min(...ends));
      ends[lane] = Math.max(ends[lane] ?? 0, isDot ? middle + DOT / 2 : to);
      return { event, from, to, middle, isDot, lane };
    });
  const marks = laned.map(({ lane, ...mark }) => ({
    ...mark,
    aside: asideOf(lane, ends.length),
  }));
  const ribbon = ribbonOf(
    (last - first) * perYear,
    width,
    pitch,
    Math.max(12, (ends.length * LANE) / 2 + 4),
  );
  const { half } = ribbon;
  const room = new Room(ribbon);

  const ticks = ticksBetween(first, last, perYear).map(({ year, text }) => {
    const s = placeOf(year);
    const { w } = measure(text, false, 200);
    return { s, text, at: room.place(s, w + 2, 15, half + 12) };
  });
  const bands = eras.map((era) => {
    const from = placeOf(era.when.start);
    const to = placeOf(era.when.end);
    const { w, h } = measure(era.name, true, 150);
    let at: Placed | null = null;
    for (const part of [0.5, 0.3, 0.7, 0.15, 0.85])
      at ??= room.place(from + (to - from) * part, w + 26, h + 8, half + 70);
    return { era, from, to, at };
  });

  // The longest first. Which has a label never depends on which is chosen, so choosing moves nothing.
  const labels: Label<E>[] = [];
  for (const mark of marks.toSorted(
    (a, b) => b.to - b.from - (a.to - a.from),
  )) {
    const { event } = mark;
    const name = measure(event.name, true, 128);
    const years = measure(event.when.years, false, 128);
    // What lasted can be pointed to anywhere along it.
    const parts = mark.isDot ? [0.5] : [0.5, 0.3, 0.7, 0.1, 0.9];
    for (const part of parts) {
      const s = mark.from + (mark.to - mark.from) * part;
      const placed = room.place(
        s,
        Math.max(name.w, years.w) + 14,
        name.h + years.h + 6,
        half + 96,
      );
      if (!placed) continue;
      // To its own lane, not the middle of the ribbon.
      const p = spotAt(ribbon, s);
      const to = {
        x: p.x + p.nx * mark.aside,
        y: p.y + p.ny * mark.aside,
      };
      labels.push({ ...placed, to, event });
      break;
    }
  }
  return {
    ribbon,
    marks,
    labels,
    eras: bands,
    ticks,
    placeOf,
    yearAt: (s) => first + s / perYear,
  };
}
