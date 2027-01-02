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
  nameOwners,
  saveLastRead,
  writeAfresh,
  writeTheBridge,
  type BridgeWriteEvent,
  type ConceptEvent,
  type ConceptMerge,
  type ConceptView,
  type CrossLink,
  type Details,
  type JourneyView,
  type RequestKind,
  type SectionView,
} from "./ai.ts";
import {
  caughtUp,
  conceptFrom,
  NO_FAILURE,
  standing,
  withCrossLinks,
  without,
} from "./caughtUp.ts";

export type { CrossLink, ExplorationStatus } from "./ai.ts";

/** What can be asked about a Concept that has been written. */
export type Asking = Exclude<RequestKind, "explore">;
export const addsText = (asking: Asking | "refresh" | null) =>
  asking === "tellMeMore" || asking === "question" || asking === "tieTogether";

/** What the AI is to do with the text once two Concepts are merged: add a Section on the new links, or make it one text. */
export interface MergeWriting {
  how: "section" | "afresh";
  /** The Concepts that merging joined it to. */
  joined: string[];
}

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
  /** The last request failed, and was to write what a merge left to be written, so it can be asked for again. */
  unwritten?: MergeWriting | null;
}

/** What a Concept keeps of a request that failed. */
const failureOf = (error: unknown) => ({
  error:
    error instanceof ConceptError ? error.message : "Something went wrong.",
  outOfQuota: error instanceof OutOfQuotaError,
  dailyCap: error instanceof DailyCapError,
  unwritten: null,
});

export interface KnowledgeJourney {
  id: string;
  rootId: string;
  concepts: Record<string, Concept>;
  crossLinks: CrossLink[];
  /** For each Concept that has gone since the journey was opened, the one that stands in for it. */
  heirs: Record<string, string>;
}

/** How often to ask after text that is being written without us listening, after a reload for example. */
const FOLLOW_EVERY = 2000;
/** How often an open journey asks whether an agent, or another reader, changed it. Only while the page is in view. */
const LIVE_EVERY = 8000;

export const childrenOf = (journey: KnowledgeJourney, id: string) =>
  Object.values(journey.concepts).filter((c) => c.parentId === id);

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
      heirs: {},
    };
  }
  const [journey, setJourney] = useState(ref.current);
  /** The number of the last time the server was asked for the journey, and the last one whose answer still counts. */
  const looks = useRef({ asked: 0, counts: 0 });
  /** Concepts have gone from the map, so an answer already on its way would bring them back. */
  const outdate = useCallback(() => {
    looks.current.counts = ++looks.current.asked;
  }, []);
  /** The same for each Concept's text, as a read asked for before it changed may be answered after. */
  const reads = useRef(new Map<string, { asked: number; counts: number }>());
  const readsOf = useCallback((id: string) => {
    let of = reads.current.get(id);
    if (!of) reads.current.set(id, (of = { asked: 0, counts: 0 }));
    return of;
  }, []);
  const outdateText = useCallback(
    (id: string) => {
      const of = readsOf(id);
      of.counts = ++of.asked;
    },
    [readsOf],
  );
  /** Concepts others were merged into, whose text hasn't been read since. */
  const unread = useRef(new Set<string>()).current;

  const update = useCallback(
    (change: (j: KnowledgeJourney) => KnowledgeJourney) => {
      ref.current = change(ref.current);
      setJourney(ref.current);
    },
    [],
  );

  const patch = useCallback(
    (id: string, change: (c: Concept) => Partial<Concept>) =>
      update((j) =>
        // It may have been deleted or merged away elsewhere meanwhile.
        j.concepts[id]
          ? {
              ...j,
              concepts: {
                ...j.concepts,
                [id]: { ...j.concepts[id], ...change(j.concepts[id]) },
              },
            }
          : j,
      ),
    [update],
  );

  const loadText = useCallback(
    /** @param quietly Nobody asked for it, so it neither says that it failed nor settles what did. */
    async (id: string, quietly = false) => {
      const of = readsOf(id);
      for (;;) {
        const read = ++of.asked;
        try {
          const sections = publicToken
            ? await fetchPublicSections(publicToken, id)
            : await fetchSections(ref.current.id, id);
          if (listening.has(id)) return;
          if (read < of.counts) continue;
          of.counts = read;
          unread.delete(id);
          patch(id, () => ({ sections, ...(!quietly && NO_FAILURE) }));
        } catch (error) {
          if (quietly) console.warn(error);
          else if (!listening.has(id)) patch(id, () => failureOf(error));
        }
        return;
      }
    },
    [listening, patch, publicToken, readsOf, unread],
  );

  /** Reads again the text on screen, or read before, of each Concept there was, unless it is being written. */
  const readAgain = useCallback(
    (before: Record<string, Concept>) => {
      for (const c of Object.values(ref.current.concepts))
        if (
          before[c.id] &&
          c.status === "Reading" &&
          c.sections?.length &&
          !c.busy &&
          !c.writing
        )
          void loadText(c.id, true);
    },
    [loadText],
  );

  /** Reads all the text read so far again, as what it quotes is called something else now. */
  const readAllAgain = useCallback(() => {
    const now = ref.current.concepts;
    for (const id of Object.keys(now)) outdateText(id);
    readAgain(now);
  }, [outdateText, readAgain]);

  /** Loads the journey again, and takes in what changed elsewhere. Returns it as the server has it now. */
  const catchUp = useCallback(async () => {
    for (;;) {
      const asked = ref.current;
      const look = ++looks.current.asked;
      const view = await fetchJourney(asked.id);
      if (abort.signal.aborted) return view;
      if (look < looks.current.counts) continue;
      looks.current.counts = look;
      const before = ref.current.concepts;
      update((j) => caughtUp(j, view, listening, asked));
      const now = ref.current.concepts;
      // Text that led to one that has gone leads elsewhere, or nowhere.
      if (Object.keys(before).some((id) => !now[id])) readAgain(before);
      else
        for (const c of Object.values(now)) {
          if (before[c.id]?.writing && !c.writing && c.sections?.length)
            void loadText(c.id, true);
        }
      return view;
    }
  }, [abort, listening, loadText, readAgain, update]);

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
      outdateText(id);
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
          } else if (event.type === "alreadyOnMap") {
            // Another device explored this name first, so this map is out of date.
            if (ref.current.concepts[id].status === "Loading") {
              location.reload();
              return [];
            }
            outdate();
            if (event.stays) return [];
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
              // Its own Cross-links lead to the existing Concept too. The server leaves out one that says nothing new,
              // which the next look at the journey does here.
              const led = (end: string) => (end === id ? existingId : end);
              const moved = j.crossLinks
                .map((l) => ({ ...l, from: led(l.from), to: led(l.to) }))
                .filter((l) => l.from !== l.to);
              return {
                ...j,
                concepts,
                crossLinks: withCrossLinks(
                  moved,
                  event.crossLink ? [event.crossLink] : [],
                ),
              };
            });
            return [];
          }
          // Anything else is from a later server, and says nothing this page needs.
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
          ...(kind === "tieTogether" && {
            unwritten: { how: "section", joined: details?.joined ?? [] },
          }),
          // Text that never finished is dropped, and a Concept left without any goes back to Unexplored.
          ...(c.status === "Loading" && { status: "Unexplored", sections: [] }),
          ...(adding && { sections: c.sections!.slice(0, section) }),
        }));
      } finally {
        listening.delete(id);
        outdateText(id);
        if (ref.current.concepts[id] && !lostTouch && !abort.signal.aborted)
          patch(id, () => ({ busy: null }));
      }
      return ledTo;
    },
    [abort, listening, outdate, outdateText, patch, update],
  );

  /**
   * Explores a Related Topic and returns the id of the Concept to show. If that name is already on the
   * map, the server turns the topic into a Cross-link to the existing Concept instead of a second copy. The existing one
   * is explored too if it has no text, as after an import without its text.
   */
  const explore = useCallback(
    (topicId: string): string => {
      const ownerOf = nameOwners(Object.values(ref.current.concepts));
      for (let id = topicId; ;) {
        const concept = ref.current.concepts[id];
        if (concept.status !== "Unexplored" || listening.has(id)) return id;
        const owner = ownerOf(concept.name);
        const leadsOn = !!owner && owner.id !== id;
        if (!leadsOn)
          patch(id, () => ({
            status: "Loading",
            ...NO_FAILURE,
          }));
        void run(id, "explore");
        if (!leadsOn) return id;
        // Its own name leads to itself or to an explored one, so this ends.
        id = owner.id;
      }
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
   * and stays as it is if writing fails. After a merge, `joined` is what it joined the Concept to, and the texts of the
   * two are made one.
   */
  const refresh = useCallback(
    async (id: string, joined?: string[]) => {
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
          joined,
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
        outdateText(id);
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
        if (joined) patch(id, () => ({ unwritten: { how: "afresh", joined } }));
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
    [abort, failed, listening, loadText, outdateText, patch],
  );

  /**
   * Takes in a merge the server has done: the map as it is now, and the text of the Concept that stayed. Returns the
   * journey as the server has it.
   */
  const takeMerge = useCallback(
    async ({ conceptId, removed }: ConceptMerge) => {
      outdate();
      for (const id of Object.keys(ref.current.concepts)) outdateText(id);
      unread.add(conceptId);
      update((j) => ({
        ...j,
        heirs: { ...j.heirs, [removed[0]]: conceptId },
      }));
      const view = await catchUp();
      await loadText(conceptId);
      return view;
    },
    [catchUp, loadText, outdate, outdateText, unread, update],
  );

  /** Has the AI write what a merge left to be written. If that fails, it can be asked for again. */
  const writeMerged = useCallback(
    async (id: string, { how, joined }: MergeWriting) => {
      const lacksText = () =>
        unread.has(id) || !ref.current.concepts[id]?.sections;
      if (lacksText()) await loadText(id);
      const concept: Concept | undefined = ref.current.concepts[id];
      // The text to add to couldn't be read, which the Concept says.
      if (lacksText()) patch(id, () => ({ unwritten: { how, joined } }));
      // Another reader, or an agent, was quicker.
      else if (concept.busy || concept.writing)
        patch(id, () => ({
          ...NO_FAILURE,
          error: "Something else is being written for it now.",
          unwritten: { how, joined },
        }));
      else if (how === "afresh") await refresh(id, joined);
      else await ask(id, "tieTogether", { joined });
    },
    [ask, loadText, patch, refresh, unread],
  );

  /** Says that what a merge left to be written wasn't, so that it can be asked for again, or that it is asked for now. */
  const noteUnwritten = useCallback(
    (id: string, unwritten: MergeWriting | null) =>
      patch(id, () => ({
        ...NO_FAILURE,
        ...(unwritten && {
          error: "Your agent couldn’t be asked.",
          unwritten,
        }),
      })),
    [patch],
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
      outdate();
      update((j) => without(j, deleted));
    },
    [outdate, update],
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
    const asked = ref.current;
    const look = ++looks.current.asked;
    const found = await fetchJourneyIfChanged(asked.id, known);
    if (!found || abort.signal.aborted || listening.size) return;
    if (look < looks.current.counts) return;
    looks.current.counts = look;
    etag.current = found.etag;
    // Only a change to the journey itself reads text again: a new tag alone may come from something else the view
    // shows, such as a lock.
    const changed = found.view.updatedAt !== updatedAt.current;
    updatedAt.current = found.view.updatedAt ?? null;
    const before = ref.current.concepts;
    update((j) => caughtUp(j, found.view, listening, asked));
    heardLive.current?.(found.view);
    // Text on screen may have gained a Section, or been revised: it is read again.
    if (changed) readAgain(before);
  }, [abort, listening, readAgain, update]);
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
    takeMerge,
    writeMerged,
    noteUnwritten,
    restore,
    versionsOf,
    markOpened,
    loadText,
    readAllAgain,
    drop,
    add,
    catchUp,
    followLive,
    outdate,
  };
}

export { standing };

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

/** A Concept and everything that grew from it, the Concept first. */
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
