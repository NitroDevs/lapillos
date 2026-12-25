import type { JourneyHistory } from "./ai";
import type { Concept, KnowledgeJourney } from "./journey";

/** One step of a Replay: a Concept came to the map, or the reader went to one, or both. */
export interface Moment {
  /** Milliseconds since 1970. */
  at: number;
  conceptId: string;
  /** Where the reader was: the Concept itself, unless it was explored in the background. */
  placeId: string;
  /** It came to the map in this step. */
  isNew: boolean;
  /** The reader's first time there. */
  isFirstVisit: boolean;
}

/** What happened, in order. Concepts that were never explored have no part in it. */
export function momentsOf(history: JourneyHistory): Moment[] {
  const explored = new Set(history.explored.map((e) => e.conceptId));
  const events = [
    // A Concept opened at once is visited first, and written a few seconds later. It comes to the map with the visit.
    ...history.visits
      .filter((v) => explored.has(v.conceptId))
      .map((v) => ({ ...v, isVisit: true })),
    ...history.explored.map((e) => ({ ...e, isVisit: false })),
  ].map((e) => ({ ...e, at: Date.parse(e.at) }));
  events.sort((a, b) => a.at - b.at || Number(b.isVisit) - Number(a.isVisit));

  const moments: Moment[] = [];
  const onMap = new Set<string>();
  const visited = new Set<string>();
  let placeId: string | undefined;
  for (const { at, conceptId, isVisit } of events) {
    const isNew = !onMap.has(conceptId);
    if (!isVisit && !isNew) continue;
    onMap.add(conceptId);
    if (isVisit) placeId = conceptId;
    moments.push({
      at,
      conceptId,
      placeId: placeId ?? conceptId,
      isNew,
      isFirstVisit: isVisit && !visited.has(conceptId),
    });
    if (isVisit) visited.add(conceptId);
  }
  return moments;
}

/** The journey as it was at one step. What came between two steps, such as Cross-links, belongs to the earlier one. */
export function journeyAt(
  journey: KnowledgeJourney,
  history: JourneyHistory,
  moments: Moment[],
  step: number,
): KnowledgeJourney {
  const explored = new Set(moments.slice(0, step + 1).map((m) => m.conceptId));
  const until = moments[step + 1]?.at ?? Infinity;
  // A Bridge's stones were there from when it was made, though not explored yet.
  const onMap = new Set([
    ...explored,
    ...(history.bridged ?? [])
      .filter((b) => Date.parse(b.at) < until)
      .map((b) => b.conceptId),
  ]);
  const linked = new Set(
    history.crossLinks.filter((l) => Date.parse(l.at) < until).map((l) => l.id),
  );
  return {
    ...journey,
    concepts: Object.fromEntries(
      Object.entries(journey.concepts).flatMap(
        ([id, c]): [string, Concept][] =>
          explored.has(id)
            ? [[id, { ...c, opened: true }]]
            : onMap.has(id)
              ? [[id, { ...c, status: "Unexplored" }]]
              : [],
      ),
    ),
    crossLinks: journey.crossLinks.filter(
      (l) => linked.has(l.id) && onMap.has(l.from) && onMap.has(l.to),
    ),
  };
}

/** One step in words. */
export function describe(
  { conceptId, placeId, isNew, isFirstVisit }: Moment,
  { concepts }: KnowledgeJourney,
  history: JourneyHistory,
) {
  const { name, origin, parentId } = concepts[conceptId];
  if (!isNew)
    return isFirstVisit ? `You opened ${name}` : `You went back to ${name}`;
  if (parentId === null) return `You started with ${name}`;
  const parent = concepts[parentId].name;
  const words = history.explored.find((e) => e.conceptId === conceptId)?.words;
  const how =
    origin === "Highlight" && words
      ? `from “${words}” in ${parent}`
      : origin === "Suggested"
        ? `suggested in ${parent}`
        : `from your text in ${parent}`;
  return conceptId === placeId
    ? `You explored ${name}, ${how}`
    : `${name} joined in the background, ${how}`;
}
