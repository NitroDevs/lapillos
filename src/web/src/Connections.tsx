import { useId, useMemo, useRef } from "react";
import { ViewportPortal } from "@xyflow/react";
import {
  curveBetween,
  pathOf,
  placeLabels,
  pointAt,
  type LabelSpot,
} from "./crossLinks";
import { pathFrom, type Foreground } from "./focus";
import type { BridgeView, HopEvidence } from "./ai";
import { wordsFor } from "./citations";
import { onOpenBridge, openBridges, type KnowledgeJourney } from "./journey";
import type { Stone } from "./layout";

/** Where the path from parent to child starts and ends. */
function ends(p: Stone, c: Stone) {
  if (c.below)
    return {
      x0: p.x,
      y0: p.y + p.h / 2 - 6,
      x1: c.x,
      y1: c.y - c.h / 2 + 6,
    };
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
  if (c.below) {
    const drop = (y1 - y0) * 0.5;
    return `M${x0} ${y0} C${x0} ${y0 + drop} ${x1} ${y1 - drop} ${x1} ${y1}`;
  }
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
  hidden,
  bridges,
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
  /** The Concepts in collapsed branches. A Cross-link to one is drawn to the stone it is hidden behind. */
  hidden: ReadonlyMap<string, string>;
  /** Every Bridge: one between two Concepts, while open, ends with a Cross-link drawn as its last Hop. */
  bridges: BridgeView[];
  zoom: number;
}) {
  const { concepts, crossLinks, rootId } = journey;
  const onPath = pathFrom(journey, focusId ?? activeId);
  const open = useMemo(() => openBridges(concepts), [concepts]);

  // The Cross-link that closes an open Bridge between two Concepts, from its last stone, is drawn as the Bridge's last
  // Hop, even with Cross-links hidden. Once the Bridge is cemented, it is a Cross-link like any other.
  const closing = useMemo(() => {
    const out = new Map<string, BridgeView>();
    for (const b of bridges) {
      if (!b.toId || !open.has(b.id)) continue;
      const stones = Object.values(concepts).filter((c) => c.bridgeId === b.id);
      const last = stones.find(
        (s) => !stones.some((other) => other.parentId === s.id),
      );
      const link = crossLinks.find(
        (l) => l.from === last?.id && l.to === b.toId,
      );
      if (link) out.set(link.id, b);
    }
    return out;
  }, [bridges, open, concepts, crossLinks]);

  const scale = 1 / Math.max(0.4, Math.min(1, zoom));
  const curveOf = (
    link: { from: string; to: string },
    places: Map<string, Stone> = stones,
  ) => {
    const from = places.get(hidden.get(link.from) ?? link.from);
    const to = places.get(hidden.get(link.to) ?? link.to);
    // Both ends can be behind one stone.
    return from && to && from !== to
      ? curveBetween(from, to, places.get(rootId)!)
      : null;
  };
  const hopCurves = crossLinks.flatMap((link) => {
    const curve = closing.has(link.id) ? curveOf(link) : null;
    return curve
      ? [{ link, label: closing.get(link.id)!.toLabel ?? link.label, curve }]
      : [];
  });
  // Its label goes where along it no stone covers it, as a Cross-link's does.
  const hopSpots = placeLabels(
    hopCurves.map(({ link, label, curve }) => ({
      id: link.id,
      curve,
      near: 0.5,
      w: (label.length * 6.7 + 48) * scale,
      h: 28 * scale,
    })),
    hopCurves.length
      ? [...stones.values()].flatMap((s) =>
          s.folded ? [] : [{ ...s, cost: 100 }],
        )
      : [],
  );
  const hops = hopCurves.map((h) => ({
    ...h,
    spot: hopSpots.get(h.link.id) ?? { t: 0.5, dy: 0 },
  }));
  const links = (showCrossLinks ? crossLinks : []).flatMap((link) => {
    if (closing.has(link.id)) return [];
    const curve = curveOf(link);
    return curve
      ? [{ link, inFront: foreground?.crossLinks.has(link.id), curve }]
      : [];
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
      if (closing.has(link.id)) return [];
      const curve = curveOf(link, settled);
      if (!foreground.crossLinks.has(link.id) || !curve) return [];
      ends.add(link.from).add(link.to);
      // Next to the card while reading, because the other end is often out of sight.
      const near =
        link.from === openId ? 0.14 : link.to === openId ? 0.86 : 0.5;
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
          {hops.map(({ link, curve }) => (
            <path
              key={link.id}
              className="branch closing-hop"
              d={pathOf(curve)}
              data-bridge
              data-dimmed={
                (!!foreground &&
                  ![link.from, link.to].every((end) =>
                    foreground.concepts.has(end),
                  )) ||
                undefined
              }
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
              {onOpenBridge(concept, open) && (
                <HopMark
                  linked={concept.wikipediaLinked}
                  evidence={concept.hopEvidence}
                  sentence={`${concepts[concept.parentId!].name} ${concept.hopLabel} ${concept.name}`}
                />
              )}
            </div>
          );
        })}
        {hops.map(({ link, label, curve, spot }) => {
          const { x, y } = pointAt(curve, spot);
          const bright =
            !foreground ||
            [link.from, link.to].every((end) => foreground.concepts.has(end));
          return (
            <div
              key={`hop-${link.id}`}
              className="hop-label"
              data-dimmed={!bright || undefined}
              style={{
                transform: `translate(${x}px, ${y}px) translate(-50%, -50%) scale(${scale})`,
              }}
            >
              {label}
              <HopMark
                linked={closing.get(link.id)?.closingWikipediaLinked}
                evidence={closing.get(link.id)?.closingEvidence}
                sentence={`${concepts[link.from].name} ${label} ${concepts[link.to].name}`}
              />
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

function HopMark({
  linked,
  evidence,
  sentence,
}: {
  linked: boolean | null | undefined;
  evidence: HopEvidence | null | undefined;
  sentence: string;
}) {
  const id = useId();
  const button = useRef<HTMLButtonElement>(null);
  const title = evidence
    ? evidence.quote
      ? "Supported by a Source"
      : "No supporting quote found"
    : linked
      ? "Linked on Wikipedia"
      : "From the model, not checked";
  const detail = evidence ? (
    <>
      {evidence.quote && evidence.title && evidence.sourceId ? (
        <>
          <span className="hop-quote">“{evidence.quote}”</span>
          {evidence.sourceId === "wikipedia" ? (
            <a
              target="_blank"
              rel="noreferrer"
              href={`https://en.wikipedia.org/wiki/${encodeURIComponent(evidence.title)}`}
            >
              Wikipedia · {evidence.title} (CC BY-SA 4.0)
            </a>
          ) : (
            <span>
              {wordsFor(evidence.sourceId).name} · {evidence.title}
            </span>
          )}
          {evidence.personal && <span> · Personal</span>}
        </>
      ) : (
        "The Passages checked didn’t support this relationship. It may still be accurate."
      )}
      {linked && (
        <span className="hop-also">
          The Wikipedia articles also link to one another.
        </span>
      )}
    </>
  ) : linked ? (
    "One Wikipedia article links to the other. The link may be about something else."
  ) : linked === false ? (
    "No direct link was found between the Wikipedia articles. The relationship may still be accurate."
  ) : (
    "No Wikipedia link check is available for this Hop."
  );
  return (
    <>
      <button
        type="button"
        ref={button}
        className="hop-mark nodrag nopan"
        data-evidence={
          evidence ? (evidence.quote ? "quote" : "unsupported") : undefined
        }
        aria-label={`${sentence}. ${title}`}
        popoverTarget={id}
      >
        <svg
          width="16"
          height="16"
          viewBox="0 0 16 16"
          fill="none"
          stroke="currentColor"
          strokeWidth="1.6"
          strokeLinecap="round"
          aria-hidden="true"
        >
          {evidence ? (
            evidence.quote ? (
              <path d="M7 4Q3 5 3 10v2h4V8H3.3 M14 4q-4 1-4 6v2h4V8h-3.7" />
            ) : (
              <path d="M5 5a3 3 0 1 1 5 2.2Q8 8.5 8 10M8 13v.2" />
            )
          ) : linked ? (
            <path d="M4 12 12 4M5 4h7v7" />
          ) : (
            <circle cx="8" cy="8" r="4" />
          )}
        </svg>
      </button>
      <span
        id={id}
        popover="auto"
        className="hop-detail nopan"
        onToggle={(event) => {
          if (event.newState !== "open" || !button.current) return;
          const box = event.currentTarget;
          const at = button.current.getBoundingClientRect();
          box.style.left = `${Math.max(
            8,
            Math.min(
              innerWidth - box.offsetWidth - 8,
              at.left + (at.width - box.offsetWidth) / 2,
            ),
          )}px`;
          box.style.top = `${Math.max(
            8,
            at.bottom + box.offsetHeight + 16 < innerHeight
              ? at.bottom + 8
              : at.top - box.offsetHeight - 8,
          )}px`;
        }}
      >
        <strong>{title}</strong> {detail}
      </span>
    </>
  );
}
