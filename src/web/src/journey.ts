import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import {
  askAbout,
  ConceptError,
  DailyCapError,
  fetchJourney,
  fetchJourneyIfChanged,
  fetchPublicSections,
  fetchSections,
  fetchVersions,
  LostTouchError,
  OutOfQuotaError,
  restoreVersion,
  sameName,
  saveLastRead,
  writeAfresh,
  writeTheBridge,
  type BridgeWriteEvent,
  type ConceptEvent,
  type ConceptView,
  type CrossLink,
  type Details,
  type JourneyView,
  type RequestKind,
  type SectionView,
} from "./ai";

export type { CrossLink, ExplorationStatus } from "./ai";

/** What can be asked about a Concept that has been written. */
export type Asking = Exclude<RequestKind, "explore">;
export const addsText = (asking: Asking | "refresh" | null) =>
  asking === "tellMeMore" || asking === "question";

/** An Unexplored Concept is a Related Topic: it has a name and a reason, but no text. */
export interface Concept extends ConceptView {
  /** The first is the original text; each "Tell me more" and each question adds one. Null when saved text is not loaded yet. */
  sections: SectionView[] | null;
  /** What is being written for it now. 'refresh' writes the whole text afresh, and keeps the text it has on screen till then. */
  busy: Asking | "refresh" | null;
  /** While it is written afresh: which part is being written, from 0, of how many. */
  rewriting?: { part: number; of: number } | null;
  /** Its text's Version, once it has been written afresh or an earlier one brought back here. */
  version?: number;
  /** Why the last request for this Concept failed. */
  error: string | null;
  /** The last request failed because the provider writing is out of credit, so another can be chosen. */
  outOfQuota?: boolean;
  /** The last request failed because a Daily cap was reached, so what is said of it changes once writing starts again. */
  dailyCap?: boolean;
}

/** What a Concept keeps of its last request once another starts, or its text arrives. */
const NO_FAILURE = { error: null, outOfQuota: false, dailyCap: false };

/** What a Concept keeps of a request that failed. */
const failureOf = (error: unknown) => ({
  error:
    error instanceof ConceptError ? error.message : "Something went wrong.",
  outOfQuota: error instanceof OutOfQuotaError,
  dailyCap: error instanceof DailyCapError,
});

export interface KnowledgeJourney {
  id: string;
  rootId: string;
  concepts: Record<string, Concept>;
  crossLinks: CrossLink[];
}

/** How often to ask after text that is being written without us listening, after a reload for example. */
const FOLLOW_EVERY = 2000;
/** How often an open journey asks whether an agent, or another reader, changed it. Only while the page is in view. */
const LIVE_EVERY = 8000;

const conceptFrom = (view: ConceptView): Concept => ({
  ...view,
  sections: view.status === "Reading" ? null : [],
  busy: view.writing && view.status === "Reading" ? "moreTopics" : null,
  ...NO_FAILURE,
});

const withCrossLinks = (known: CrossLink[], found: CrossLink[]) => [
  ...known,
  ...found.filter((l) => !known.some((k) => k.id === l.id)),
];

export const childrenOf = (journey: KnowledgeJourney, id: string) =>
  Object.values(journey.concepts).filter((c) => c.parentId === id);

const samePages = (a: ConceptView["pages"], b: ConceptView["pages"]): boolean =>
  (a ?? []).map((p) => p.id).join() === (b ?? []).map((p) => p.id).join();

/** The journey as the server has it, except for Concepts we are hearing about right now. */
function caughtUp(
  journey: KnowledgeJourney,
  view: JourneyView,
  listening: Set<string>,
): KnowledgeJourney {
  const concepts = { ...journey.concepts };
  for (const found of view.concepts) {
    const known: (typeof concepts)[string] | undefined = concepts[found.id];
    if (
      known &&
      (listening.has(found.id) ||
        (known.status === found.status &&
          known.writing === found.writing &&
          known.name === found.name &&
          known.why === found.why &&
          known.summary === found.summary &&
          samePages(known.pages, found.pages)))
    )
      continue;
    const next = conceptFrom(found);
    // Text already on screen stays there until the saved text replaces it.
    const sections =
      known?.status === "Reading" ? known.sections : next.sections;
    concepts[found.id] = {
      ...next,
      sections,
      opened: found.opened || (known?.opened ?? false),
    };
  }
  return {
    ...journey,
    concepts,
    crossLinks: withCrossLinks(journey.crossLinks, view.crossLinks),
  };
}

/** @param onOutOfQuota Told when writing fails because the provider writing is out of credit or quota. */
export function useJourney(
  saved: JourneyView,
  onOutOfQuota?: (error: OutOfQuotaError, conceptId: string) => void,
  /** Told of the journey as the server has it, each time following it live finds it changed: its Bridges and tray. */
  onLive?: (view: JourneyView) => void,
) {
  const publicToken = saved.publicToken;
  const heardOutOfQuota = useRef(onOutOfQuota);
  heardOutOfQuota.current = onOutOfQuota;
  const heardLive = useRef(onLive);
  heardLive.current = onLive;
  const abort = useMemo(() => new AbortController(), []);
  const listening = useRef(new Set<string>()).current;
  const ref = useRef<KnowledgeJourney>(null!);
  if (!ref.current) {
    ref.current = {
      id: saved.id,
      rootId: saved.rootId,
      concepts: Object.fromEntries(
        saved.concepts.map((c) => [c.id, conceptFrom(c)]),
      ),
      crossLinks: saved.crossLinks,
    };
  }
  const [journey, setJourney] = useState(ref.current);

  const update = useCallback(
    (change: (j: KnowledgeJourney) => KnowledgeJourney) => {
      ref.current = change(ref.current);
      setJourney(ref.current);
    },
    [],
  );

  const patch = useCallback(
    (id: string, change: (c: Concept) => Partial<Concept>) =>
      update((j) => ({
        ...j,
        concepts: {
          ...j.concepts,
          [id]: { ...j.concepts[id], ...change(j.concepts[id]) },
        },
      })),
    [update],
  );

  const loadText = useCallback(
    async (id: string) => {
      try {
        const sections = publicToken
          ? await fetchPublicSections(publicToken, id)
          : await fetchSections(ref.current.id, id);
        // With text on screen, a failure is of something the reader asked for, which reading it again doesn't settle.
        if (!listening.has(id))
          patch(id, (c) => ({
            sections,
            ...(!c.sections?.length && NO_FAILURE),
          }));
      } catch (error) {
        patch(id, (c) => (c.sections?.length ? {} : failureOf(error)));
      }
    },
    [listening, patch, publicToken],
  );

  /** Loads the journey again, and takes in what changed elsewhere. Returns it as the server has it now. */
  const catchUp = useCallback(async () => {
    const view = await fetchJourney(ref.current.id);
    if (abort.signal.aborted) return view;
    const before = ref.current.concepts;
    update((j) => caughtUp(j, view, listening));
    for (const c of Object.values(ref.current.concepts)) {
      if (before[c.id]?.writing && !c.writing && c.sections?.length)
        void loadText(c.id);
    }
    return view;
  }, [abort, listening, loadText, update]);

  const run = useCallback(
    /** Returns the Concepts it led to. */
    async (
      id: string,
      kind: RequestKind,
      details?: Details,
      /** What exploring it streams, when that comes from elsewhere, such as Write the bridge. */
      events?: AsyncIterable<ConceptEvent>,
    ): Promise<ConceptView[]> => {
      const concept = ref.current.concepts[id];
      const adding = kind !== "explore" && addsText(kind);
      const section = adding ? concept.sections!.length : 0;
      let ledTo: ConceptView[] = [];
      let lostTouch = false;
      listening.add(id);
      try {
        for await (const event of events ??
          askAbout(ref.current.id, id, kind, abort.signal, details)) {
          if (event.type === "text" || event.type === "asset") {
            patch(id, (c) => {
              const sections = [...c.sections!];
              const written = sections[section] ?? {
                text: "",
                writtenAt: null,
                wikipedia: null,
                zotero: null,
                passages: [],
              };
              sections[section] =
                event.type === "asset"
                  ? { ...written, asset: event.asset }
                  : { ...written, text: written.text + event.chunk };
              return { sections };
            });
          } else if (event.type === "textComplete") {
            const {
              writtenAt,
              wikipedia,
              zotero = "Off",
              passages,
              asset,
              media = null,
              model,
              provider,
              sources,
              visibility,
            } = event;
            patch(id, (c) => ({
              sections: c.sections!.map((s, i) =>
                i === section
                  ? {
                      ...s,
                      writtenAt,
                      wikipedia,
                      zotero,
                      passages,
                      asset,
                      media,
                      model,
                      provider,
                      sources,
                      visibility,
                    }
                  : s,
              ),
            }));
            // The text can be read while its Related Topics are still being worked out.
            if (kind === "explore")
              patch(id, () => ({
                status: "Reading",
                exploredAt: writtenAt,
                busy: "moreTopics",
              }));
          } else if (event.type === "connected") {
            ledTo = event.concepts;
            patch(id, (c) => ({ summary: c.summary || event.summary }));
            if (kind === "ownTopic" || kind === "highlight") {
              const [{ id: topicId, name }] = event.concepts;
              const topic = { id: topicId, name };
              const highlight = {
                words: details!.highlight!,
                start: details!.start!,
                topic,
              };
              patch(id, (c) => ({
                sections: c.sections!.map((s, i) =>
                  i !== details!.section
                    ? s
                    : kind === "ownTopic"
                      ? { ...s, topic }
                      : {
                          ...s,
                          highlights: [...(s.highlights ?? []), highlight],
                        },
                ),
              }));
            }
            update((j) => ({
              ...j,
              // One that is known already may have text, or be gaining it.
              concepts: {
                ...j.concepts,
                ...Object.fromEntries(
                  event.concepts
                    .filter((c) => !j.concepts[c.id])
                    .map((c) => [c.id, conceptFrom(c)]),
                ),
              },
              crossLinks: withCrossLinks(j.crossLinks, event.crossLinks),
            }));
          } else {
            // Another device explored this name first, so this map is out of date.
            if (ref.current.concepts[id].status === "Loading") {
              location.reload();
              return [];
            }
            update((j) => {
              const { [id]: _merged, ...others } = j.concepts;
              // A Section or Highlight that became this topic leads to the existing Concept from now on.
              const { id: existingId, name } = others[event.conceptId];
              const lead = <T extends { id: string } | null | undefined>(
                topic: T,
              ) => (topic?.id === id ? { id: existingId, name } : topic) as T;
              const concepts = Object.fromEntries(
                Object.values(others).map((c) => [
                  c.id,
                  {
                    ...c,
                    sections:
                      c.sections &&
                      c.sections.map((s) => ({
                        ...s,
                        topic: lead(s.topic),
                        highlights: s.highlights?.map((h) => ({
                          ...h,
                          topic: lead(h.topic),
                        })),
                      })),
                  },
                ]),
              );
              return {
                ...j,
                concepts,
                crossLinks: withCrossLinks(
                  j.crossLinks,
                  event.crossLink ? [event.crossLink] : [],
                ),
              };
            });
            return [];
          }
        }
      } catch (error) {
        if (abort.signal.aborted) return [];
        if (error instanceof LostTouchError) {
          // The server carries on without us. Following it takes over from here.
          lostTouch = true;
          patch(id, () => ({ writing: true }));
          return [];
        }
        console.error(error);
        if (error instanceof OutOfQuotaError)
          heardOutOfQuota.current?.(error, id);
        patch(id, (c) => ({
          ...failureOf(error),
          // Text that never finished is dropped, and a Concept left without any goes back to Unexplored.
          ...(c.status === "Loading" && { status: "Unexplored", sections: [] }),
          ...(adding && { sections: c.sections!.slice(0, section) }),
        }));
      } finally {
        listening.delete(id);
        if (ref.current.concepts[id] && !lostTouch && !abort.signal.aborted)
          patch(id, () => ({ busy: null }));
      }
      return ledTo;
    },
    [abort, listening, patch, update],
  );

  /**
   * Explores a Related Topic and returns the id of the Concept to show. If that name is already on the
   * map, the server turns the topic into a Cross-link to the existing Concept instead of a second copy.
   */
  const explore = useCallback(
    (id: string): string => {
      const concept = ref.current.concepts[id];
      if (concept.status !== "Unexplored" || listening.has(id)) return id;
      const existing = Object.values(ref.current.concepts).find(
        (c) => c.status !== "Unexplored" && sameName(c.name, concept.name),
      );
      if (!existing)
        patch(id, () => ({
          status: "Loading",
          ...NO_FAILURE,
        }));
      void run(id, "explore");
      return existing?.id ?? id;
    },
    [listening, patch, run],
  );

  /**
   * Write the bridge: the server explores the Bridge's Unexplored stones in order, and each is shown as it is written,
   * as exploring it would. Throws when the server refuses it; a stone that fails shows why, as exploring it would.
   */
  const writeBridge = useCallback(
    async (bridgeId: string) => {
      const stream = writeTheBridge(ref.current.id, bridgeId, abort.signal);
      let step: IteratorResult<BridgeWriteEvent> = await stream.next();
      let elsewhere = false;
      // One stone's events, up to its `written`. A stone whose name was explored elsewhere meanwhile has none: it stays
      // Unexplored, as it stays on the Bridge.
      async function* stone(): AsyncGenerator<ConceptEvent> {
        for (;;) {
          step = await stream.next();
          if (step.done) return;
          const { type } = step.value;
          if (type === "alreadyOnMap") elsewhere = true;
          if (
            type === "alreadyOnMap" ||
            type === "writing" ||
            type === "written"
          )
            return;
          yield step.value;
        }
      }
      while (!step.done) {
        const event = step.value;
        if (event.type === "writing" && ref.current.concepts[event.conceptId]) {
          const id = event.conceptId;
          patch(id, () => ({
            status: "Loading",
            ...NO_FAILURE,
          }));
          elsewhere = false;
          await run(id, "explore", undefined, stone());
          if (elsewhere)
            patch(id, () => ({
              status: "Unexplored",
              sections: [],
              busy: null,
            }));
          if (!step.done && step.value.type === "writing") continue;
        }
        if (step.done) break;
        step = await stream.next();
      }
    },
    [abort, patch, run],
  );

  const ask = useCallback(
    async (
      id: string,
      kind: Asking,
      details?: Details,
    ): Promise<ConceptView[]> => {
      const concept = ref.current.concepts[id];
      if (concept.status !== "Reading" || concept.busy || !concept.sections)
        return [];
      patch(id, () => ({ busy: kind, ...NO_FAILURE }));
      return run(id, kind, details);
    },
    [patch, run],
  );

  const failed = useCallback(
    (id: string, error: unknown) => {
      console.error(error);
      if (error instanceof OutOfQuotaError)
        heardOutOfQuota.current?.(error, id);
      patch(id, () => failureOf(error));
    },
    [patch],
  );

  /**
   * Writes the whole text afresh with the model chosen now. The text stays as it is until all of the new one is saved,
   * and stays as it is if writing fails.
   */
  const refresh = useCallback(
    async (id: string) => {
      const concept = ref.current.concepts[id];
      if (concept.status !== "Reading" || concept.busy || !concept.sections)
        return;
      const of = concept.sections.length;
      patch(id, () => ({
        busy: "refresh",
        rewriting: { part: 0, of },
        ...NO_FAILURE,
      }));
      listening.add(id);
      let lostTouch = false;
      try {
        for await (const event of writeAfresh(
          ref.current.id,
          id,
          abort.signal,
        )) {
          if (event.type === "rewriting")
            patch(id, () => ({ rewriting: { part: event.section, of } }));
          else if (event.type === "refreshed")
            patch(id, (c) => ({
              version: event.version,
              summary: event.summary ?? c.summary,
            }));
        }
        listening.delete(id);
        await loadText(id);
      } catch (error) {
        if (abort.signal.aborted) return;
        if (error instanceof LostTouchError) {
          // The server carries on without us, and following it loads the new text once it is saved.
          lostTouch = true;
          patch(id, () => ({ writing: true }));
          return;
        }
        failed(id, error);
      } finally {
        listening.delete(id);
        if (ref.current.concepts[id] && !abort.signal.aborted) {
          patch(id, () => ({
            busy: lostTouch ? "moreTopics" : null,
            rewriting: null,
          }));
        }
      }
    },
    [abort, failed, listening, loadText, patch],
  );

  /** Brings back an earlier Version of the text, keeping the one it has now as another. */
  const restore = useCallback(
    async (id: string, version: number) => {
      const concept = ref.current.concepts[id];
      if (concept.busy) return;
      patch(id, () => NO_FAILURE);
      try {
        await restoreVersion(ref.current.id, id, version);
        await loadText(id);
        patch(id, () => ({ version }));
      } catch (error) {
        failed(id, error);
      }
    },
    [failed, loadText, patch],
  );

  /**
   * Takes deleted Concepts off the map, as the server has: their Cross-links go, a Section made into one of them leads
   * nowhere, and words highlighted toward one are no longer highlighted.
   */
  const drop = useCallback(
    (deleted: string[]) => {
      const gone = new Set(deleted);
      update((j) => ({
        ...j,
        concepts: Object.fromEntries(
          Object.values(j.concepts)
            .filter((c) => !gone.has(c.id))
            .map((c) => [
              c.id,
              {
                ...c,
                sections:
                  c.sections &&
                  c.sections.map((s) => ({
                    ...s,
                    topic: s.topic && gone.has(s.topic.id) ? null : s.topic,
                    highlights: s.highlights?.filter(
                      (h) => !gone.has(h.topic.id),
                    ),
                  })),
              },
            ]),
        ),
        crossLinks: j.crossLinks.filter(
          (l) => !gone.has(l.from) && !gone.has(l.to),
        ),
      }));
    },
    [update],
  );

  /** Puts Concepts the server has saved on the map, such as a Bridge's stones, with any Cross-links it saved with them. */
  const add = useCallback(
    (views: ConceptView[], links: CrossLink[] = []) =>
      update((j) => ({
        ...j,
        concepts: {
          ...j.concepts,
          ...Object.fromEntries(views.map((v) => [v.id, conceptFrom(v)])),
        },
        crossLinks: links.length
          ? withCrossLinks(j.crossLinks, links)
          : j.crossLinks,
      })),
    [update],
  );

  const versionsOf = useCallback(
    (id: string) => fetchVersions(ref.current.id, id),
    [],
  );

  const markOpened = useCallback(
    (id: string) => {
      patch(id, () => ({ opened: true }));
      // Through a public link, nobody's place is kept.
      if (publicToken) return;
      // Losing the reader's place is not worth interrupting them for.
      saveLastRead(ref.current.id, id).catch(console.warn);
    },
    [patch, publicToken],
  );

  // An agent writes to the journey over MCP, and another reader may too: while it is open and in view, the page asks
  // every few seconds whether anything changed, answered 304 while nothing has.
  const etag = useRef<string | null>(null);
  const updatedAt = useRef(saved.updatedAt ?? null);
  const followLive = useCallback(async () => {
    // The reader's own writing is heard as it happens; what it changes is asked about once it is done.
    if (listening.size) return;
    const known = etag.current;
    const found = await fetchJourneyIfChanged(ref.current.id, known);
    if (!found || abort.signal.aborted || listening.size) return;
    etag.current = found.etag;
    // Only a change to the journey itself reads text again: a new tag alone may come from something else the view
    // shows, such as a lock.
    const changed = found.view.updatedAt !== updatedAt.current;
    updatedAt.current = found.view.updatedAt ?? null;
    const before = ref.current.concepts;
    update((j) => caughtUp(j, found.view, listening));
    heardLive.current?.(found.view);
    if (!changed) return;
    // Text on screen may have gained a Section, or been revised: it is read again.
    for (const c of Object.values(ref.current.concepts))
      if (
        before[c.id] &&
        c.status === "Reading" &&
        c.sections?.length &&
        !c.busy &&
        !c.writing
      )
        void loadText(c.id);
  }, [abort, listening, loadText, update]);
  useEffect(() => {
    if (publicToken) return;
    const ask = () => {
      if (!document.hidden) followLive().catch(console.warn);
    };
    const timer = setInterval(ask, LIVE_EVERY);
    document.addEventListener("visibilitychange", ask);
    return () => {
      clearInterval(timer);
      document.removeEventListener("visibilitychange", ask);
    };
  }, [followLive, publicToken]);

  const isBehind = Object.values(journey.concepts).some(
    (c) => c.writing && !listening.has(c.id),
  );
  useEffect(() => {
    if (!isBehind) return;
    const timer = setInterval(
      () => catchUp().catch(console.warn),
      FOLLOW_EVERY,
    );
    return () => clearInterval(timer);
  }, [isBehind, catchUp]);

  useEffect(() => () => abort.abort(), [abort]);

  return {
    journey,
    explore,
    writeBridge,
    ask,
    refresh,
    restore,
    versionsOf,
    markOpened,
    loadText,
    drop,
    add,
    catchUp,
  };
}

/** A Concept and everything that grew from it, the Concept first. */
/**
 * The Bridges none of whose stones is explored yet. Exploring any one cements its Bridge: from then on its stones are
 * Related Topics like any other, and the Bridge can't be swapped for another.
 */
export function openBridges(concepts: Record<string, Concept>): Set<string> {
  const all = new Set<string>();
  const cemented = new Set<string>();
  for (const c of Object.values(concepts)) {
    if (!c.bridgeId) continue;
    all.add(c.bridgeId);
    if (c.status !== "Unexplored") cemented.add(c.bridgeId);
  }
  return all.difference(cemented);
}

/** A stone of a Bridge still open, drawn as part of the way across: a dotted path with its Hop's label. */
export const onOpenBridge = (c: Concept, open: ReadonlySet<string>) =>
  !!c.bridgeId && open.has(c.bridgeId);

export function branchOf(journey: KnowledgeJourney, id: string): Concept[] {
  const branch = [journey.concepts[id]];
  for (let i = 0; i < branch.length; i++)
    branch.push(...childrenOf(journey, branch[i].id));
  return branch;
}

/**
 * What else goes when a Concept is deleted, as the server works it out: each Bridge not yet explored that ends on what
 * goes, and starts outside it, goes with its stones and all that grew from them, and so on for Bridges that end on
 * those, until none is left.
 */
export function bridgesGoingWith(
  journey: KnowledgeJourney,
  id: string,
  bridges: { id: string; fromId: string; toId?: string | null }[],
  open: ReadonlySet<string>,
): { bridges: number; topics: Concept[] } {
  const going = new Set(branchOf(journey, id).map((c) => c.id));
  const taken = new Set<string>();
  const topics: Concept[] = [];
  for (let more = true; more;) {
    more = false;
    for (const b of bridges) {
      if (taken.has(b.id) || !b.toId || !going.has(b.toId) || !open.has(b.id))
        continue;
      const first = Object.values(journey.concepts).find(
        (c) => c.bridgeId === b.id && c.parentId === b.fromId,
      );
      if (!first || going.has(first.id)) continue;
      taken.add(b.id);
      more = true;
      for (const c of branchOf(journey, first.id))
        if (!going.has(c.id)) {
          going.add(c.id);
          topics.push(c);
        }
    }
  }
  return { bridges: taken.size, topics };
}
