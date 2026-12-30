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
  mergedNames: c.mergedNames ?? null,
  bridgeId: c.bridgeId ?? null,
  hopLabel: c.hopLabel ?? null,
  wikipediaLinked: c.wikipediaLinked ?? null,
  hopEvidence: c.hopEvidence ?? null,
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
 * The Concept that one that has gone was merged into, as far as the map shows it: what grew from the one that went hangs
 * from it now, its Cross-links lead there, or its name was given to it. Two topics may share a name, so a name it had
 * already says nothing. Undefined when nothing shows it, as when it was deleted.
 */
function mergedInto(
  gone: Concept,
  before: KnowledgeJourney,
  view: JourneyView,
): string | undefined {
  for (const c of view.concepts)
    if (before.concepts[c.id]?.parentId === gone.id && c.parentId !== gone.id)
      // One that was kept over the Concept it grew from took its place. The rest hang from the one that was kept.
      return c.parentId === gone.parentId ? c.id : c.parentId!;
  for (const l of view.crossLinks) {
    const was = before.crossLinks.find((k) => k.id === l.id);
    if (was?.from === gone.id && l.from !== gone.id) return l.from;
    if (was?.to === gone.id && l.to !== gone.id) return l.to;
  }
  const named = (c: ConceptView | undefined) =>
    !!c?.otherNames?.some((n) => sameName(n, gone.name));
  return view.concepts.find((c) => {
    const known = before.concepts[c.id];
    return known && named(c) && !named(known);
  })?.id;
}

/** The Concept that stands in for one that has gone: the one it was merged into, or else what stands above it. */
function heirOf(
  gone: Concept,
  before: KnowledgeJourney,
  view: JourneyView,
  inView: ReadonlySet<string>,
): string {
  for (let at: Concept | undefined = gone; at;) {
    // Told by the server, when it was merged here.
    const told = before.heirs[at.id];
    const into = told ?? mergedInto(at, before, view);
    if (into && inView.has(into)) return into;
    if (!at.parentId) break;
    if (inView.has(at.parentId)) return at.parentId;
    at = before.concepts[at.parentId];
  }
  return view.rootId;
}

/** The Concept with nothing in its text leading to those that have gone, until its text is read again. */
export function withoutLinksTo(c: Concept, gone: ReadonlySet<string>): Concept {
  if (
    !c.sections?.some(
      (s) =>
        (s.topic && gone.has(s.topic.id)) ||
        s.highlights?.some((h) => gone.has(h.topic.id)),
    )
  )
    return c;
  return {
    ...c,
    sections: c.sections.map((s) => ({
      ...s,
      topic: s.topic && gone.has(s.topic.id) ? null : s.topic,
      highlights: s.highlights?.filter((h) => !gone.has(h.topic.id)),
    })),
  };
}

/** The journey without the Concepts deleted here, each of which the nearest one left above it stands in for. */
export function without(
  journey: KnowledgeJourney,
  deleted: string[],
): KnowledgeJourney {
  const gone = new Set(deleted);
  const heirs = { ...journey.heirs };
  for (const id of deleted) {
    let at = journey.concepts[id]?.parentId;
    while (at && gone.has(at)) at = journey.concepts[at]?.parentId;
    if (at) heirs[id] = at;
  }
  return {
    ...journey,
    heirs,
    concepts: Object.fromEntries(
      Object.values(journey.concepts)
        .filter((c) => !gone.has(c.id))
        .map((c) => [c.id, withoutLinksTo(c, gone)]),
    ),
    crossLinks: journey.crossLinks.filter(
      (l) => !gone.has(l.from) && !gone.has(l.to),
    ),
  };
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
  const gone = new Set<string>();
  const concepts: Record<string, Concept> = {};
  for (const c of Object.values(journey.concepts)) {
    if (inView.has(c.id) || listening.has(c.id) || !asked.concepts[c.id])
      concepts[c.id] = c;
    else {
      gone.add(c.id);
      heirs[c.id] = heirOf(c, journey, view, inView);
    }
  }
  if (gone.size > 0)
    for (const c of Object.values(concepts))
      concepts[c.id] = withoutLinksTo(c, gone);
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
      // Someone else's writing ending doesn't settle what a merge here left to be written.
      ...(known?.unwritten && {
        error: known.error,
        outOfQuota: known.outOfQuota,
        dailyCap: known.dailyCap,
        unwritten: known.unwritten,
      }),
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
