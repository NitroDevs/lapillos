import { useMemo, useRef } from "react";
import { ViewportPortal } from "@xyflow/react";
import {
  curveBetween,
  pathOf,
  placeLabels,
  pointAt,
  type LabelSpot,
} from "./crossLinks";
import { pathFrom, type Foreground } from "./focus";
import { onOpenBridge, openBridges, type KnowledgeJourney } from "./journey";
import type { Stone } from "./layout";

/** Where the path from parent to child starts and ends. */
function ends(p: Stone, c: Stone) {
  const side = c.x >= p.x ? 1 : -1;
  const reach = p.h * 0.36;
  const y0 = p.y + Math.max(-reach, Math.min(reach, (c.y - p.y) * 0.6));
  const x0 = p.x + (side * p.w) / 2 - side * 6;
  const x1 = c.x - (side * c.w) / 2 + side * 6;
  return { x0, y0, x1, y1: c.y };
}

/** The path taken: parent to child. */
function branch(p: Stone, c: Stone) {
  const { x0, y0, x1, y1 } = ends(p, c);
  const bend = (x1 - x0) * 0.5;
  return `M${x0} ${y0} C${x0 + bend} ${y0} ${x1 - bend} ${y1} ${x1} ${y1}`;
}

/** The middle of the path from parent to child, where a Hop's label goes. */
function middleOf(p: Stone, c: Stone) {
  const { x0, y0, x1, y1 } = ends(p, c);
  return { x: (x0 + x1) / 2, y: (y0 + y1) / 2 };
}

export function Connections({
  journey,
  stones,
  settled,
  foreground,
  focusId,
  openId,
  activeId,
  showCrossLinks,
  zoom,
}: {
  journey: KnowledgeJourney;
  /** Where the stones are in this frame. */
  stones: Map<string, Stone>;
  /** Where they are heading. Labels are placed by this, so they don't hop about on the way. */
  settled: Map<string, Stone>;
  foreground: Foreground | null;
  focusId: string | null;
  openId: string | null;
  activeId: string;
  showCrossLinks: boolean;
  zoom: number;
}) {
  const { concepts, crossLinks, rootId } = journey;
  const onPath = pathFrom(journey, focusId ?? activeId);

  const scale = 1 / Math.max(0.4, Math.min(1, zoom));
  const links = (showCrossLinks ? crossLinks : []).flatMap((link) => {
    const from = stones.get(link.from);
    const to = stones.get(link.to);
    if (!from || !to) return [];
    return [
      {
        link,
        inFront: foreground?.crossLinks.has(link.id),
        curve: curveBetween(from, to, stones.get(rootId)!),
      },
    ];
  });

  // Labels keep their last spot after their link drops back, so that they can fade out in place.
  const spots = useRef(new Map<string, LabelSpot>());
  const room = Math.ceil(scale * 4) / 4; // In steps, so that zooming doesn't keep moving the labels.
  const inFront = foreground ? [...foreground.crossLinks].join() : "";
  const keptBright = foreground ? [...foreground.concepts].join() : "";
  // Placed while rendering, so that the labels are drawn where they go the first time: not a value, but kept until
  // what they depend on changes.
  // oxlint-disable-next-line react/void-use-memo
  useMemo(() => {
    if (!foreground) return;
    const ends = new Set<string>();
    const labels = crossLinks.flatMap((link) => {
      const from = settled.get(link.from);
      const to = settled.get(link.to);
      if (!foreground.crossLinks.has(link.id) || !from || !to) return [];
      ends.add(link.from).add(link.to);
      // Next to the card while reading, because the other end is often out of sight.
      const near =
        link.from === openId ? 0.14 : link.to === openId ? 0.86 : 0.5;
      const curve = curveBetween(from, to, settled.get(rootId)!);
      return [
        {
          id: link.id,
          curve,
          near,
          w: (link.label.length * 6.7 + 24) * room,
          h: 28 * room,
        },
      ];
    });
    const obstacles = [...settled].flatMap(([id, s]) =>
      s.folded
        ? []
        : [
            {
              ...s,
              cost:
                id === openId
                  ? 2000
                  : ends.has(id)
                    ? 150
                    : foreground.concepts.has(id)
                      ? 60
                      : 20,
            },
          ],
    );
    for (const [id, spot] of placeLabels(labels, obstacles))
      spots.current.set(id, spot);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [settled, inFront, keptBright, openId, room]);

  const open = useMemo(() => openBridges(concepts), [concepts]);

  return (
    <>
      <ViewportPortal>
        <svg className="connections" width="1" height="1" aria-hidden="true">
          {[...stones.entries()].map(([id, stone]) => {
            const concept = concepts[id];
            const parent = concept?.parentId
              ? stones.get(concept.parentId)
              : undefined;
            if (!concept || !parent) return null;
            const bright =
              !foreground ||
              [id, concept.parentId!].every((end) =>
                foreground.concepts.has(end),
              );
            return (
              <path
                key={id}
                className="branch"
                d={branch(parent, stone)}
                data-topic={concept.status === "Unexplored" || undefined}
                data-bridge={onOpenBridge(concept, open) || undefined}
                data-folded={stone.folded || undefined}
                data-path={onPath.has(id) || undefined}
                data-dimmed={!bright || undefined}
              />
            );
          })}
          {links.map(({ link, curve }) => (
            <path
              key={link.id}
              className="cross-link"
              d={pathOf(curve)}
              data-dimmed={!!foreground || undefined}
            />
          ))}
        </svg>
        {/* Every Cross-link is drawn again above the pebbles, where the ones in focus fade in. */}
        <svg
          className="connections in-front"
          width="1"
          height="1"
          aria-hidden="true"
        >
          {links.map(({ link, inFront, curve }) => (
            <g key={link.id} data-in-front={inFront || undefined}>
              <path className="casing" d={pathOf(curve)} />
              <path className="cross-link" d={pathOf(curve)} />
              <circle cx={curve.a.x} cy={curve.a.y} r={4.5 * scale} />
              <circle cx={curve.b.x} cy={curve.b.y} r={4.5 * scale} />
            </g>
          ))}
        </svg>
        {/* A Hop of a Bridge reads as a sentence along its path: "Tephra leads to Pumice". */}
        {[...stones.entries()].map(([id, stone]) => {
          const concept = concepts[id];
          const parent = concept?.parentId
            ? stones.get(concept.parentId)
            : undefined;
          if (!concept?.hopLabel || !parent || stone.folded) return null;
          const { x, y } = middleOf(parent, stone);
          const bright =
            !foreground ||
            [id, concept.parentId!].every((end) =>
              foreground.concepts.has(end),
            );
          return (
            <div
              key={`hop-${id}`}
              className="hop-label"
              data-dimmed={!bright || undefined}
              // Once its Bridge is cemented the label fades away, as the path becomes a branch like any other.
              data-gone={!onOpenBridge(concept, open) || undefined}
              style={{
                transform: `translate(${x}px, ${y}px) translate(-50%, -50%) scale(${scale})`,
              }}
            >
              {concept.hopLabel}
            </div>
          );
        })}
        {links.map(({ link, inFront, curve }) => {
          const spot = spots.current.get(link.id);
          if (!spot) return null;
          const { x, y } = pointAt(curve, spot);
          return (
            <div
              key={link.id}
              className="link-label"
              data-in-front={inFront || undefined}
              style={{
                transform: `translate(${x}px, ${y}px) translate(-50%, -50%) scale(${scale})`,
              }}
            >
              {link.label}
            </div>
          );
        })}
      </ViewportPortal>
    </>
  );
}
