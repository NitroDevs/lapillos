import { useCallback, useEffect, useRef, useState } from "react";
import type { KnowledgeJourney } from "./journey";

/** What comes to the front of the map when one Concept is in focus. Everything else drops back. */
export interface Foreground {
  concepts: Set<string>;
  crossLinks: Set<string>;
}

export const hasCrossLinks = ({ crossLinks }: KnowledgeJourney, id: string) =>
  crossLinks.some((l) => l.from === id || l.to === id);

/** The Concept and everything above it, up to the root. */
export function pathFrom(
  { concepts }: KnowledgeJourney,
  start: string,
): Set<string> {
  const path = new Set<string>();
  for (let id: string | null = start; id; id = concepts[id]?.parentId ?? null)
    path.add(id);
  return path;
}

export function foregroundOf(
  journey: KnowledgeJourney,
  focusId: string,
  openId: string | null,
  /** Narrows the foreground to one of the focused Concept's Cross-links. */
  pointedLinkId: string | null,
): Foreground {
  const touching = journey.crossLinks.filter(
    (l) => l.from === focusId || l.to === focusId,
  );
  const pointed = touching.filter((l) => l.id === pointedLinkId);
  const links = pointed.length ? pointed : touching;
  const concepts = new Set([
    ...pathFrom(journey, focusId),
    ...links.flatMap((l) => [l.from, l.to]),
  ]);
  for (const c of Object.values(journey.concepts)) {
    // The ways onward from here stay in front too, and so does anything still hot.
    const onward =
      c.parentId === focusId &&
      (c.status === "Unexplored" || focusId === openId);
    if (onward || c.status === "Loading") concepts.add(c.id);
  }
  return { concepts, crossLinks: new Set(links.map((l) => l.id)) };
}

/**
 * The Concept under the pointer, once the pointer has settled there. Crossing a pebble on the way to
 * another, or the gap between two, changes nothing.
 */
export function useHover() {
  const [hoverId, setHoverId] = useState<string | null>(null);
  const latest = useRef<string | null>(null);
  const timer = useRef(0);
  const setHover = useCallback((id: string | null) => {
    if (id === latest.current) return;
    latest.current = id;
    clearTimeout(timer.current);
    timer.current = window.setTimeout(() => setHoverId(id), id ? 140 : 280);
  }, []);
  /** Lets the keyboard take over from a pointer that was left lying on a pebble. */
  const forgetHover = useCallback(() => {
    latest.current = null;
    clearTimeout(timer.current);
    setHoverId(null);
  }, []);
  useEffect(() => () => clearTimeout(timer.current), []);
  return { hoverId, setHover, forgetHover };
}
