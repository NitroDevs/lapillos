import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { ConceptError, sameName, streamConcept, tidyName, type ConceptRequest } from './ai';

export type ExplorationStatus = 'Unexplored' | 'Loading' | 'Reading';

/** An Unexplored Concept is a Related Topic: it has a name and a reason, but no content. */
export interface Concept {
  id: string;
  name: string;
  why: string;
  parentId: string | null;
  /** Which side of the root this branch grows on. */
  side: -1 | 1;
  /** Stone colour, shared by everything on one main branch. 0 is the root. */
  tone: number;
  status: ExplorationStatus;
  /** The first section is the original text; each "Tell me more" adds one. */
  sections: string[];
  summary: string;
  busy: 'tellMeMore' | 'moreTopics' | null;
  /** False until the user has opened it, for Concepts explored in the background. */
  opened: boolean;
  /** Why the last request for this Concept failed. */
  error: string | null;
}

/** A Connection that is not part of the path taken. Reads as "from label to". */
export interface CrossLink {
  id: string;
  from: string;
  to: string;
  label: string;
}

export interface KnowledgeJourney {
  rootId: string;
  concepts: Record<string, Concept>;
  crossLinks: CrossLink[];
}

let nextId = 1;

function newConcept(name: string, why: string, parent: Concept | null, siblings: Concept[]): Concept {
  const isBranch = parent?.parentId === null;
  const onRight = siblings.filter((c) => c.side === 1).length;
  return {
    id: `c${nextId++}`,
    name,
    why,
    parentId: parent?.id ?? null,
    side: isBranch ? (onRight <= siblings.length - onRight ? 1 : -1) : (parent?.side ?? 1),
    tone: !parent ? 0 : isBranch ? (siblings.length % 5) + 1 : parent.tone,
    status: 'Unexplored',
    sections: [],
    summary: '',
    busy: null,
    opened: false,
    error: null,
  };
}

export const childrenOf = (journey: KnowledgeJourney, id: string) =>
  Object.values(journey.concepts).filter((c) => c.parentId === id);

/** Names from the root down to the parent. */
const pathTo = (journey: KnowledgeJourney, concept: Concept) => {
  const names: string[] = [];
  for (let id = concept.parentId; id; id = journey.concepts[id].parentId) names.unshift(journey.concepts[id].name);
  return names;
};

export function useJourney(startingConcept: string) {
  const abort = useMemo(() => new AbortController(), []);
  const ref = useRef<KnowledgeJourney>(null!);
  if (!ref.current) {
    const root = newConcept(tidyName(startingConcept), '', null, []);
    ref.current = { rootId: root.id, concepts: { [root.id]: root }, crossLinks: [] };
  }
  const [journey, setJourney] = useState(ref.current);

  const update = useCallback((change: (j: KnowledgeJourney) => KnowledgeJourney) => {
    ref.current = change(ref.current);
    setJourney(ref.current);
  }, []);

  const patch = useCallback(
    (id: string, change: (c: Concept) => Partial<Concept>) =>
      update((j) => ({ ...j, concepts: { ...j.concepts, [id]: { ...j.concepts[id], ...change(j.concepts[id]) } } })),
    [update],
  );

  const addCrossLink = useCallback(
    (from: string, label: string, to: string) =>
      update((j) => {
        const joined = j.crossLinks.some((l) => (l.from === from && l.to === to) || (l.from === to && l.to === from));
        const onPath = j.concepts[from].parentId === to || j.concepts[to].parentId === from;
        if (joined || onPath || from === to) return j;
        return { ...j, crossLinks: [...j.crossLinks, { id: `${from}-${to}`, from, to, label }] };
      }),
    [update],
  );

  const run = useCallback(
    async (id: string, kind: ConceptRequest['kind']) => {
      const concept = ref.current.concepts[id];
      const others = Object.values(ref.current.concepts).filter((c) => c.id !== id && c.status !== 'Unexplored');
      const section = kind === 'tellMeMore' ? concept.sections.length : 0;
      const findOnMap = (name: string) =>
        Object.values(ref.current.concepts).find((c) => c.status !== 'Unexplored' && sameName(c.name, name));
      try {
        const request = {
          kind,
          concept: concept.name,
          path: pathTo(ref.current, concept),
          onMap: others.map((c) => c.name),
          offered: childrenOf(ref.current, id).map((c) => c.name),
          text: concept.sections.join('\n\n'),
        };
        const events = streamConcept(request, abort.signal);
        for await (const event of events) {
          if (event.type === 'text') {
            patch(id, (c) => {
              const sections = [...c.sections];
              sections[section] = (sections[section] ?? '') + event.chunk;
              return { sections };
            });
          } else if (event.type === 'textComplete') {
            // The text can be read while its Related Topics are still being worked out.
            if (kind === 'explore') patch(id, () => ({ status: 'Reading', busy: 'moreTopics' }));
          } else if (event.type === 'summary') {
            patch(id, (c) => ({ summary: c.summary || event.text }));
          } else if (event.type === 'crossLinks') {
            for (const link of event.links) {
              const [from, to] = [findOnMap(link.from), findOnMap(link.to)];
              if (from && to) addCrossLink(from.id, link.label, to.id);
            }
          } else {
            update((j) => {
              const concepts = { ...j.concepts };
              for (const topic of event.topics) {
                const siblings = Object.values(concepts).filter((c) => c.parentId === id);
                const added = newConcept(topic.name, topic.why, concepts[id], siblings);
                concepts[added.id] = added;
              }
              return { ...j, concepts };
            });
          }
        }
      } catch (error) {
        if (abort.signal.aborted) return;
        console.error(error);
        patch(id, (c) => ({
          error: error instanceof ConceptError ? error.message : 'Something went wrong.',
          // Text that never finished is dropped, and a Concept left without any goes back to Unexplored.
          ...(c.status === 'Loading' && { status: 'Unexplored', sections: [] }),
          ...(kind === 'tellMeMore' && { sections: c.sections.slice(0, section) }),
        }));
      }
      patch(id, () => ({ busy: null }));
    },
    [abort, addCrossLink, patch, update],
  );

  /**
   * Explores a Related Topic and returns the id of the Concept to show. If that name is already on the
   * map, the topic becomes a Connection to the existing Concept instead of a second copy.
   */
  const explore = useCallback(
    (id: string): string => {
      const concept = ref.current.concepts[id];
      if (concept.status !== 'Unexplored') return id;
      const existing = Object.values(ref.current.concepts).find(
        (c) => c.status !== 'Unexplored' && sameName(c.name, concept.name),
      );
      if (existing && concept.parentId) {
        update((j) => {
          const { [id]: _merged, ...concepts } = j.concepts;
          return { ...j, concepts };
        });
        addCrossLink(concept.parentId, 'also leads to', existing.id);
        return existing.id;
      }
      patch(id, () => ({ status: 'Loading', error: null }));
      void run(id, 'explore');
      return id;
    },
    [addCrossLink, patch, run, update],
  );

  const ask = useCallback(
    (id: string, kind: 'tellMeMore' | 'moreTopics') => {
      const concept = ref.current.concepts[id];
      if (concept.status !== 'Reading' || concept.busy) return;
      patch(id, () => ({ busy: kind, error: null }));
      void run(id, kind);
    },
    [patch, run],
  );

  const markOpened = useCallback((id: string) => patch(id, () => ({ opened: true })), [patch]);

  useEffect(() => {
    explore(ref.current.rootId);
    markOpened(ref.current.rootId);
    return () => abort.abort();
  }, [abort, explore, markOpened]);

  return { journey, explore, ask, markOpened };
}
