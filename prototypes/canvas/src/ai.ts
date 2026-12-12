import { CANNED, CANNED_LINKS } from './canned';

// The one seam to the AI. A real backend would replace `fakeAi` with something that implements `ConceptAi`.

export type ConceptEvent =
  | { type: 'text'; chunk: string }
  | { type: 'summary'; text: string }
  | { type: 'relatedTopics'; topics: { name: string; why: string }[] }
  | { type: 'crossLinks'; links: { from: string; label: string; to: string }[] };

export interface ConceptRequest {
  kind: 'explore' | 'tellMeMore' | 'moreTopics';
  concept: string;
  /** Names of every other Concept already on the map. */
  onMap: string[];
  /** Related Topics this Concept already offers. */
  offered: string[];
  /** Which "Tell me more" this is, from 0. */
  round: number;
  signal: AbortSignal;
}

export interface ConceptAi {
  stream(request: ConceptRequest): AsyncIterable<ConceptEvent>;
}

export const sameName = (a: string, b: string) => a.trim().toLowerCase() === b.trim().toLowerCase();

const cannedName = (name: string) => Object.keys(CANNED).find((k) => sameName(k, name));

/** Uses the canned capitalisation when there is one. */
export const tidyName = (name: string) => {
  const clean = name.trim().replace(/\s+/g, ' ');
  return cannedName(clean) ?? clean.charAt(0).toUpperCase() + clean.slice(1);
};

const pause = (ms: number, signal: AbortSignal) =>
  new Promise<void>((resolve, reject) => {
    if (signal.aborted) return reject(signal.reason);
    const stop = () => {
      clearTimeout(timer);
      reject(signal.reason);
    };
    const timer = setTimeout(() => {
      signal.removeEventListener('abort', stop);
      resolve();
    }, ms);
    signal.addEventListener('abort', stop, { once: true });
  });

const between = (a: number, b: number) => a + Math.random() * (b - a);

async function* trickle(text: string, signal: AbortSignal): AsyncIterable<ConceptEvent> {
  const tokens = text.match(/\s*\S{1,7}/g) ?? [];
  for (let i = 0; i < tokens.length; ) {
    const n = 1 + Math.floor(Math.random() * 4);
    yield { type: 'text', chunk: tokens.slice(i, i + n).join('') };
    i += n;
    await pause(Math.random() < 0.03 ? between(120, 320) : between(20, 52), signal);
  }
}

const placeholderText = (name: string) => `**Placeholder text.** This prototype has no written content for *${name}*, so what follows only shows how a new Concept would look and feel.

In the finished app, an AI would explain the topic here in three or four short paragraphs, beginning with what it is and why it matters. The text would arrive a little at a time, as this is doing now.

A middle section would usually add some structure:

- one defining idea, in plain words
- a concrete example
- a detail that surprises people

It would finish by pointing outward, to the topics this one touches. The suggestions that appear next are placeholders as well. You can still follow them to see how the map grows.`;

const placeholderMore = `### Further detail (placeholder)

This is where another passage would be added. The prototype has nothing more written for this Concept, but each request still appends new text below what you have already read.`;

const PLACEHOLDER_ANGLES = [
  'History', 'Everyday examples', 'Limits', 'Open questions', 'Measurement', 'Misconceptions',
  'People', 'Origins', 'Alternatives', 'Costs', 'Future', 'Tools',
];

/** "Jazz" offers "Jazz: history" and so on; "Jazz: history" offers further angles on Jazz. */
const placeholderTopics = (name: string): [string, string][] => {
  const base = name.split(':')[0];
  const start = PLACEHOLDER_ANGLES.findIndex((a) => sameName(`${base}: ${a}`, name)) + 1;
  return PLACEHOLDER_ANGLES.map((_, i) => {
    const angle = PLACEHOLDER_ANGLES[(start * 4 + i) % PLACEHOLDER_ANGLES.length];
    return [`${base}: ${angle.toLowerCase()}`, 'Placeholder suggestion'];
  });
};

export const fakeAi: ConceptAi = {
  async *stream({ kind, concept, onMap, offered, round, signal }) {
    const key = cannedName(concept);
    const canned = key ? CANNED[key] : undefined;

    const topics = (count: number) =>
      [...(canned?.related ?? []), ...placeholderTopics(concept)]
        .filter(([name]) => ![concept, ...onMap, ...offered].some((taken) => sameName(taken, name)))
        .slice(0, count)
        .map(([name, why]) => ({ name, why }));

    await pause(between(700, 1300), signal);

    if (kind === 'moreTopics') {
      yield { type: 'relatedTopics', topics: topics(3) };
      return;
    }
    if (kind === 'tellMeMore') {
      yield* trickle(canned && round === 0 ? canned.more : placeholderMore, signal);
      return;
    }

    yield* trickle(canned?.text ?? placeholderText(concept), signal);
    yield { type: 'summary', text: canned?.summary ?? 'Placeholder. Nothing is written for this one yet.' };
    const isOnMap = (name: string) => onMap.some((n) => sameName(n, name));
    yield {
      type: 'crossLinks',
      links: CANNED_LINKS.filter(([a, , b]) => (a === key && isOnMap(b)) || (b === key && isOnMap(a))).map(
        ([from, label, to]) => ({ from, label, to }),
      ),
    };
    await pause(between(350, 700), signal);
    yield { type: 'relatedTopics', topics: topics(4) };
  },
};
