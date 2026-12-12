import { ViewportPortal } from '@xyflow/react';
import type { KnowledgeJourney } from './journey';
import type { Stone } from './layout';

interface Point {
  x: number;
  y: number;
}

/** Where the line from a stone's centre towards `to` leaves the stone. */
function edgeOf(stone: Stone, to: Point, margin: number): Point {
  const dx = to.x - stone.x;
  const dy = to.y - stone.y;
  const scale = Math.min((stone.w / 2 + margin) / (Math.abs(dx) || 1e-6), (stone.h / 2 + margin) / (Math.abs(dy) || 1e-6));
  return { x: stone.x + dx * Math.min(1, scale), y: stone.y + dy * Math.min(1, scale) };
}

const along = (a: Point, c: Point, b: Point, t: number): Point => ({
  x: (1 - t) ** 2 * a.x + 2 * (1 - t) * t * c.x + t * t * b.x,
  y: (1 - t) ** 2 * a.y + 2 * (1 - t) * t * c.y + t * t * b.y,
});

/** The path taken: parent to child. */
function branch(p: Stone, c: Stone) {
  const side = c.x >= p.x ? 1 : -1;
  const reach = p.h * 0.36;
  const y0 = p.y + Math.max(-reach, Math.min(reach, (c.y - p.y) * 0.6));
  const x0 = p.x + (side * p.w) / 2 - side * 6;
  const x1 = c.x - (side * c.w) / 2 + side * 6;
  const bend = (x1 - x0) * 0.5;
  return `M${x0} ${y0} C${x0 + bend} ${y0} ${x1 - bend} ${c.y} ${x1} ${c.y}`;
}

export function Connections({
  journey,
  stones,
  focusId,
  activeId,
  showCrossLinks,
  zoom,
}: {
  journey: KnowledgeJourney;
  stones: Map<string, Stone>;
  /** The Concept whose cross-links are emphasised. */
  focusId: string;
  activeId: string;
  showCrossLinks: boolean;
  zoom: number;
}) {
  const { concepts, crossLinks } = journey;
  const onPath = new Set<string>();
  for (let id: string | null = activeId; id; id = concepts[id]?.parentId ?? null) onPath.add(id);

  const shown = [...stones.entries()].filter(([id, s]) => concepts[id] && !s.folded).map(([, s]) => s);
  const scale = 1 / Math.max(0.5, Math.min(1, zoom));
  const taken: { x: number; y: number; w: number; h: number }[] = [];

  const links = (showCrossLinks ? crossLinks : [])
    .map((link) => ({ link, touches: link.from === focusId || link.to === focusId }))
    .sort((a, b) => Number(b.touches) - Number(a.touches))
    .flatMap(({ link, touches }) => {
      const from = stones.get(link.from);
      const to = stones.get(link.to);
      if (!from || !to) return [];
      const dx = to.x - from.x;
      const dy = to.y - from.y;
      const mid = { x: (from.x + to.x) / 2, y: (from.y + to.y) / 2 };
      // Bow away from the root, so that links arc around the map and not through its middle.
      const root = stones.get(journey.rootId)!;
      const outward = -dy * (mid.x - root.x) + dx * (mid.y - root.y) >= 0 ? 1 : -1;
      const bow = { x: mid.x + outward * -dy * 0.28, y: mid.y + outward * dx * 0.28 };
      const a = edgeOf(from, bow, 7);
      const b = edgeOf(to, bow, 7);

      const w = (link.label.length * 6.7 + 24) * scale;
      const h = 28 * scale;
      const wantsLabel = touches || crossLinks.length <= 8;
      const spot = wantsLabel
        ? [0.5, 0.42, 0.58, 0.34, 0.66, 0.26, 0.74, 0.18, 0.82]
            .map((t) => along(a, bow, b, t))
            .find((p) =>
              [...shown, ...taken].every(
                (s) => Math.abs(s.x - p.x) > (s.w + w) / 2 + 4 || Math.abs(s.y - p.y) > (s.h + h) / 2 + 4,
              ),
            )
        : undefined;
      if (spot) taken.push({ ...spot, w, h });
      return [{ link, touches, spot, a, b, d: `M${a.x} ${a.y} Q${bow.x} ${bow.y} ${b.x} ${b.y}` }];
    });

  return (
    <>
      <ViewportPortal>
        <svg className="connections" width="1" height="1" aria-hidden="true">
          {[...stones.entries()].map(([id, stone]) => {
            const concept = concepts[id];
            const parent = concept?.parentId ? stones.get(concept.parentId) : undefined;
            if (!concept || !parent) return null;
            return (
              <path
                key={id}
                className="branch"
                d={branch(parent, stone)}
                data-topic={concept.status === 'Unexplored' || undefined}
                data-folded={stone.folded || undefined}
                data-path={onPath.has(id) || undefined}
              />
            );
          })}
          {links.map(({ link, touches, a, b, d }) => (
            <g key={link.id} className="cross-link" data-touches={touches || undefined}>
              <path d={d} />
              <circle cx={a.x} cy={a.y} r={4 * scale} />
              <circle cx={b.x} cy={b.y} r={4 * scale} />
            </g>
          ))}
        </svg>
      </ViewportPortal>
      <ViewportPortal>
        {links.map(
          ({ link, spot }) =>
            spot && (
              <div
                key={link.id}
                className="link-label"
                style={{ transform: `translate(${spot.x}px, ${spot.y}px) translate(-50%, -50%) scale(${scale})` }}
              >
                {link.label}
              </div>
            ),
        )}
      </ViewportPortal>
    </>
  );
}
