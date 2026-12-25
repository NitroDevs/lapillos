import { sameName, type ConceptView, type JourneyView } from "./ai.ts";
import type { Concept, CrossLink, KnowledgeJourney } from "./journey";

/** What a Concept keeps of its last request once another starts, or its text arrives. */
export const NO_FAILURE = {
  error: null,
  outOfQuota: false,
  dailyCap: false,
  unwritten: null,
};

export const conceptFrom = (view: ConceptView): Concept => ({
  ...view,
  sections: view.status === "Reading" ? null : [],
  busy: view.writing && view.status === "Reading" ? "moreTopics" : null,
  ...NO_FAILURE,
});

export const withCrossLinks = (known: CrossLink[], found: CrossLink[]) => [
  ...known,
  ...found.filter((l) => !known.some((k) => k.id === l.id)),
];

const samePages = (a: ConceptView["pages"], b: ConceptView["pages"]): boolean =>
  (a ?? []).map((p) => p.id).join() === (b ?? []).map((p) => p.id).join();

/** Where a Concept is on the map and how it came there, which merging changes and writing doesn't. */
const placeIn = (c: ConceptView) => ({
  parentId: c.parentId,
  side: c.side,
  tone: c.tone,
  origin: c.origin,
  reader: c.reader ?? null,
  readerId: c.readerId ?? null,
  otherNames: c.otherNames ?? null,
  bridgeId: c.bridgeId ?? null,
  hopLabel: c.hopLabel ?? null,
  looseTopicId: c.looseTopicId ?? null,
  // The earlier of the two, once merged.
  exploredAt: c.exploredAt,
});

/** The Concept at the place the server has it. The same object where nothing moved, so that it isn't drawn again. */
const moved = (known: Concept, found: ConceptView): Concept => {
  const place = placeIn(found);
  return JSON.stringify(placeIn(known)) === JSON.stringify(place)
    ? known
    : { ...known, ...place };
};

/**
 * The Concept that stands in for one that has gone: the one it was merged into, which has its name now, or else the
 * nearest one above it that is still there.
 */
function heirOf(
  gone: Concept,
  before: KnowledgeJourney,
  view: JourneyView,
): string {
  const namesakes = view.concepts.filter((c) =>
    [c.name, ...(c.otherNames ?? [])].some((n) => sameName(n, gone.name)),
  );
  const namesake =
    namesakes.find((c) => c.status !== "Unexplored") ?? namesakes[0];
  if (namesake) return namesake.id;
  const left = new Set(view.concepts.map((c) => c.id));
  for (let at = gone.parentId; at; at = before.concepts[at]?.parentId ?? null)
    if (left.has(at)) return at;
  return view.rootId;
}

/** The Concept itself, or the one that stands in for it once it has gone from the map. */
export function standing(
  { concepts, heirs, rootId }: KnowledgeJourney,
  id: string,
): string {
  // Each stood on the map when the one before it went, so this ends.
  for (let at: string | undefined = id; at; at = heirs[at])
    if (concepts[at]) return at;
  return rootId;
}

/**
 * The journey as the server has it: what is new or changed there, and without what has gone. Concepts we are hearing
 * about right now keep what we heard, at the place the server has them.
 * @param asked The journey as it was when the server was asked. What was added since isn't in its answer.
 */
export function caughtUp(
  journey: KnowledgeJourney,
  view: JourneyView,
  listening: ReadonlySet<string>,
  asked: KnowledgeJourney,
): KnowledgeJourney {
  const inView = new Set(view.concepts.map((c) => c.id));
  const heirs = { ...journey.heirs };
  const concepts: Record<string, Concept> = {};
  for (const c of Object.values(journey.concepts)) {
    if (inView.has(c.id) || listening.has(c.id) || !asked.concepts[c.id])
      concepts[c.id] = c;
    else if (!inView.has(heirs[c.id])) heirs[c.id] = heirOf(c, journey, view);
  }
  for (const found of view.concepts) {
    const known: Concept | undefined = concepts[found.id];
    if (known && listening.has(found.id)) {
      concepts[found.id] = moved(known, {
        ...found,
        exploredAt: known.exploredAt,
      });
      continue;
    }
    if (
      known &&
      known.status === found.status &&
      known.writing === found.writing &&
      known.name === found.name &&
      known.why === found.why &&
      known.summary === found.summary &&
      samePages(known.pages, found.pages)
    ) {
      concepts[found.id] = moved(known, found);
      continue;
    }
    const next = conceptFrom(found);
    concepts[found.id] = {
      ...next,
      // Text already on screen stays there until the saved text replaces it.
      sections: known?.status === "Reading" ? known.sections : next.sections,
      opened: found.opened || (known?.opened ?? false),
    };
  }
  // The server hasn't said yet where these are, and what they hung from may have gone.
  for (const c of Object.values(concepts))
    if (!inView.has(c.id) && c.parentId && !concepts[c.parentId])
      concepts[c.id] = {
        ...c,
        parentId: heirs[c.parentId] ?? view.rootId,
      };
  const known = new Set(asked.crossLinks.map((l) => l.id));
  return {
    ...journey,
    rootId: view.rootId,
    concepts,
    heirs,
    // The server's own, as merging gives a Cross-link another end.
    crossLinks: withCrossLinks(
      view.crossLinks,
      journey.crossLinks.filter(
        (l) => !known.has(l.id) && concepts[l.from] && concepts[l.to],
      ),
    ),
  };
}
