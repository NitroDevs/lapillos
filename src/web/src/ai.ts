// The client side of /api. Asking about a Concept answers with one JSON event per line.

export type ExplorationStatus = 'Unexplored' | 'Loading' | 'Reading';
export type RequestKind = 'explore' | 'tellMeMore' | 'moreTopics' | 'question' | 'ownTopic' | 'highlight';

/** What some kinds of request need to say. */
export interface Details {
  /** What the reader asks, for 'question'. */
  question?: string;
  /** Which Section would be a topic of its own, for 'ownTopic', or holds the words of a 'highlight'. */
  section?: number;
  /** The words the reader selected, for 'highlight'. */
  highlight?: string;
  /** How many characters of the Section come before them, not counting spaces or citations. */
  start?: number;
}

/** The server takes no longer question than this. */
export const LONGEST_QUESTION = 300;

/** How a Concept came to be on the map. From a whole Section or a Highlight, the reader thought of it. */
export type ConceptOrigin = 'Start' | 'Suggested' | 'Section' | 'Highlight';

/** A Concept that something in a text leads to. */
export interface TopicView {
  id: string;
  name: string;
}

/** Words the reader selected in a Section, and the Concept they lead to. */
export interface HighlightView {
  words: string;
  start: number;
  topic: TopicView;
}

export interface ConceptView {
  id: string;
  name: string;
  why: string;
  parentId: string | null;
  origin: ConceptOrigin;
  /** Which side of the root this branch grows on. */
  side: -1 | 1;
  /** Stone colour, shared by everything on one main branch. 0 is the root. */
  tone: number;
  status: ExplorationStatus;
  summary: string;
  /** False until the user has opened it, for Concepts explored in the background. */
  opened: boolean;
  /** True until everything asked for has been written and saved, Related Topics included. */
  writing: boolean;
  /** When its first text was written, as ISO 8601. Null while it is Unexplored. */
  exploredAt: string | null;
  /** The reader who thought of it, when one was named. */
  reader?: string | null;
}

/** Joins two Concepts that are not parent and child. Reads as "from label to". */
export interface CrossLink {
  id: string;
  from: string;
  to: string;
  label: string;
}

/** Where a Passage comes from. */
export type Source = 'Wikipedia' | 'Zotero';

/** What a Source gave a Section. */
export type SourceUse = 'Off' | 'Cited' | 'NothingSuitable' | 'Unreachable' | 'TooSlow' | 'Limited';

/**
 * A numbered piece of a Wikipedia article, or of a reference in the reader's Zotero library, that a Section cites.
 * Links are built by the server, and only Wikipedia's Passages have them.
 */
export interface PassageView {
  number: number;
  /** Wikipedia, when the server leaves it out. */
  source?: Source;
  title: string;
  /** The article's section it comes from, null for the introduction. For Zotero, "Abstract" or "Full text". */
  heading: string | null;
  text: string;
  articleUrl: string | null;
  revisionUrl: string | null;
  licence: string | null;
  /** Who wrote a Zotero reference and when, such as "Smith and Jones, 2024". */
  reference?: string | null;
  /** The reference's citation key, such as smith2024concrete, as Better BibTeX and Zotero 8 give it. */
  citationKey?: string | null;
}

/** The main image of the Wikipedia article a Section draws on. Its addresses come from the server. */
export interface AssetView {
  article: string;
  url: string;
  width: number;
  height: number;
  author: string | null;
  licence: string;
  pageUrl: string;
}

/** One piece of a Concept's text, with the Passages it cites. */
export interface SectionView {
  text: string;
  /** Null while it is being written. ISO 8601. */
  writtenAt: string | null;
  /** Null while it is being written. */
  wikipedia: SourceUse | null;
  /** What the reader's Zotero library gave it. Null while it is being written. */
  zotero?: SourceUse | null;
  passages: PassageView[];
  /** The Concept it was made into, if it was. */
  topic?: TopicView | null;
  highlights?: HighlightView[];
  asset?: AssetView | null;
}

/** A saved Knowledge Journey, without its text. */
export interface JourneyView {
  id: string;
  rootId: string;
  lastReadId: string | null;
  /** Each Section is written from Wikipedia's passages. Chosen when the journey starts. */
  useWikipedia: boolean;
  /** Each Section is also written from the reader's Zotero library. Chosen when the journey starts. */
  useZotero?: boolean;
  concepts: ConceptView[];
  crossLinks: CrossLink[];
  /** Who is reading now, when they are named, to tell their own Concepts from another reader's. */
  reader?: string | null;
}

/** When each part of a journey came to the map, and where the reader went. Times are ISO 8601. */
export interface JourneyHistory {
  explored: { conceptId: string; at: string; /** The highlighted words that first led to it. */ words: string | null }[];
  visits: { conceptId: string; at: string }[];
  crossLinks: { id: string; at: string }[];
}

/** An explored Concept that matches a search. */
export interface SearchResult {
  journeyId: string;
  journeyName: string;
  conceptId: string;
  name: string;
  /** A piece of its text, with each matching word between \u0002 and \u0003. */
  excerpt: string;
  /** Names from the root of its journey down to its parent. Empty for a root. */
  route: string[];
  exploredAt: string;
}

/** The broad field a journey belongs to, judged by the AI from its starting Concept. */
export type Subject =
  | 'EarthAndSpace' | 'LivingThings' | 'PhysicsAndChemistry' | 'MathsAndComputing' | 'Technology' | 'MindAndBody'
  | 'History' | 'Society' | 'Arts' | 'IdeasAndBeliefs' | 'EverydayLife';

export type JourneySort = 'Latest' | 'Oldest' | 'Largest' | 'Name';

/** How long ago a journey last changed. */
export type JourneyAge = 'PastWeek' | 'PastMonth' | 'PastYear' | 'Older';

/** A journey as the Library shows it. */
export interface JourneySummary {
  id: string;
  name: string;
  /** Empty until its first Concept is written. */
  summary: string;
  subject: Subject | null;
  updatedAt: string;
  explored: number;
  /** A few of the other Concepts explored in it. */
  includes: string[];
}

export interface LibraryPage {
  /** How many there are in all, beyond this page. */
  total: number;
  /** How many each Subject has, whichever one was asked for. */
  subjects: { subject: Subject | null; count: number }[];
  journeys: JourneySummary[];
}

export interface LibraryFilter {
  subject: Subject | null;
  age: JourneyAge | null;
}

export type ConceptEvent =
  | { type: 'text'; chunk: string }
  | { type: 'asset'; asset: AssetView }
  | {
      type: 'textComplete';
      writtenAt: string;
      wikipedia: SourceUse;
      zotero?: SourceUse;
      passages: PassageView[];
      asset: AssetView | null;
    }
  | { type: 'connected'; summary: string; concepts: ConceptView[]; crossLinks: CrossLink[] }
  | { type: 'alreadyOnMap'; conceptId: string; crossLink: CrossLink | null };

type WireEvent =
  | ConceptEvent
  | { type: 'done' }
  | { type: 'error'; message: string; code?: string | null; provider?: string | null };

/** A failure whose message can be shown as it is. */
export class ConceptError extends Error {}

/** We stopped hearing about a Concept, but the server may still be writing and will save it. */
export class LostTouchError extends ConceptError {}

/** The provider writing is out of credit or quota: the reader can switch to another, or check it again. */
export class OutOfQuotaError extends ConceptError {
  /** The provider that ran out, when the server named it. */
  readonly provider: string | null;

  constructor(message: string, provider: string | null) {
    super(message);
    this.provider = provider;
  }
}

/** Where a provider stands, as the server last found it. */
export type ModelState = 'Checking' | 'Ready' | 'NotAccepted' | 'OutOfQuota' | 'Unavailable';

/** One provider with a key on the server. Keys never leave the server. */
export interface ModelView {
  provider: string;
  model: string;
  state: ModelState;
  /** What went wrong, written for the reader, when it isn't ready. */
  problem: string | null;
  checkedAt: string | null;
  /** It writes now, for everyone. */
  current: boolean;
}

export interface ModelsView {
  current: string;
  models: ModelView[];
}

export const sameName = (a: string, b: string) => a.trim().toLowerCase() === b.trim().toLowerCase();

type CallOptions = RequestInit & { json?: unknown };

/** Calls the server at /api/journeys{path}. */
const call = (path: string, init?: CallOptions) => request(`/api/journeys${path}`, init);

async function request(url: string, init?: CallOptions): Promise<Response> {
  const { json, ...rest } = init ?? {};
  let response: Response;
  try {
    response = await fetch(url, {
      ...rest,
      ...(json !== undefined && { headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(json) }),
    });
  } catch (error) {
    if (init?.signal?.aborted) throw error;
    throw new ConceptError("Couldn't reach the Lapillos server. Is it running?");
  }
  if (response.status === 409) throw new LostTouchError('This is already being written.');
  if (response.status === 404) throw new ConceptError("This journey couldn't be found.");
  if (response.status === 429) throw new ConceptError("That's as much writing as Lapillos allows for now. Try again in a few minutes.");
  if (!response.ok) throw new ConceptError(`The Lapillos server didn't answer properly (${response.status}). Is it running?`);
  return response;
}

export const startJourney = async (concept: string, useWikipedia = false, useZotero = false): Promise<JourneyView> =>
  (await call('', { method: 'POST', json: { concept, useWikipedia, useZotero } })).json();

/** The Sources this server can read, for the start page to offer. */
export interface AvailableSources {
  wikipedia: boolean;
  /** A Zotero library is set on the server. */
  zotero: boolean;
}

export const getSources = async (): Promise<AvailableSources> => (await request('/api/sources')).json();

/** The journeys that fit, a page at a time. */
export const findJourneys = async (
  asked: Partial<LibraryFilter> & { sort?: JourneySort; skip?: number; take?: number },
  signal?: AbortSignal,
): Promise<LibraryPage> => (await call(query(asked), { signal })).json();

export const fetchJourney = async (id: string): Promise<JourneyView> => (await call(`/${id}`)).json();

export const fetchHistory = async (id: string): Promise<JourneyHistory> => (await call(`/${id}/history`)).json();

/** Finds explored Concepts in the journeys that fit, best matches first. */
export const searchConcepts = async (text: string, filter: LibraryFilter, signal?: AbortSignal): Promise<SearchResult[]> =>
  (await request(`/api/search${query({ q: text, ...filter })}`, { signal })).json();

const query = (values: Record<string, string | number | null | undefined>) =>
  `?${new URLSearchParams(Object.entries(values).flatMap(([k, v]) => (v == null ? [] : [[k, String(v)]])))}`;

/** Where to download a journey with everything in it, as one JSON file. */
export const exportUrl = (id: string) => `/api/journeys/${encodeURIComponent(id)}/export`;

/** The largest journey file the server imports. */
const LARGEST_IMPORT = 20 * 1024 * 1024;

/** Makes a new journey from a file another reader exported. Says why the server refused it, if it did. */
export async function importJourney(file: File): Promise<JourneyView> {
  // The server would refuse it too, but the browser would only hear that the connection closed.
  if (file.size > LARGEST_IMPORT) throw new ConceptError('This file is larger than 20 MB, the most a journey can be.');
  let response: Response;
  try {
    response = await fetch('/api/journeys/import', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: file });
  } catch {
    throw new ConceptError("Couldn't reach the Lapillos server. Is it running?");
  }
  if (response.ok) return response.json();
  const refused: { message?: string } | null = await response.json().catch(() => null);
  throw new ConceptError(refused?.message ?? `The Lapillos server didn't answer properly (${response.status}). Is it running?`);
}

/** The providers that can write, and the one that writes now. */
export const getModels = async (): Promise<ModelsView> => (await request('/api/models')).json();

/**
 * Makes a provider the one that writes, for everyone. The server refuses one whose key hasn't been accepted or that is
 * out of credit, and answers with where each provider stands, so the reason can be shown.
 */
export async function switchModel(provider: string): Promise<{ switched: boolean; models: ModelsView }> {
  const response = await reach('/api/models/current', {
    method: 'PUT',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ provider }),
  });
  if (response.ok || response.status === 409) return { switched: response.ok, models: await response.json() };
  throw new ConceptError(
    response.status === 404 ? `${provider} isn't one of this server's providers.` : `Couldn't switch to ${provider} (${response.status}).`,
  );
}

/** Checks a provider's key again. For one out of credit, it also asks for a few words, which costs a fraction of a cent. */
export async function checkModel(provider: string): Promise<ModelsView> {
  const response = await reach(`/api/models/${encodeURIComponent(provider)}/test`, { method: 'POST' });
  if (response.ok) return response.json();
  if (response.status === 429) {
    throw new ConceptError(`${provider} was checked a moment ago. Try again in a few seconds.`);
  }
  throw new ConceptError(`Couldn't check ${provider} (${response.status}).`);
}

/** Fetches, saying only that the server couldn't be reached when it couldn't. Every answer is the caller's to read. */
async function reach(url: string, init: RequestInit): Promise<Response> {
  try {
    return await fetch(url, init);
  } catch {
    throw new ConceptError("Couldn't reach the Lapillos server. Is it running?");
  }
}

/** Deletes a journey with everything in it, for good. */
export const deleteJourney = async (id: string) => {
  await call(`/${id}`, { method: 'DELETE' });
};

export const fetchSections = async (journeyId: string, conceptId: string): Promise<SectionView[]> =>
  (await call(`/${journeyId}/concepts/${conceptId}/sections`)).json();

export const saveLastRead = async (journeyId: string, conceptId: string) => {
  await call(`/${journeyId}/last-read`, { method: 'PUT', json: { conceptId } });
};

/** Throws a ConceptError if generation fails, and a LostTouchError if the stream ends early. */
export async function* askAbout(
  journeyId: string,
  conceptId: string,
  kind: RequestKind,
  signal: AbortSignal,
  details?: Details,
): AsyncGenerator<ConceptEvent> {
  const response = await call(`/${journeyId}/concepts/${conceptId}/${kind}`, { method: 'POST', signal, json: details });
  const lines = readLines(response.body!);
  for (;;) {
    let line: IteratorResult<string>;
    try {
      line = await lines.next();
    } catch (error) {
      if (signal.aborted) throw error;
      break;
    }
    if (line.done) break;
    const event = JSON.parse(line.value) as WireEvent;
    if (event.type === 'done') return;
    if (event.type === 'error') {
      throw event.code === 'outOfQuota'
        ? new OutOfQuotaError(event.message, event.provider ?? null)
        : new ConceptError(event.message);
    }
    yield event;
  }
  throw new LostTouchError('The connection dropped before this was finished.');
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
