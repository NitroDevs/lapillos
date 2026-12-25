import { openBridges, type Concept, type KnowledgeJourney } from "./journey";

/** Centre point and size, in canvas units. */
export interface Stone {
  x: number;
  y: number;
  w: number;
  h: number;
  /** Folded stones sit invisibly behind their parent so they can spring out of it. */
  folded: boolean;
  parentId: string | null;
}

export const PEBBLE = { w: 264, h: 128 };
export const GHOST = { w: 244, h: 78 };
const GAP_Y = 28;

const hash = (id: string) => {
  let h = 2166136261;
  for (const ch of id) h = Math.imul(h ^ ch.charCodeAt(0), 16777619);
  h ^= h >>> 13;
  return (Math.imul(h, 0x5bd1e995) >>> 0) / 2 ** 32;
};
export const pick = (id: string, count: number) => Math.floor(hash(id) * count);

/** How much further than `reach` a stone sits, so that a Hop's label fits between it and the stone before, with a margin each side. */
const hopRoom = (label: string, reach: number) =>
  Math.max(0, Math.ceil(label.length * 7 + 18 + 2 * 22) - reach);

/**
 * A two-sided outline laid out with real sizes. Each Concept owns a horizontal band tall enough for
 * itself and its descendants, and children always start beyond their parent's edge, so nothing can
 * overlap. The anchor stays exactly where it was; everything else makes room around it.
 */
export function layOut(
  journey: KnowledgeJourney,
  options: {
    openId: string | null;
    /** The open card's size, and the gap between it and the stones beside it. */
    card: { w: number; h: number; gap: number };
    /** Concepts whose Related Topics are unfolded. */
    unfolded: Set<string>;
    anchorId: string;
    previous: Map<string, Stone>;
  },
): Map<string, Stone> {
  const { openId, card, unfolded, anchorId, previous } = options;
  const stones = new Map<string, Stone>();
  const children = new Map<string, Concept[]>();
  const folded: Concept[] = [];
  const open = openBridges(journey.concepts);
  for (const c of Object.values(journey.concepts)) {
    if (!c.parentId) continue;
    // A Bridge's stones are Unexplored, but they are a way across the map, not a stone's Related Topics: they stay out.
    if (c.status === "Unexplored" && !c.bridgeId && !unfolded.has(c.parentId))
      folded.push(c);
    else children.set(c.parentId, [...(children.get(c.parentId) ?? []), c]);
  }

  const size = (c: Concept) =>
    c.id === openId ? card : c.status === "Unexplored" ? GHOST : PEBBLE;
  const stack = (list: Concept[]): number =>
    list.reduce((sum, c) => sum + band(c), 0) +
    GAP_Y * Math.max(0, list.length - 1);
  const band = (c: Concept): number =>
    Math.max(size(c).h, stack(children.get(c.id) ?? []));

  const placeChildren = (parent: Concept, list: Concept[], side: -1 | 1) => {
    const p = stones.get(parent.id)!;
    let top = p.y - stack(list) / 2;
    const reach =
      parent.id === openId || list.some((c) => c.id === openId) ? card.gap : 84;
    // Neighbours of the open card line up with its middle, where they peek out above and below it.
    const besideCard = list.some((c) => c.id === openId);
    for (const c of list) {
      const { w, h } = size(c);
      const height = band(c);
      // A Bridge's stones keep in line, with room between them for the label of the Hop that leads to each.
      const wander =
        c.hopLabel && open.has(c.bridgeId ?? "")
          ? hopRoom(c.hopLabel, reach)
          : hash(c.id) * (parent.id === openId || c.id === openId ? 10 : 44);
      stones.set(c.id, {
        x:
          p.x +
          side * (p.w / 2 + reach + (besideCard ? card.w / 2 : wander + w / 2)),
        y: top + height / 2,
        w,
        h,
        folded: false,
        parentId: parent.id,
      });
      placeChildren(c, children.get(c.id) ?? [], side);
      top += height + GAP_Y;
    }
  };

  const root = journey.concepts[journey.rootId];
  stones.set(root.id, {
    x: 0,
    y: 0,
    ...size(root),
    folded: false,
    parentId: null,
  });
  const branches = children.get(root.id) ?? [];
  placeChildren(
    root,
    branches.filter((c) => c.side === 1),
    1,
  );
  placeChildren(
    root,
    branches.filter((c) => c.side === -1),
    -1,
  );

  const before = previous.get(anchorId);
  const now = stones.get(anchorId);
  if (before && now) {
    const dx = before.x - now.x;
    const dy = before.y - now.y;
    for (const s of stones.values()) {
      s.x = Math.round(s.x + dx);
      s.y = Math.round(s.y + dy);
    }
  }

  for (const c of folded) {
    const p = stones.get(c.parentId!)!;
    stones.set(c.id, {
      x: p.x,
      y: p.y,
      w: GHOST.w * 0.5,
      h: GHOST.h * 0.5,
      folded: true,
      parentId: c.parentId,
    });
  }
  return stones;
}

export const boundsOf = (stones: Iterable<Stone>) => {
  let [x0, y0, x1, y1] = [Infinity, Infinity, -Infinity, -Infinity];
  for (const s of stones) {
    if (s.folded) continue;
    x0 = Math.min(x0, s.x - s.w / 2);
    y0 = Math.min(y0, s.y - s.h / 2);
    x1 = Math.max(x1, s.x + s.w / 2);
    y1 = Math.max(y1, s.y + s.h / 2);
  }
  return { x0, y0, x1, y1 };
};
