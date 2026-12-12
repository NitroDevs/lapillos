// The client side of POST /api/concepts/stream, which answers with one JSON event per line.

export interface RelatedTopic {
  name: string;
  why: string;
}

export type ConceptEvent =
  | { type: 'text'; chunk: string }
  | { type: 'textComplete' }
  | { type: 'summary'; text: string }
  | { type: 'relatedTopics'; topics: RelatedTopic[] }
  | { type: 'crossLinks'; links: { from: string; label: string; to: string }[] };

type WireEvent = ConceptEvent | { type: 'done' } | { type: 'error'; message: string };

export interface ConceptRequest {
  kind: 'explore' | 'tellMeMore' | 'moreTopics';
  concept: string;
  /** Names of the Concepts leading here, starting at the root. Excludes this one. */
  path: string[];
  /** Names of every other Concept already on the map. */
  onMap: string[];
  /** Related Topics this Concept already offers. */
  offered: string[];
  /** What has been written about this Concept so far. */
  text: string;
}

/** A failure whose message can be shown as it is. */
export class ConceptError extends Error {}

export const sameName = (a: string, b: string) => a.trim().toLowerCase() === b.trim().toLowerCase();

export const tidyName = (name: string) => {
  const clean = name.trim().replace(/\s+/g, ' ');
  return clean.charAt(0).toUpperCase() + clean.slice(1);
};

/** Throws a ConceptError if generation fails or the stream ends early. */
export async function* streamConcept(request: ConceptRequest, signal: AbortSignal): AsyncGenerator<ConceptEvent> {
  let response: Response;
  try {
    response = await fetch('/api/concepts/stream', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(request),
      signal,
    });
  } catch (error) {
    if (signal.aborted) throw error;
    throw new ConceptError("Couldn't reach the Lapillos server. Is it running?");
  }
  if (!response.ok || !response.body) {
    throw new ConceptError(`The Lapillos server didn't answer properly (${response.status}). Is it running?`);
  }
  for await (const line of readLines(response.body)) {
    const event = JSON.parse(line) as WireEvent;
    if (event.type === 'done') return;
    if (event.type === 'error') throw new ConceptError(event.message);
    yield event;
  }
  throw new ConceptError('The connection dropped before this was finished.');
}

export async function* readLines(body: ReadableStream<Uint8Array>): AsyncGenerator<string> {
  const reader = body.getReader();
  const decoder = new TextDecoder();
  let pending = '';
  try {
    for (;;) {
      const { done, value } = await reader.read();
      pending += decoder.decode(value, { stream: !done });
      const lines = pending.split('\n');
      pending = lines.pop()!;
      for (const line of lines) if (line.trim()) yield line;
      if (done) break;
    }
    if (pending.trim()) yield pending;
  } finally {
    reader.releaseLock();
  }
}
