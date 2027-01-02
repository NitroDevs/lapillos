// The client side of /api. Asking about a Concept answers with one JSON event per line.
import {
  askingForDailyCap,
  dailyCapMessage,
  isDailyCap,
  noteDailyCap,
  resetAfter,
  type DailyCapCode,
} from "./dailyCap.ts";
import type {
  CostView,
  JourneyCostsView,
  MyCostsView,
  SpendingView,
} from "./spending";

export type ExplorationStatus = "Unexplored" | "Loading" | "Reading";
export type RequestKind =
  | "explore"
  | "tellMeMore"
  | "moreTopics"
  | "question"
  | "ownTopic"
  | "highlight"
  | "tieTogether";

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
  /** The journey’s PDFs to answer a 'question' from, by their Asset ids: three at most. */
  documents?: string[];
  /** The Concepts that merging joined it to, for 'tieTogether'. */
  joined?: string[];
}

/** The server takes no longer question than this. */
export const LONGEST_QUESTION = 300;

/** How a Concept came to be on the map. From a whole Section or a Highlight, the reader thought of it. */
export type ConceptOrigin =
  | "Start"
  | "Suggested"
  | "Section"
  | "Highlight"
  | "Chat"
  /** A Loose topic a reader named, once a Bridge joined it to the map. */
  | "Loose"
  /** A stone the model put on a Bridge. */
  | "Bridge"
  /** A topic an agent, such as Claude Code, added over MCP. */
  | "Agent";

/** The agent that wrote a Section, by its token's name, and whose agent it is. */
export interface AgentWriter {
  name: string;
  readerId: string | null;
  reader: string | null;
}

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

export interface HopEvidence {
  sourceId: string | null;
  title: string | null;
  quote: string | null;
  ownSource: boolean;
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
  /** The Person who made it: the owner for the root, null for the AI's topics and in an imported journey. */
  readerId?: string | null;
  /** Other names it is known by, such as a synonym or an older name, which search finds it by too. */
  otherNames?: string[] | null;
  /** The names of Concepts merged into it: a topic by one of them leads to it. */
  mergedNames?: string[] | null;
  /** The Bridge it is on: a stone the model put there, or the Loose topic at its end. */
  bridgeId?: string | null;
  /** How the stone before it on its Bridge leads to it, as "from label to". */
  hopLabel?: string | null;
  wikipediaLinked?: boolean | null;
  hopEvidence?: HopEvidence | null;
  /** The Loose topic it was, at the end of a Bridge. */
  looseTopicId?: string | null;
  /** Web pages readers added to it, which whatever is written here draws on. Never on a public link. */
  pages?: LinkedPage[] | null;
}

/** A web page a reader added to a Concept. */
export interface LinkedPage {
  id: number;
  url: string;
  title: string;
  reader?: string | null;
  addedAt: string;
}

/** Joins two Concepts that are not parent and child. Reads as "from label to". */
export interface CrossLink {
  id: string;
  from: string;
  to: string;
  label: string;
}

/** Where a Passage comes from. */
/** The name the server gives a Passage's Source for this web app: Wikipedia, Zotero, or another Source's own. */
export type Source = "Wikipedia" | "Zotero" | (string & {});

/** What a Source gave a Section. */
export type SourceUse =
  "Off" | "Cited" | "NothingSuitable" | "Unreachable" | "TooSlow" | "Limited";

/**
 * A numbered piece of a Wikipedia article, or of a reference in the reader's Zotero library, that a Section cites.
 * Links are built by the server, and only Wikipedia's Passages have them.
 */
export interface PassageView {
  number: number;
  /** Wikipedia, when the server leaves it out. */
  source?: Source;
  /** The id of the Source it comes from, as GET /api/sources lists it. Missing from older journeys. */
  sourceId?: string;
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
  /** It came without its text, in a file of an earlier release that left it out. */
  textKeptBack?: boolean;
  /** Who it is by, or where: a Zotero reference's authors, a trusted website, or an MCP server's name. */
  byline?: string | null;
  /** How to draw it: text to read, code, or a Record of `Label: value` lines, as a Plex item is. Prose when missing. */
  presentation?: "Prose" | "Code" | "Record" | (string & {});
  /** For one from a PDF kept with the journey, its Asset, which may be deleted since. Missing where its text is kept back. */
  assetId?: string;
  /** The page of that PDF it is on, from 1. */
  page?: number;
  /** Its text is an agent's own words for what the item says, not an excerpt. */
  paraphrased?: boolean;
}

/** How an Asset is shown: a picture, sound or film to play, or a document to open in a tab of its own. */
export type AssetKind = "Image" | "Audio" | "Video" | "Document";

/** The main image of the Wikipedia article a Section draws on, or a recording, film or PDF from it. Its addresses come from the server. */
export interface AssetView {
  article: string;
  url: string;
  /** 0 where there is none, as for sound. */
  width: number;
  height: number;
  author: string | null;
  licence: string;
  /** The file's page, with who made it and its licence. */
  pageUrl: string;
  /** Image when the server leaves it out. */
  kind?: AssetKind;
  /** Such as audio/ogg, video/webm or application/pdf, where its Source named one. */
  mediaType?: string | null;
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
  /** What each Source the journey uses gave it, every Source included. Null while it is being written. */
  sources?: { sourceId: string; use: SourceUse }[] | null;
  passages: PassageView[];
  /** The Concept it was made into, if it was. */
  topic?: TopicView | null;
  highlights?: HighlightView[];
  asset?: AssetView | null;
  /** Up to three sounds, films and documents that go with the first text. Null when there are none. */
  media?: AssetView[] | null;
  /** The model that wrote it, as its provider names it. Missing while it is being written. */
  model?: string | null;
  /** The provider that wrote it, where that was recorded. */
  provider?: string | null;
  /** Its own id. Missing from older journeys and while it is being written. */
  id?: number;
  /** The agent that wrote it, for one an agent added. */
  agent?: AgentWriter | null;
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
  /** The ids of the Sources it is written from, as GET /api/sources lists them. Empty for the model alone. */
  sources?: string[] | null;
  concepts: ConceptView[];
  crossLinks: CrossLink[];
  /** Who is reading now, when they are named, to tell their own Concepts from another reader's. */
  reader?: string | null;
  /** The Person reading now. */
  readerId?: string | null;
  /** Whose journey it is. */
  owner?: Owner;
  /** What the Person reading may do with it. */
  access?: JourneyAccess;
  sharing?: Sharing;
  /** The owner's public link, while it is on. Null for anyone else. */
  publicLink?: PublicLink | null;
  /** It has a public link, so what is added to it can be read by anyone. Told to everyone who may read the journey. */
  public?: boolean;
  /** It is on the Public list, where anyone who visits can read it. Told to everyone who may read the journey. */
  listed?: boolean;
  /** Set when the journey is shown through a public link: its Sections come from the public routes. */
  publicToken?: string;
  /** When its owner archived it, for the owner alone. Null while it isn't archived. */
  archivedAt?: string | null;
  /** What its owner wants it to help them understand, in one line. Null for an organic journey. */
  goal?: string | null;
  /** Who locked it for editing, while the lock holds. Null when nobody has. */
  lock?: JourneyLock | null;
  /** Journeys started from a Chat here, and the one this was started from, as far as the reader may read them. */
  journeys?: JourneyLinkView[] | null;
  /** The tray: Loose topics not on the map yet, oldest first. Empty to those who can only read. */
  looseTopics?: LooseTopicView[] | null;
  /** Every Bridge on the map. */
  bridges?: BridgeView[] | null;
  /** When anything about it last changed, by whoever changed it. ISO 8601. */
  updatedAt?: string;
}

/** A lock on a journey: until it is let go or runs out, only its holder may change the journey. */
export interface JourneyLock {
  by: Owner;
  /** When it was locked. ISO 8601. */
  since: string;
  /** When it runs out by itself, unless its holder changes something or locks it again first. ISO 8601. */
  until: string;
}

export interface PublicPreview {
  name: string;
  goal: string | null;
  topics: number;
  events: number;
  eras: number;
  works: {
    sourceId: string;
    title: string;
    byline: string | null;
    /** From a Source of the owner's own, such as a Zotero library. */
    personal: boolean;
    quotes: number;
    topics: number;
    characters: number;
    /** How many of its quotes the journey doesn’t have the words of. */
    withoutWords: number;
    unattributed: boolean;
  }[];
  files: JourneyAsset[];
  pictures: AssetView[];
  agents: { name: string; sections: number; dates: number }[];
}

export const fetchPublicPreview = async (id: string): Promise<PublicPreview> =>
  (
    await answer(`/api/journeys/${encodeURIComponent(id)}/public/preview`)
  ).json();

/** A journey's public link: an address anyone can read it at, with no sign-in. */
export interface PublicLink {
  /** The whole address, or, with no sign-in, the path to put after the app's own. */
  link: string;
  since: string;
  /** When it was put on the Public list. Null while it isn't on it. */
  listedAt?: string | null;
}

/** A journey as the Public list shows it to anyone. */
export interface ListedJourney {
  /** Its address on the list, which ends when it is taken off. It isn't the public link its owner has. */
  link: string;
  name: string;
  /** Empty until its first Concept is written. */
  summary: string;
  subject: Subject | null;
  goal: string | null;
  startedAt: string;
  updatedAt: string;
  /** What its public map shows: its Concepts, the lines from a parent to its child, and the lines across. */
  topics: number;
  connections: number;
  crossLinks: number;
}

/** A journey as anyone with its public link sees it. */
export interface PublicJourneyView {
  name: string;
  rootId: string;
  subject: Subject | null;
  sources: string[];
  updatedAt: string;
  concepts: ConceptView[];
  crossLinks: CrossLink[];
  goal?: string | null;
}

/** A journey's owner. A Person with no name yet has "". */
export interface Owner {
  id: string;
  name: string;
}

/** Everything as its owner, read and ask for more where it is shared to edit, or only read. */
export type JourneyAccess = "owner" | "edit" | "read";

/** Who else may see a journey: nobody, every Person to read, or every Person to edit. It only ever widens. */
export type Sharing = "private" | "read" | "edit";

/** The Person's own journeys, or other People's shared with everyone. */
export type Whose = "mine" | "shared";

/** What a journey's owner is called, for others. */
export const ownerName = (owner: Owner | undefined) =>
  owner?.name.trim() || "Someone";

/** When each part of a journey came to the map, and where the reader went. Times are ISO 8601. */
export interface JourneyHistory {
  explored: {
    conceptId: string;
    at: string;
    /** The highlighted words that first led to it. */ words: string | null;
  }[];
  visits: { conceptId: string; at: string }[];
  crossLinks: { id: string; at: string }[];
  /** When each stone of a Bridge came to the map, explored or not. */
  bridged?: { conceptId: string; bridgeId: string; at: string }[];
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
  whose?: Whose;
  owner?: Owner | null;
  /** The reader's own journey, archived. */
  archived?: boolean;
  /** The Concept's other name that matched, when it was found by one. */
  alsoCalled?: string | null;
}

/** The broad field a journey belongs to, judged by the AI from its starting Concept. */
export type Subject =
  | "EarthAndSpace"
  | "LivingThings"
  | "PhysicsAndChemistry"
  | "MathsAndComputing"
  | "Technology"
  | "MindAndBody"
  | "History"
  | "Society"
  | "Arts"
  | "IdeasAndBeliefs"
  | "EverydayLife";

export type JourneySort = "Latest" | "Oldest" | "Largest" | "Name";

/** How long ago a journey last changed. */
export type JourneyAge = "PastWeek" | "PastMonth" | "PastYear" | "Older";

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
  owner?: Owner | null;
  access?: JourneyAccess;
  sharing?: Sharing;
  /** It is on the Public list. */
  listed?: boolean;
  /** When the reader archived it, in their own library only. */
  archivedAt?: string | null;
  goal?: string | null;
  /** The journey it was started from, and those started from it, where the reader may read them. */
  startedFrom?: { id: string; name: string } | null;
  ledTo?: { id: string; name: string }[] | null;
}

export interface LibraryPage {
  /** How many there are in all, beyond this page. */
  total: number;
  /** How many each Subject has, whichever one was asked for. */
  subjects: { subject: Subject | null; count: number }[];
  journeys: JourneySummary[];
  /** How many of the reader's own journeys are archived, whatever Subject or age is picked. */
  archived?: number;
}

export interface LibraryFilter {
  subject: Subject | null;
  age: JourneyAge | null;
  /** The Person's own journeys unless asked for those shared with them. Search looks in both. */
  whose?: Whose;
  /** The archived journeys, in place of the rest. */
  archived?: boolean;
}

export type ConceptEvent =
  | { type: "text"; chunk: string }
  | { type: "asset"; asset: AssetView }
  | {
      type: "textComplete";
      writtenAt: string;
      wikipedia: SourceUse;
      zotero?: SourceUse;
      passages: PassageView[];
      asset: AssetView | null;
      media?: AssetView[] | null;
      model?: string | null;
      provider?: string | null;
      sources?: SectionView["sources"];
    }
  | {
      type: "connected";
      summary: string;
      concepts: ConceptView[];
      crossLinks: CrossLink[];
    }
  | {
      type: "alreadyOnMap";
      conceptId: string;
      crossLink: CrossLink | null;
      /** The topic is still on the map: it is on a Bridge, or something grew from it. */
      stays?: boolean;
    };

/** What the server says while it writes a Concept afresh. Nothing is saved until 'refreshed'. */
export type RefreshEvent =
  | { type: "rewriting"; section: number }
  | { type: "text"; chunk: string }
  | { type: "asset"; asset: AssetView }
  | { type: "rewritten"; section: number }
  | {
      type: "refreshed";
      version: number;
      writtenAt: string;
      /** The Concept's new summary, or null when it is as it was. */
      summary: string | null;
    };

/** Who wrote some of a Version's Sections. */
export interface WriterView {
  model: string;
  provider: string | null;
}

/** One whole text a Concept has had: the one it has now, or one from before it was written afresh. */
export interface VersionView {
  version: number;
  current: boolean;
  sections: number;
  /** When its first Section was written. ISO 8601. */
  writtenAt: string;
  writers: WriterView[];
}

/** One message in a Person's own Chat at a Concept. */
export interface ChatEntryView {
  id: string;
  speaker: "reader" | "model";
  text: string;
  /** ISO 8601. */
  at: string;
  /** The model that wrote a reply. */
  model?: string | null;
  /** What a reply written from the journey's Sources cites, by the numbers in its text. Null without Sources. */
  passages?: PassageView[] | null;
  /** The web pages a reader's message gave, whether or not they could be read. */
  pages?: string[] | null;
  /** The topics on the map that a reply about the whole journey names, by its own words for each. */
  topics?: { words: string; id: string }[] | null;
  /** The topics a reply about the whole journey suggests adding to the map. */
  suggested?: SuggestedTopic[] | null;
  /** How many of the journey's topics such a reply was written without, or with their text cut short. */
  leftOut?: number;
}

/** A topic a reply suggests adding to the map, unexplored, under the explored Concept it fits best. */
export interface SuggestedTopic {
  name: string;
  why: string;
  under: { id: string; name: string };
  /** The Concept the map has by that name already, if it has one. */
  onMap: string | null;
}

/** A Person's own Chat at a Concept, or about the whole journey, which nobody else sees. */
export interface ChatView {
  /** Whether replies read the journey's Sources first, and cite them. */
  drawOnSources: boolean;
  /** Oldest first. */
  messages: ChatEntryView[];
  /** Whether a reply is being written now, which isn't among the messages until it is whole. */
  replying: boolean;
}

/** What the browser hears while a reply in a Chat is being written. */
export type ChatEvent =
  | { type: "text"; chunk: string }
  | { type: "replied"; said: ChatEntryView; reply: ChatEntryView };

/** The most a reader may say in one message of a Chat. */
export const LONGEST_CHAT_MESSAGE = 2000;

/** The most words a reader may select in a reply in their Chat to make a topic of. */
export const LONGEST_CHAT_WORDS = 1000;

/** A topic made from words in a Chat, and the explored Concept it went under. */
export interface ChatTopicView {
  /** New and Unexplored, or a Concept the map had by that name. */
  topic: ConceptView;
  under: { id: string; name: string };
  /** From the Chat about the whole journey, false when the map had it already. */
  isNew?: boolean | null;
}

/**
 * A link between this journey and another started from a Chat in one of them. `started`: a journey was started from
 * `concept` here. `startedFrom`: this journey was, and `concept` is its Start.
 */
export interface JourneyLinkView {
  way: "started" | "startedFrom";
  /** The Concept in this journey the link is at. */
  concept: string;
  /** The other journey. */
  journey: string;
  /** The Concept to open there: its Start, or the Concept this journey was started from. */
  journeyConcept: string;
  /** That Concept's name. */
  name: string;
  /** The other journey's name. */
  journeyName: string;
  at: string;
}

/** A journey started from words in a Chat's reply. `started` is false when those words had started one before. */
export interface ChatJourneyView {
  link: JourneyLinkView;
  started: boolean;
}

type WireEvent =
  | ConceptEvent
  | RefreshEvent
  | ChatEvent
  | BridgeEvent
  | { type: "done" }
  | {
      type: "error";
      message: string;
      code?: string | null;
      provider?: string | null;
      /** When writing starts again, once a Daily cap was reached. */
      resetsAt?: string | null;
    };

/** A failure whose message can be shown as it is. */
export class ConceptError extends Error {}

/** We stopped hearing about a Concept, but the server may still be writing and will save it. */
export class LostTouchError extends ConceptError {}

/** The reader's sign-in has run out, or was ended: loading the page again asks them to sign in. */
export class SignInExpiredError extends ConceptError {}

/** Where the server's database stands. 'held' when the server can't use it, and waits to be told what to do. */
export interface DatabaseStatus {
  state: "ready" | "held";
  file: string;
  /** The version in the file: 0 when made before databases had one, null when it isn't a database. */
  version: number | null;
  /** The version this build reads. */
  supportedVersion: number;
  problem:
    | "unstamped"
    | "older"
    | "newer"
    | "unreadable"
    | "upgradeFailed"
    | "otherMigrations"
    | null;
  /** When an upgrade of it failed: the version the failed step starts from, the first line of why, and when. Missing
   * from servers that don't say. */
  upgradeFailure?: { step: number; reason: string; at: string } | null;
  /** Why it can't be used, for the reader. */
  message: string | null;
  size: number | null;
  modifiedAt: string | null;
  /** How the restore the server started again for went, if that is why it started. */
  restored?: { id: string; done: boolean } | null;
  /** What was done since the server started, if anything. */
  replaced: {
    action: "deleted" | "renamed";
    renamedTo: string | null;
    at: string;
    atStartup: boolean;
  } | null;
  /** With sign-in on, the choices need the code the server printed in its log. Missing from servers that don't say. */
  codeRequired?: boolean;
}

const lockedOut = new EventTarget();
/** Heard when a request is refused because someone else has locked the journey, which may have happened just now. */
export function onLockedOut(listener: () => void): () => void {
  lockedOut.addEventListener("locked", listener);
  return () => lockedOut.removeEventListener("locked", listener);
}

/** Locks the journey for the reader, or renews their own lock. Throws with the server's words if someone else holds it. */
export const lockJourney = async (journeyId: string): Promise<JourneyLock> =>
  (await call(`/${journeyId}/lock`, { method: "PUT" })).json();

/** Lets go of the journey's lock: the reader's own, or anyone's for its owner. */
export const unlockJourney = async (journeyId: string) => {
  await call(`/${journeyId}/lock`, { method: "DELETE" });
};

const databaseHeld = new EventTarget();
/** Heard when a request finds the server holding its database, as when another tab started a newer build. */
export function onDatabaseHeld(
  listener: (status: DatabaseStatus) => void,
): () => void {
  const heard = (e: Event) =>
    listener((e as CustomEvent<DatabaseStatus>).detail);
  databaseHeld.addEventListener("held", heard);
  return () => databaseHeld.removeEventListener("held", heard);
}

export const fetchDatabase = async (
  signal?: AbortSignal,
): Promise<DatabaseStatus> =>
  (await request("/api/database", { signal })).json();

/** The held database as it is, zipped, to keep before it is replaced. With sign-in on, it needs the server's code. */
export const databaseCopyUrl = (code?: string) =>
  `/api/database/copy${code?.trim() ? `?code=${encodeURIComponent(code.trim())}` : ""}`;

/**
 * Replaces the held database with a new, empty one: renaming keeps it beside the new one, deleting doesn't. The server
 * asks for its file name, to be sure, and with sign-in on for the code it printed in its log.
 */
export const replaceDatabase = async (
  how: "rename" | "delete",
  file: string,
  code?: string,
): Promise<DatabaseStatus> =>
  (
    await answer(`/api/database/${how}`, {
      method: "POST",
      json: { confirm: file, code: code?.trim() || undefined },
    })
  ).json();

/** The server refused, with a code saying why, as `{ code, message }`. */
export class RefusedError extends ConceptError {
  readonly code: string;
  /** The Concept a refusal points at, such as the one already on the map by that name. */
  readonly conceptId: string | null;

  constructor(message: string, code: string, conceptId: string | null = null) {
    super(message);
    this.code = code;
    this.conceptId = conceptId;
  }
}

/** A request whose refusals are shown as the server words them, with their code. */
async function answer(url: string, init: CallOptions = {}): Promise<Response> {
  const { json, ...rest } = init;
  const response = await send(url, {
    ...rest,
    ...(json !== undefined && {
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(json),
    }),
  });
  if (!response.ok) {
    if (response.status === 423) lockedOut.dispatchEvent(new Event("locked"));
    const refused: {
      code?: string;
      message?: string;
      conceptId?: string;
    } | null = await response.json().catch(() => null);
    const message =
      refused?.message ??
      `The Lapillos server didn't answer properly (${response.status}).`;
    throw refused?.code
      ? new RefusedError(message, refused.code, refused.conceptId ?? null)
      : new ConceptError(message);
  }
  return response;
}

// ---- Sign-in: see docs/sign-in-and-sharing.md

export type SignInMode = "none" | "access" | "links";
export type Role = "admin" | "reader";

/** Someone who can use the app. */
export interface Person {
  id: string;
  name: string;
  email: string | null;
  emailConfirmed: boolean;
  role: Role;
}

export interface SignInStatus {
  mode: SignInMode;
  /** Whether the server can email sign-in links. */
  emailLinks: boolean;
  /** Who is signed in, or null. */
  person: Person | null;
  /** In Access mode, the address Access let in, even when it isn't a Person's. */
  accessEmail: string | null;
  /** Whether a Person can add passkeys and sign in with them here. */
  passkeys?: boolean;
}

/** A passkey a Person signs in with. */
export interface PasskeyView {
  id: string;
  name: string;
  createdAt: string;
  lastUsedAt: string | null;
  /** Synced, such as through a password manager or the phone maker's cloud, so it is on more than one device. */
  backedUp: boolean;
}

/** One run of the browser's passkey prompt, as the server starts it: options for the browser, and the ceremony to quote back. */
export interface PasskeyOptions {
  ceremony: string;
  options: unknown;
}

export const passkeyOptionsToAdd = async (): Promise<PasskeyOptions> =>
  (await answer("/api/me/passkeys/options", { method: "POST" })).json();

export const savePasskey = async (
  ceremony: string,
  credential: unknown,
): Promise<PasskeyView> =>
  (
    await answer("/api/me/passkeys", {
      method: "POST",
      json: { ceremony, credential },
    })
  ).json();

export const passkeyOptionsToSignIn = async (): Promise<PasskeyOptions> =>
  (await answer("/api/sign-in/passkey/options", { method: "POST" })).json();

export const signInWithPasskeyCredential = async (
  ceremony: string,
  credential: unknown,
): Promise<Person> =>
  (
    await answer("/api/sign-in/passkey", {
      method: "POST",
      json: { ceremony, credential },
    })
  ).json();

export const fetchPasskeys = async (): Promise<PasskeyView[]> =>
  (await answer("/api/me/passkeys")).json();

export const renamePasskey = async (
  id: string,
  name: string,
): Promise<PasskeyView> =>
  (
    await answer(`/api/me/passkeys/${encodeURIComponent(id)}`, {
      method: "PUT",
      json: { name },
    })
  ).json();

export const removePasskey = async (id: string) => {
  await answer(`/api/me/passkeys/${encodeURIComponent(id)}`, {
    method: "DELETE",
  });
};

/** Whether agents can use this server's MCP server, and whether they may write. */
export interface McpStatus {
  enabled: boolean;
  write: boolean;
  /** Agents may search the Sources the app holds, such as Zotero, Plex and folders on the server. */
  sources?: boolean;
  /** Explore can be left to the reader's own agent. */
  asks?: boolean;
}

/** Something the reader asked their own agent for in the app, and where it is. */
export interface AskView {
  id: string;
  kind: RequestKind | "refresh" | "dates" | "bridge" | "writeBridge";
  question: string | null;
  /** The words the topic is made of, for 'highlight'. */
  highlight: string | null;
  /** What a Section or Highlight became, once the agent named it. */
  topicId: string | null;
  /** The Bridge to build, for 'bridge', or to write, for 'writeBridge'. */
  bridge: {
    /** The Loose topic it ends on, or null between two Concepts. */
    looseTopicId: string | null;
    reach: BridgeReach;
    why: string | null;
    /** The Bridge that goes once the new one is saved. */
    replacing: string | null;
    /** The one the agent built, once it has, or the one to write. */
    bridgeId: string | null;
  } | null;
  journeyId: string;
  /**
   * The one that was pressed first, then those a merge joined it to. For 'dates' those to date, none for all. For
   * 'bridge' where it starts, if the reader chose, and the Concept it ends on, if it does. For 'writeBridge' the topics
   * that had no text, in order.
   */
  conceptIds: string[];
  state:
    | "waiting"
    | "taken"
    | "done"
    | "declined"
    | "failed"
    | "cancelled"
    | "expired";
  /** The name of the token of the agent that took it. */
  by: string | null;
  /** How it is going, or went, in the agent's words. */
  note: string | null;
  /** How far the agent is, when it says. */
  progress: { done: number; of: number } | null;
}

export const askDates = async (journeyId: string): Promise<AskView> =>
  (
    await answer(`/api/journeys/${encodeURIComponent(journeyId)}/askDates`, {
      method: "POST",
      json: { conceptIds: [] },
    })
  ).json();

/** Leaves a Bridge to the reader's own agent: to a Loose topic, or between two explored Concepts. */
export const askBridge = async (
  journeyId: string,
  wish: {
    looseTopic?: string;
    from?: string;
    to?: string;
    reach: BridgeReach;
    why?: string;
    replacing?: string;
  },
): Promise<AskView> =>
  (
    await answer(`/api/journeys/${encodeURIComponent(journeyId)}/askBridge`, {
      method: "POST",
      json: wish,
    })
  ).json();

/** Leaves the text of a Bridge's topics that have none to the reader's own agent. */
export const askToWriteBridge = async (
  journeyId: string,
  bridgeId: string,
): Promise<AskView> =>
  (
    await answer(
      `/api/journeys/${encodeURIComponent(journeyId)}/bridges/${encodeURIComponent(bridgeId)}/askWrite`,
      { method: "POST" },
    )
  ).json();

/** Leaves a topic or a follow-up to the reader's own agent. */
export const askAgent = async (
  journeyId: string,
  conceptId: string,
  kind: Exclude<
    AskView["kind"],
    "dates" | "bridge" | "writeBridge"
  > = "explore",
  details?: Details,
): Promise<AskView> =>
  (
    await answer(
      `/api/journeys/${encodeURIComponent(journeyId)}/concepts/${encodeURIComponent(conceptId)}/askAgent`,
      { method: "POST", json: { kind, ...details } },
    )
  ).json();

/** The reader's asks, open or ended in the last hour, and whether an agent of theirs is listening. */
export const fetchAsks = async (): Promise<{
  listening: boolean;
  asks: AskView[];
}> => (await answer("/api/me/asks")).json();

export const cancelAsk = async (askId: string) => {
  await answer(`/api/me/asks/${encodeURIComponent(askId)}`, {
    method: "DELETE",
  });
};

/** Whether agent tokens can be made here, from the signed-in Person's own view. Off when the server doesn't say. */
export const fetchMcpStatus = async (): Promise<McpStatus> => {
  const me = (await (await answer("/api/me")).json()) as {
    mcp?: McpStatus | null;
  };
  return me.mcp ?? { enabled: false, write: false };
};

/** A token an agent, such as Claude Code, signs in with as its Person. The token itself is shown only once. */
export interface AgentTokenView {
  id: string;
  /** Marks what the agent writes, such as "Claude Code". */
  name: string;
  access: "read" | "write";
  /** The agent may search its Person's own Sources, such as Zotero, as they may use them here. */
  ownSources: boolean;
  createdAt: string;
  expiresAt: string;
  lastUsedAt: string | null;
}

export const fetchAgentTokens = async (): Promise<AgentTokenView[]> =>
  (await answer("/api/me/agent-tokens")).json();

/** Makes a token, answered with the token itself, to show this once. */
export const makeAgentToken = async (asked: {
  name: string;
  access: "read" | "write";
  days: number;
  ownSources: boolean;
}): Promise<AgentTokenView & { token: string }> =>
  (
    await answer("/api/me/agent-tokens", {
      method: "POST",
      json: { ...asked, name: asked.name.trim() },
    })
  ).json();

export const revokeAgentToken = async (id: string) => {
  await answer(`/api/me/agent-tokens/${encodeURIComponent(id)}`, {
    method: "DELETE",
  });
};

/** Revokes all of someone's agent tokens. Answers how many went. */
export const revokePersonAgentTokens = async (id: string): Promise<number> =>
  (
    (await (
      await answer(`/api/admin/people/${encodeURIComponent(id)}/agent-tokens`, {
        method: "DELETE",
      })
    ).json()) as { deleted: number }
  ).deleted;

/** Removes all of someone's passkeys. Answers how many went. */
export const removePersonPasskeys = async (id: string): Promise<number> =>
  (
    (await (
      await answer(`/api/admin/people/${encodeURIComponent(id)}/passkeys`, {
        method: "DELETE",
      })
    ).json()) as { deleted: number }
  ).deleted;

/** A browser someone is signed in on. */
export interface SessionView {
  id: string;
  device: string;
  createdAt: string;
  lastSeenAt: string;
  /** This browser. */
  current: boolean;
}

/** What an invite or the setup link is, before it is used. */
export interface InviteLook {
  /** The setup link, which makes the first admin. */
  setup: boolean;
  role: Role;
  invitedBy: string | null;
  note: string | null;
  expiresAt: string | null;
  email: string | null;
}

export const fetchSignIn = async (): Promise<SignInStatus> =>
  (await answer("/api/sign-in")).json();

export const lookAtInvite = async (token: string): Promise<InviteLook> =>
  (
    await answer("/api/invites/look", { method: "POST", json: { token } })
  ).json();

/** Uses the invite: makes the Person and, with the app's own sign-in, signs this browser in as them. */
export const acceptInvite = async (
  token: string,
  name: string,
  email?: string,
): Promise<Person> =>
  (
    await answer("/api/invites/accept", {
      method: "POST",
      json: { token, name, email: email?.trim() || undefined },
    })
  ).json();

export const signOut = async () => {
  await answer("/api/sign-out", { method: "POST" });
};

export const rename = async (name: string): Promise<Person> =>
  (await answer("/api/me", { method: "PUT", json: { name } })).json();

const extractionPreference = "/api/me/automatic-diagram-extraction";

export async function automaticDiagramExtraction(
  enabled?: boolean,
): Promise<boolean> {
  const response = await answer(
    extractionPreference,
    enabled === undefined ? {} : { method: "PUT", json: { enabled } },
  );
  const preference = await response.json();
  if (typeof preference?.enabled !== "boolean")
    throw new ConceptError("Couldn’t read your diagram preference.");
  return preference.enabled;
}

export const fetchSessions = async (): Promise<SessionView[]> =>
  (await answer("/api/me/sessions")).json();

export const endSession = async (id: string) => {
  await answer(`/api/me/sessions/${encodeURIComponent(id)}`, {
    method: "DELETE",
  });
};

export const endOtherSessions = async () => {
  await answer("/api/me/sessions/end-others", { method: "POST" });
};

/** Uses a sign-in link an admin copied: signs this browser in as its Person. */
export const signInWithLink = async (token: string): Promise<Person> =>
  (
    await answer("/api/sign-in/link", { method: "POST", json: { token } })
  ).json();

/**
 * Asks for a sign-in link by email. The server answers the same whether or not the address is a Person's, and sends
 * the email afterwards.
 */
export const askForSignInLink = async (email: string) => {
  await answer("/api/sign-in/email", {
    method: "POST",
    json: { email: email.trim() },
  });
};

// ---- Admins' invites and People

export type InviteState = "open" | "used" | "expired" | "revoked";

/** A Person named on something, such as who made an invite. */
export interface PersonName {
  id: string;
  name: string;
}

export interface Invite {
  id: string;
  role: Role;
  /** The admin's own label for it, such as "Mum". */
  note: string | null;
  email: string | null;
  state: InviteState;
  createdBy: PersonName | null;
  createdAt: string;
  expiresAt: string;
  usedBy: PersonName | null;
  usedAt: string | null;
}

/** An invite just made, or given a new link, with the link shown this once. */
/** Why an invite that was to be emailed wasn't: no mail server, the day's emails used up, or the mail server refused. */
export type EmailNotSent = "noEmail" | "tooManyEmails" | "sendFailed";

export interface MadeInvite {
  invite: Invite;
  link: string;
  /** Whether the server emailed it. */
  sent: boolean;
  /** When it was to be emailed and wasn't, why not. The link can still be copied. */
  notSent?: EmailNotSent | null;
}

/** A Person as admins see them. */
export interface PersonListed extends Person {
  createdAt: string;
  /** When one of their sessions was last used, with the app's own sign-in. */
  lastSeenAt: string | null;
  sessions: number;
  journeys: number;
  /** How many of their journeys are private. */
  privateJourneys?: number;
  /** How many passkeys they sign in with. */
  passkeys?: number;
  /** How many agent tokens they have, while agents can use the MCP server here. */
  agentTokens?: number;
  removed: boolean;
  removedAt: string | null;
  /** What their requests have cost since the 1st of this month, in UTC. */
  costThisMonth: CostView;
}

export const fetchInvites = async (): Promise<Invite[]> =>
  (await answer("/api/admin/invites")).json();

export const makeInvite = async (invite: {
  role: Role;
  days?: number;
  note?: string;
  email?: string;
  /** Emails the link to `email` too. */
  send?: boolean;
}): Promise<MadeInvite> =>
  (
    await answer("/api/admin/invites", {
      method: "POST",
      json: {
        ...invite,
        note: invite.note?.trim() || undefined,
        email: invite.email?.trim() || undefined,
      },
    })
  ).json();

/** A new link for an open invite, emailed to its address with `send`. The old one stops working. */
export const newInviteLink = async (
  id: string,
  send = false,
): Promise<MadeInvite> =>
  (
    await answer(`/api/admin/invites/${encodeURIComponent(id)}/link`, {
      method: "POST",
      json: { send },
    })
  ).json();

export const revokeInvite = async (id: string) => {
  await answer(`/api/admin/invites/${encodeURIComponent(id)}`, {
    method: "DELETE",
  });
};

export type FeatureAvailability = "disabled" | "adminsOnly" | "everyone";
export interface RuntimeSettings {
  bridgeChecks: FeatureAvailability;
  changedAt: string | null;
  changedBy: string | null;
}

export const fetchSettings = async (): Promise<RuntimeSettings> =>
  (await answer("/api/admin/settings")).json();

export const saveSettings = async (
  bridgeChecks: FeatureAvailability,
): Promise<RuntimeSettings> =>
  (
    await answer("/api/admin/settings", {
      method: "PUT",
      json: { bridgeChecks },
    })
  ).json();

export const fetchPeople = async (): Promise<PersonListed[]> =>
  (await answer("/api/admin/people")).json();

export const changePerson = async (
  id: string,
  change: { role?: Role; name?: string; email?: string },
): Promise<Person> =>
  (
    await answer(`/api/admin/people/${encodeURIComponent(id)}`, {
      method: "PUT",
      json: change,
    })
  ).json();

/** A one-time sign-in link for someone, to send them. */
export const copySignInLink = async (
  id: string,
): Promise<{ link: string; expiresAt: string }> =>
  (
    await answer(`/api/admin/people/${encodeURIComponent(id)}/sign-in-link`, {
      method: "POST",
    })
  ).json();

/** Ends all of someone's sessions. */
export const signPersonOut = async (id: string) => {
  await answer(`/api/admin/people/${encodeURIComponent(id)}/sign-out`, {
    method: "POST",
  });
};

/** Deletes a removed Person's private journeys. Their shared ones stay. Answers how many went. */
export const deletePrivateJourneys = async (id: string): Promise<number> =>
  (
    (await (
      await answer(`/api/admin/people/${encodeURIComponent(id)}/journeys`, {
        method: "DELETE",
      })
    ).json()) as { deleted: number }
  ).deleted;

export const removePerson = async (id: string) => {
  await answer(`/api/admin/people/${encodeURIComponent(id)}`, {
    method: "DELETE",
  });
};

/** Keeps that a Daily cap was reached, for the app to show, and says so in the reader's own time. */
function capReached(code: DailyCapCode, resetsAt: Date) {
  const reached = { code, resetsAt };
  noteDailyCap(reached);
  return new DailyCapError(dailyCapMessage(reached));
}

const signInExpired = new EventTarget();

/** Calls back once a request finds the sign-in has run out. Returns a function that stops it. */
export function onSignInExpired(listener: () => void): () => void {
  signInExpired.addEventListener("expired", listener);
  return () => signInExpired.removeEventListener("expired", listener);
}

/**
 * Every request to the server goes through here. Behind Cloudflare Access, a sign-in that has run out is answered with
 * 401, from the server or from Cloudflare, but Cloudflare answers so only when the request says it comes from a script,
 * and otherwise redirects it to its login page, which a script can't follow. 403 and 503 from Access say why, as JSON.
 */
async function send(url: string, init: RequestInit = {}): Promise<Response> {
  const headers = new Headers(init.headers);
  headers.set("X-Requested-With", "XMLHttpRequest");
  let response: Response;
  try {
    response = await fetch(url, { ...init, headers });
  } catch (error) {
    if (init.signal?.aborted) throw error;
    throw new ConceptError(
      "Couldn't reach the Lapillos server. Is it running?",
    );
  }
  if (response.status === 401) {
    signInExpired.dispatchEvent(new Event("expired"));
    throw new SignInExpiredError(
      "Your sign-in has run out. Load the page again to sign in.",
    );
  }
  if (response.status === 409 && !url.startsWith("/api/database")) {
    const held: { code?: string; database?: DatabaseStatus } | null =
      await response
        .clone()
        .json()
        .catch(() => null);
    if (held?.code === "databaseVersionUnsupported" && held.database) {
      databaseHeld.dispatchEvent(
        new CustomEvent("held", { detail: held.database }),
      );
      throw new ConceptError(
        held.database.message ?? "Lapillos can't use its database.",
      );
    }
  }
  if (response.status === 403 || response.status === 503) {
    const refused: { code?: string; message?: string } | null = await response
      .clone()
      .json()
      .catch(() => null);
    if (refused?.code && refused.message)
      throw new RefusedError(refused.message, refused.code);
  }
  if (response.status === 429) {
    const refused: { code?: string } | null = await response
      .clone()
      .json()
      .catch(() => null);
    if (isDailyCap(refused?.code))
      throw capReached(
        refused.code,
        resetAfter(response.headers.get("Retry-After")),
      );
  }
  return response;
}

/** The provider writing is out of credit or quota: the reader can switch to another, or check it again. */
export class OutOfQuotaError extends ConceptError {
  /** The provider that ran out, when the server named it. */
  readonly provider: string | null;

  constructor(message: string, provider: string | null) {
    super(message);
    this.provider = provider;
  }
}

/** Nothing was written, as a Daily cap was reached. */
export class DailyCapError extends ConceptError {}

/** Where a provider stands, as the server last found it. */
export type ModelState =
  "Checking" | "Ready" | "NotAccepted" | "OutOfQuota" | "Unavailable";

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

const keyOf = (name: string) => name.trim().toLowerCase();

export const sameName = (a: string, b: string) => keyOf(a) === keyOf(b);

/**
 * Finds the Concept a name leads to, as the server does: the explored one that has it, or else the one that others were
 * merged into, by its own name or theirs. That one may be Unexplored, after an import without its text.
 */
export function nameOwners<T extends ConceptView>(concepts: T[]) {
  const owners = new Map<string, T>();
  const claim = (name: string, concept: T) => {
    const key = keyOf(name);
    if (!owners.has(key)) owners.set(key, concept);
  };
  for (const c of concepts) if (c.status !== "Unexplored") claim(c.name, c);
  for (const c of concepts)
    if (c.mergedNames?.length)
      for (const name of [c.name, ...c.mergedNames]) claim(name, c);
  return (name: string) => owners.get(keyOf(name));
}

type CallOptions = RequestInit & { json?: unknown };

/** Calls the server at /api/journeys{path}. */
const call = (path: string, init?: CallOptions) =>
  request(`/api/journeys${path}`, init);

/** What the AI has cost the whole app, and each Person's share. Admins only. */
export const fetchSpending = async (): Promise<SpendingView> =>
  (await request("/api/admin/costs")).json();

/** A backup of the whole database and its journeys' files, and the name the server gave it. */
export interface DatabaseBackup {
  file: Blob;
  name: string;
}

/**
 * Downloads a backup of the whole database: every Person and journey, private ones too. Admins only. The server makes a
 * copy, checks it, and sends it with the images and PDFs, as the server puts it back when left as restore.tar. Fetched, rather than
 * followed as a link, so that a backup that can't be made says why here.
 */
export async function downloadDatabaseBackup(
  signal?: AbortSignal,
): Promise<DatabaseBackup> {
  const response = await send("/api/admin/database/backup", {
    cache: "no-store",
    signal,
  });
  if (!response.ok) {
    const said: { message?: unknown } | null = await response
      .json()
      .catch(() => null);
    throw new ConceptError(
      typeof said?.message === "string"
        ? said.message
        : `Lapillos couldn't make a backup (${response.status}). Try again, and if it fails again, look at the server's log.`,
    );
  }
  const disposition = response.headers.get("Content-Disposition") ?? "";
  const encoded = /filename\*=UTF-8''([^;]+)/i.exec(disposition)?.[1];
  const plain = /filename="?([^";]+)"?/i.exec(disposition)?.[1];
  let file: Blob;
  try {
    file = await response.blob();
  } catch (error) {
    if (signal?.aborted) throw error;
    throw new ConceptError(
      "The backup stopped arriving before it was whole, so nothing was downloaded. Try again.",
    );
  }
  return {
    file,
    name: encoded
      ? decodeURIComponent(encoded)
      : (plain ?? "lapillos-backup.tar"),
  };
}

/** What is in a backup that is ready to be put back, for the admin to confirm. */
export interface RestorePreview {
  id: string;
  /** The data version it was made with. */
  version: number;
  journeys: number;
  people: number;
  /** When a journey in it last changed. Null when it has none. */
  lastChanged: string | null;
  /** How many images and PDFs its journeys have, and how many of those are neither in it nor on the server. */
  files: number;
  filesMissing: number;
  /** Whether the reader is an admin in it too. */
  staysAdmin: boolean;
  /** Whether everyone else has to sign in again. */
  signsOut: boolean;
}

/** A database a restore replaced, kept beside the one in use. */
export interface ReplacedDatabase {
  name: string;
  at: string;
  size: number;
}

const restorePath = "/api/admin/database/restore";

export const fetchReplacedDatabases = async (): Promise<ReplacedDatabase[]> =>
  (await request(restorePath)).json();

/** Sends a backup to be checked. Nothing changes until it is confirmed with `restoreBackup`. */
export const checkBackup = async (
  file: File,
  signal: AbortSignal,
): Promise<RestorePreview> => {
  const response = await send(restorePath, {
    method: "POST",
    headers: { "Content-Type": "application/octet-stream" },
    body: file,
    signal,
  });
  // Lapillos takes a file of any size, so this is a proxy in front of it, such as Cloudflare's.
  if (response.status === 413)
    throw new ConceptError(
      "That backup is larger than the proxy in front of Lapillos lets through, so it can't be sent from here. The backups guide says how to put it back on the server.",
    );
  return (await answered(response)).json();
};

export const checkReplacedDatabase = async (
  name: string,
  signal: AbortSignal,
): Promise<RestorePreview> =>
  (
    await request(`${restorePath}/replaced`, {
      method: "POST",
      json: { name },
      signal,
    })
  ).json();

/** Puts back the backup checked last. The server starts again to do it, and `fetchDatabase` then says how it went. */
export const restoreBackup = async (
  id: string,
  signal: AbortSignal,
): Promise<void> => {
  const response = await send(`${restorePath}/${id}`, {
    method: "POST",
    signal,
  });
  // Refused for certain, so nothing changes: 403 when the reader is no longer an admin.
  if (response.status === 422 || response.status === 403) {
    const said = await response.json().catch(() => null);
    if (said?.code) throw new RefusedError(said.message, said.code);
  }
  await answered(response);
};

/** Drops a backup that was checked and isn't wanted after all. */
export const discardBackup = async (id: string): Promise<void> => {
  await request(`${restorePath}/${id}`, { method: "DELETE" });
};

/** What the signed-in Person's own requests have cost. */
export const fetchMyCosts = async (): Promise<MyCostsView> => {
  const note = askingForDailyCap();
  const costs: MyCostsView = await (await request("/api/me/costs")).json();
  const cap = costs.dailyCap;
  note(
    cap?.reached
      ? { code: cap.reached, resetsAt: new Date(cap.resetsAt) }
      : null,
  );
  return costs;
};

/** What one journey has cost so far. */
export const fetchJourneyCosts = async (
  journeyId: string,
): Promise<JourneyCostsView> => (await call(`/${journeyId}/costs`)).json();

async function request(url: string, init?: CallOptions): Promise<Response> {
  const { json, ...rest } = init ?? {};
  const response = await send(url, {
    ...rest,
    ...(json !== undefined && {
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(json),
    }),
  });
  return answered(response);
}

/** The answer when it is a good one, or else why it isn't, for the reader. */
async function answered(response: Response): Promise<Response> {
  // An answer from a PDF that can’t be given, or a topic from one that is the owner’s to make, is in the server’s words.
  if ([400, 404, 409, 422].includes(response.status)) {
    const said: { code?: string; message?: string } | null = await response
      .clone()
      .json()
      .catch(() => null);
    if (said?.code?.startsWith("document") && said.message)
      throw new RefusedError(said.message, said.code);
  }
  if (response.status === 409)
    throw new LostTouchError("This is already being written.");
  if (response.status === 404)
    throw new ConceptError("This journey couldn't be found.");
  // Over the reader's own writing limit or everyone's, which the server's message says.
  if (response.status === 429)
    throw new ConceptError(await limitReached(response));
  // A Picture the AI couldn't name, or the AI failing at it, is said in the server's words.
  // So is a journey someone else has locked, or one that can only be read.
  if (response.status === 423) lockedOut.dispatchEvent(new Event("locked"));
  if ([403, 422, 423, 502].includes(response.status)) {
    const said = await response.json().catch(() => null);
    if (typeof said?.message === "string") throw new ConceptError(said.message);
  }
  if (!response.ok)
    throw new ConceptError(
      `The Lapillos server didn't answer properly (${response.status}). Is it running?`,
    );
  return response;
}

/** Says which writing limit was reached, in the server's words, when it gave them. */
async function limitReached(response: Response): Promise<string> {
  const said: { message?: unknown } | null = await response
    .json()
    .catch(() => null);
  return typeof said?.message === "string"
    ? said.message
    : "That's as much writing as Lapillos allows for now. Try again in a few minutes.";
}

/** A Picture to start a journey from, in base64. */
export interface PictureUpload {
  mediaType: string;
  data: string;
}

/** Limits left out are for the model to recommend. */
export interface PlanSetup {
  concept: string;
  goal: string;
  approach: string;
  grouping?: string;
  maxConcepts?: number;
  maxDepth?: number;
  maxWidth?: number;
  maxCrossLinks?: number;
  picture?: PictureUpload;
  /** Coverage agreed already, to group another way. */
  inventory?: string[];
  /** What the plan must cover at least. */
  mustInclude?: string[];
  /** Draft names to challenge, never required items. */
  review?: string[];
}

/** What a plan needs, beside its limits. */
export interface PlanCheck {
  depth: number;
  width: number;
  crossLinks: number;
  missing: string[];
  conflicts: string[];
}

export interface JourneyPlan {
  request: PlanSetup;
  price: { input: number; output: number } | null;
  map: {
    approach: string;
    grouping: string;
    reason: string;
    detail: string;
    crossLinks: number;
    inventory: string[];
    concepts: { name: string; parent: string; why: string }[];
    notes: string[];
    /** The established list the inventory follows. Empty for none. */
    reference: string;
    referenceCount: number | null;
    limits: { reason: string } | null;
    alternatives: { grouping: string; tradeOff: string }[];
    /** Whether dated events are a good part of the subject, so that a Timeline is worth suggesting. */
    hasHistory: boolean;
  };
  preview: PlanCheck;
  planningCost: number | null;
}

export const planJourney = async (
  json: PlanSetup,
  signal: AbortSignal,
): Promise<JourneyPlan> =>
  (await answer("/api/journeys/plan", { method: "POST", json, signal })).json();

/** Checks a plan the reader changed. The AI isn't asked. */
export const checkPlan = async (
  request: PlanSetup,
  map: JourneyPlan["map"],
): Promise<PlanCheck> =>
  (
    await answer("/api/journeys/plan/check", {
      method: "POST",
      json: { request, map, sources: [] },
    })
  ).json();

export const createPlannedJourney = async (
  { request, map }: JourneyPlan,
  sources: string[],
  fromPicture: boolean,
  detailed: boolean,
  stopAt: number | null,
  dates: boolean,
): Promise<JourneyView> =>
  (
    await answer("/api/journeys/planned", {
      method: "POST",
      json: { request, map, sources, fromPicture, detailed, stopAt, dates },
    })
  ).json();

export interface PlanProposal {
  name: string;
  parent: string;
  why: string;
  other: string;
  label: string;
}

/** How far finding a planned journey's dates has come. */
export interface PlanDates {
  /** Whether they are wanted. Turned off, what was read is remembered. */
  on: boolean;
  /** How many Concepts were looked through, of those on the map. */
  tried: number;
  total: number;
  /** The next step has something to read, without trying again what failed. */
  more: boolean;
  /** Nothing is left, what failed included. */
  finished: boolean;
  failed: { id: string; name: string; problem: string }[];
  /** Why Eras couldn't be looked for. */
  erasProblem: string | null;
  /** How many Concepts were read and have none. */
  withoutDates: number;
  /** How many the journey has, whoever gave them. */
  events: number;
  eras: number;
}

/** How far writing a plan has come. The server works it out from the map as it is. */
export interface PlanProgress {
  name: string;
  concepts: {
    id: string | null;
    name: string;
    state: "Pending" | "Writing" | "Failed" | "Written" | "Gone";
    problem: string | null;
    /** Sources that didn't answer when it was written. */
    without: { sourceId: string; use: SourceUse }[];
  }[];
  /** Agreed coverage with no finished Section. */
  missing: string[];
  /** Steps of a sequence the map doesn't show. */
  gaps: { from: string; to: string }[];
  proposals: PlanProposal[];
  crossLinks: number;
  maxCrossLinks: number;
  /** Whether relationships across the whole map were looked for. */
  linked: boolean;
  finished: boolean;
  detailed: boolean;
  stopAt: number | null;
  spent: number | null;
  /** Why writing stopped at the last step, if it did. */
  stopped: string | null;
  /** A step is being done by an earlier request. */
  busy: boolean;
  /** Null when dates were never wanted. */
  dates: PlanDates | null;
}

/** Plans of the reader's with something left to do, the latest first. */
export const fetchUnfinishedPlans = async (): Promise<
  {
    id: string;
    name: string;
    written: number;
    total: number;
    /** The journey is written, and only dates are left. */
    onlyDates: boolean;
    /** Find dates was pressed and isn't done. The journey may have no plan. */
    findDates: boolean;
  }[]
> => (await answer("/api/journeys/plans")).json();

/** What Find dates would read with the in-app model, and how far a press of it has come (docs/adr/0049). */
export interface DatesView {
  /** As if it were pressed now, which tries again what failed. */
  toRead: {
    concepts: number;
    /** How many of those were read or dated before. Only their new text is read. */
    withNewText: number;
    calls: number;
    characters: number;
    /** One more call may look at the Eras at the end. */
    eras: boolean;
    /** Eras by an agent or a file, which stay unless the reader says otherwise. 0 when nothing calls for a look at them. */
    erasToAsk: number;
  };
  /** How many the whole map has. */
  concepts: number;
  /** For a million tokens. Null when the model has no price set. */
  price: { input: number; output: number } | null;
  /** A press isn't done. */
  underway: boolean;
  progress: { done: number; of: number } | null;
  /** The press underway revises the Eras of an agent or a file too. */
  revisesEras: boolean;
  more: boolean;
  busy: boolean;
  failed: { id: string; name: string; problem: string }[];
  erasProblem: string | null;
  events: number;
  eras: number;
  /** An agent, of anyone's, was asked for the dates, so the in-app model waits. */
  agentAsked: boolean;
  /** A plan is still being written. */
  writing: boolean;
  /** Why it paused at the last step, if it did. */
  stopped: string | null;
}

const datesPath = (id: string) =>
  `/api/journeys/${encodeURIComponent(id)}/dates`;

/** Spends nothing. */
export const fetchDates = async (id: string): Promise<DatesView> =>
  (await answer(datesPath(id))).json();

/** Presses Find dates, or goes on with a press. No model is called yet. Without `reviseEras`, a press keeps the choice it had. */
export const pressDates = async (
  id: string,
  reviseEras?: boolean,
): Promise<DatesView> =>
  (
    await answer(datesPath(id), { method: "POST", json: { reviseEras } })
  ).json();

/** Has the in-app model read a few topics, or look at the Eras. */
export const findNextDates = async (id: string): Promise<DatesView> =>
  (await answer(`${datesPath(id)}/next`, { method: "POST" })).json();

/** Gives up a press. What was found stays. */
export async function giveUpDates(id: string): Promise<void> {
  await answer(datesPath(id), { method: "DELETE" });
}

const planPath = (id: string) => `/api/journeys/${id}/plan`;

export const fetchPlan = async (id: string): Promise<PlanProgress> =>
  (await answer(planPath(id))).json();

/** What a step tries again first: what couldn't be written or joined, or what couldn't be read for dates. */
export type PlanRetry = "writing" | "dates";

/** Does the plan's next step: a Concept, the relationships once all are written, or then the dates, if wanted. */
export const writeNext = async (
  id: string,
  retry: PlanRetry | null,
): Promise<PlanProgress> =>
  (
    await answer(`${planPath(id)}/next`, {
      method: "POST",
      json: { retry: retry === "writing", retryDates: retry === "dates" },
    })
  ).json();

/** Without `dates`, whether they are wanted stays as it was. */
export const changePlan = async (
  id: string,
  detailed: boolean,
  stopAt: number | null,
  dates?: boolean,
): Promise<PlanProgress> =>
  (
    await answer(planPath(id), {
      method: "PUT",
      json: { detailed, stopAt, dates },
    })
  ).json();

export const answerProposal = async (
  id: string,
  name: string,
  accept: boolean,
): Promise<PlanProgress> =>
  (
    await answer(`${planPath(id)}/proposals`, {
      method: "POST",
      json: { name, accept },
    })
  ).json();

/** Forgets the plan and keeps the map. */
export async function dropPlan(id: string): Promise<void> {
  await answer(planPath(id), { method: "DELETE" });
}

/**
 * Starts a journey written from the Sources named, by their ids, in the order the server lists them. With a Picture,
 * the AI names the starting Concept from it, and the concept given is the reader's question about it, if any.
 */
/** With a goal, the AI keeps it in mind as the journey grows. A refusal, such as a goal it won't take, is in the server's words. */
/** With an anchor, the journey starts from that item of a Source, and the concept may be left empty: it is the item's. */
export const startJourney = async (
  concept: string,
  sources: string[] = [],
  picture?: PictureUpload,
  goal?: string,
  anchor?: ItemAnchor,
): Promise<JourneyView> =>
  (
    await answer("/api/journeys", {
      method: "POST",
      json: {
        concept: anchor && !concept ? undefined : concept,
        sources,
        picture,
        goal: goal?.trim() || undefined,
        anchor,
      },
    })
  ).json();

/** An item of an explorable Source that a journey starts from, and its first Concept is tied to. */
export interface ItemAnchor {
  sourceId: string;
  itemKey: string;
}

/** Something in an explorable Source: a repository, a folder, a Plex library, a film or an album. */
export interface SourceItem {
  /** Opaque: passed back as it is. */
  key: string;
  name: string;
  /** Such as library, film, tv show, artist or album; repository, folder or file. */
  kind: string;
  /** Such as "1974, Crime, Drama" or "NuGet 4.8.0". */
  detail: string | null;
  hasChildren: boolean;
  /** Where it opens in its own app, built by the server. */
  link: string | null;
}

/** An explorable Source's top items, or the items under one. */
export const getSourceItems = async (
  sourceId: string,
  parent?: string,
): Promise<SourceItem[]> =>
  (
    await answer(
      `/api/sources/${encodeURIComponent(sourceId)}/items${parent ? `?parent=${encodeURIComponent(parent)}` : ""}`,
    )
  ).json();

export const searchSourceItems = async (
  sourceId: string,
  query: string,
): Promise<SourceItem[]> =>
  (
    await answer(
      `/api/sources/${encodeURIComponent(sourceId)}/search?${new URLSearchParams({ q: query })}`,
    )
  ).json();

/** How the Plex libraries were read, for those who may use Plex. */
export interface PlexLibraries {
  status: "Waiting" | "Reading" | "Ready" | "Failed";
  readAt: string | null;
  problem: string | null;
  libraries: {
    key: string;
    name: string;
    kind: "films" | "shows" | "music";
    items: number;
    capped: boolean;
  }[];
}

export const getPlexLibraries = async (): Promise<PlexLibraries> =>
  (await answer("/api/sources/plex/libraries")).json();

/** Asks the server to read the Plex libraries again now. Admins only. A refusal is in the server's words. */
export const readPlexAgain = async (): Promise<void> => {
  await answer("/api/sources/plex/update", { method: "POST" });
};

/** The longest goal the server takes. */
export const LONGEST_GOAL = 300;

/** One Source this server can read, from its manifest. */
export interface SourceManifest {
  id: string;
  name: string;
  /** What it holds on this server, such as the sites or MCP servers it reads. Missing for most. */
  includes?: string[] | null;
  /** How long a Section waits for it, in seconds. */
  waitSeconds?: number;
  /** Complements, and Explorable or Searchable when a journey can start from one of its items. */
  roles?: string[];
}

/** The Sources this server can read, for the start page to offer. */
export interface AvailableSources {
  wikipedia: boolean;
  /** A Zotero library is set on the server. */
  zotero: boolean;
  /** Every Source the server can read, in the order their passages are numbered. */
  sources: SourceManifest[];
  /** The reader's default Sources, in order, or null when they have never chosen. */
  defaults?: string[] | null;
}

export const getSources = async (): Promise<AvailableSources> =>
  (await request("/api/sources")).json();

/** Makes these Sources, in this order, the ones the reader's new journeys start with. Answers them as saved. */
export const saveDefaultSources = async (
  sources: string[],
): Promise<string[]> =>
  (
    (await (
      await answer("/api/me/default-sources", {
        method: "PUT",
        json: { sources },
      })
    ).json()) as { defaults: string[] }
  ).defaults;

/** The journeys that fit, a page at a time. */
export const findJourneys = async (
  asked: Partial<LibraryFilter> & {
    sort?: JourneySort;
    skip?: number;
    take?: number;
  },
  signal?: AbortSignal,
): Promise<LibraryPage> =>
  (
    await call(
      query({ ...asked, archived: asked.archived ? "true" : undefined }),
      { signal },
    )
  ).json();

export const fetchJourney = async (id: string): Promise<JourneyView> =>
  (await call(`/${id}`)).json();

/**
 * The journey, unless it is as it was when the server gave this ETag: then null, as the server answers 304. For a page
 * that asks every few seconds for what an agent or another reader changed.
 */
export async function fetchJourneyIfChanged(
  id: string,
  etag: string | null,
): Promise<{ view: JourneyView; etag: string | null } | null> {
  const response = await send(`/api/journeys/${encodeURIComponent(id)}`, {
    headers: etag ? { "If-None-Match": etag } : {},
    // Asked afresh each time, so that the browser's own cache never answers in the server's place.
    cache: "no-store",
  });
  if (response.status === 304) return null;
  if (!response.ok)
    throw new ConceptError(
      `The Lapillos server didn't answer properly (${response.status}).`,
    );
  return {
    view: (await response.json()) as JourneyView,
    etag: response.headers.get("ETag"),
  };
}

/** Something in time that a Concept's text describes, for the Timeline. */
export interface DatedEventView {
  id: number;
  conceptId: string;
  name: string;
  /** In a small part of EDTF: see eventDate.ts. */
  date: string;
  /** The words its writer gave for it. */
  quote: string | null;
  /** Where the Concept's text cites those words now. Null when it doesn't: the Event is its writer's claim. */
  citation: {
    sectionId: number;
    number: number;
    title: string;
    sourceId: string;
  } | null;
  /** Null once a Person has corrected it by hand. */
  agent: AgentWriter | null;
  model: string | null;
  writtenAt: string;
  /** The Person who corrected it by hand, which no agent changes then. A public link doesn't say. */
  correctedBy: { id: string; name: string | null } | null;
}

/** A named stretch of a journey's time. */
export interface EraView {
  id: number;
  name: string;
  date: string;
  conceptId: string | null;
  agent: AgentWriter | null;
  model: string | null;
  writtenAt: string;
}

export interface TimelineView {
  events: DatedEventView[];
  eras: EraView[];
}

/** What a journey dates, in the order of time, or what of it a public link shows. */
export const fetchTimeline = async (
  id: string,
  publicToken?: string,
): Promise<TimelineView> =>
  (
    await answer(
      publicToken
        ? `/api/public/${encodeURIComponent(publicToken)}/timeline`
        : `/api/journeys/${encodeURIComponent(id)}/timeline`,
    )
  ).json();

const eventPath = (journeyId: string, eventId: number) =>
  `/api/journeys/${encodeURIComponent(journeyId)}/timeline/events/${eventId}`;

/** Corrects an Event by hand. Refused, in the server's words, when something given can't be taken. */
export const correctEvent = async (
  journeyId: string,
  eventId: number,
  /** With `writtenAt` as the Event had it, which is refused if somebody corrected it since. */
  to: Pick<DatedEventView, "name" | "date" | "quote" | "writtenAt">,
) => {
  await answer(eventPath(journeyId, eventId), { method: "PUT", json: to });
};

export const removeEvent = async (journeyId: string, eventId: number) => {
  await answer(eventPath(journeyId, eventId), { method: "DELETE" });
};

export const fetchHistory = async (id: string): Promise<JourneyHistory> =>
  (await call(`/${id}/history`)).json();

/** Finds explored Concepts in the journeys that fit, best matches first. */
export const searchConcepts = async (
  text: string,
  filter: LibraryFilter,
  signal?: AbortSignal,
): Promise<SearchResult[]> =>
  (
    await request(
      `/api/search${query({ q: text, subject: filter.subject, age: filter.age })}`,
      {
        signal,
      },
    )
  ).json();

const query = (values: Record<string, string | number | null | undefined>) =>
  `?${new URLSearchParams(Object.entries(values).flatMap(([k, v]) => (v == null ? [] : [[k, String(v)]])))}`;

/** Where to download a journey with everything in it, as one JSON file. */
export const exportUrl = (id: string) =>
  `/api/journeys/${encodeURIComponent(id)}/export`;

/** Whether each of a journey's exports is larger than an import takes. */
export interface ExportsTooLarge {
  journey: boolean;
  repository: boolean;
}

export const exportsTooLarge = async (
  id: string,
  signal: AbortSignal,
): Promise<ExportsTooLarge> =>
  (await request(`${exportUrl(id)}/tooLarge`, { signal })).json();

/** The largest journey file the server imports. */
const LARGEST_IMPORT = 20 * 1024 * 1024;

/** Makes a new journey from a file another reader exported. Says why the server refused it, if it did. */
/** Opens a new copy of the journey that comes with Lapillos and explains it. Asks no AI. */
export async function openExample(): Promise<JourneyView> {
  return (await answer("/api/journeys/example", { method: "POST" })).json();
}

export async function importJourney(file: File): Promise<
  JourneyView & {
    /** Titles of the images and PDFs whose files were already missing where the journey was exported. */
    assetsLeftOut?: string[];
    /** How many parts an earlier release had marked personal. Nothing marks them here. */
    partsOncePersonal?: number | null;
  }
> {
  // The server would refuse it too, but the browser would only hear that the connection closed.
  if (file.size > LARGEST_IMPORT)
    throw new ConceptError(
      "This file is larger than 20 MB, the most a journey can be.",
    );
  const response = await send("/api/journeys/import", {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: file,
  });
  if (response.ok) return response.json();
  const refused: {
    message?: string;
    problems?: { path: string; message: string }[] | null;
  } | null = await response.json().catch(() => null);
  // The message is the first problem the server found. It says how many more there are.
  const more = (refused?.problems?.length ?? 0) - 1;
  throw new ConceptError(
    refused?.message
      ? more > 0
        ? `${refused.message} The file has ${more === 1 ? "1 more problem" : `${more} more problems`} too.`
        : refused.message
      : `The Lapillos server didn't answer properly (${response.status}). Is it running?`,
  );
}

/** The providers that can write, and the one that writes now. */
export const getModels = async (): Promise<ModelsView> =>
  (await request("/api/models")).json();

/**
 * Makes a provider the one that writes, for everyone. The server refuses one whose key hasn't been accepted or that is
 * out of credit, and answers with where each provider stands, so the reason can be shown.
 */
export async function switchModel(
  provider: string,
): Promise<{ switched: boolean; models: ModelsView }> {
  const response = await reach("/api/models/current", {
    method: "PUT",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ provider }),
  });
  if (response.ok || response.status === 409)
    return { switched: response.ok, models: await response.json() };
  throw new ConceptError(
    response.status === 404
      ? `${provider} isn't one of this server's providers.`
      : `Couldn't switch to ${provider} (${response.status}).`,
  );
}

/** Checks a provider's key again. For one out of credit, it also asks for a few words, which costs a fraction of a cent. */
export async function checkModel(provider: string): Promise<ModelsView> {
  const response = await reach(
    `/api/models/${encodeURIComponent(provider)}/test`,
    { method: "POST" },
  );
  if (response.ok) return response.json();
  if (response.status === 429) {
    const said: { message?: unknown } | null = await response
      .json()
      .catch(() => null);
    throw new ConceptError(
      typeof said?.message === "string"
        ? said.message
        : `${provider} was checked a moment ago. Try again in a few seconds.`,
    );
  }
  throw new ConceptError(`Couldn't check ${provider} (${response.status}).`);
}

/** Fetches, saying only that the server couldn't be reached, or the sign-in ran out. Every other answer is the caller's. */
const reach = send;

/** Shares a journey with every Person, to read or to edit. Sharing only widens: the server refuses to narrow it. */
export const shareJourney = async (id: string, sharing: "read" | "edit") => {
  await answer(`/api/journeys/${encodeURIComponent(id)}/sharing`, {
    method: "PUT",
    json: { sharing },
  });
};

/** Turns a journey's public link on, or gives the one it has. */
export const turnPublicLinkOn = async (id: string): Promise<PublicLink> =>
  (
    await answer(`/api/journeys/${encodeURIComponent(id)}/public`, {
      method: "PUT",
    })
  ).json();

/** Turns it off for good: turning it on again makes a new address. */
export const turnPublicLinkOff = async (id: string) => {
  await answer(`/api/journeys/${encodeURIComponent(id)}/public`, {
    method: "DELETE",
  });
};

/** Puts a journey with a public link on the Public list, where anyone who visits sees it. */
export const putOnPublicList = async (id: string) => {
  await answer(`/api/journeys/${encodeURIComponent(id)}/public/listed`, {
    method: "PUT",
  });
};

/** Takes it off, which ends its address on the list. Its public link stays. */
export const takeOffPublicList = async (id: string) => {
  await answer(`/api/journeys/${encodeURIComponent(id)}/public/listed`, {
    method: "DELETE",
  });
};

/** A page of the Public list, the latest changed first. It needs no sign-in. */
export const fetchPublicList = async (
  skip: number,
): Promise<{ total: number; journeys: ListedJourney[] }> =>
  (await answer(`/api/public/journeys?skip=${skip}&take=24`)).json();

/** A journey through its public link. Refusals, such as a link turned off or too many requests, are in the server's words. */
export const fetchPublicJourney = async (
  token: string,
): Promise<PublicJourneyView> =>
  (await answer(`/api/public/${encodeURIComponent(token)}`)).json();

export const fetchPublicSections = async (
  token: string,
  conceptId: string,
): Promise<SectionView[]> =>
  (
    await answer(
      `/api/public/${encodeURIComponent(token)}/concepts/${encodeURIComponent(conceptId)}/sections`,
    )
  ).json();

/** Deletes a journey with everything in it, for good. */
export const deleteJourney = async (id: string) => {
  await call(`/${id}`, { method: "DELETE" });
};

/** Archives a journey, or brings it back to the library's main list. Its owner only. */
export const archiveJourney = async (id: string, archived: boolean) => {
  await answer(`/api/journeys/${encodeURIComponent(id)}/archived`, {
    method: "PUT",
    json: { archived },
  });
};

/** Sets a journey's goal, or clears it with "". Its owner only. A goal the server refuses is said in its words. */
export const setGoal = async (id: string, goal: string) => {
  await answer(`/api/journeys/${encodeURIComponent(id)}/goal`, {
    method: "PUT",
    json: { goal: goal.trim() },
  });
};

export const renameJourney = async (id: string, name: string) => {
  await answer(`/api/journeys/${encodeURIComponent(id)}/name`, {
    method: "PUT",
    json: { name },
  });
};

/** What deleting a Concept took off the map. */
export interface ConceptDeletion {
  /** Every Concept that went, the one asked for first. */
  deleted: string[];
  /** The Concept it grew from, to open next. */
  openId: string;
  /** The Loose topics that went back in the tray, from the end of a Bridge in what went. */
  returned?: string[];
}

/** A topic a reader named apart from the map, waiting in the tray to be bridged to it. */
export interface LooseTopicView {
  id: string;
  name: string;
  why: string | null;
  /** Who named it: it stays theirs, whoever bridges it. */
  reader: string | null;
  readerId: string | null;
  createdAt: string;
}

/** How far a Bridge may reach: the server sets how many Hops each allows. */
export type BridgeReach = "close" | "middling" | "far";

/**
 * A chain of stones the model made from an explored Concept to a Loose topic, or to another explored Concept by a way
 * the map doesn't show: then its last Hop is a Cross-link from its last stone to that Concept.
 */
export interface BridgeView {
  id: string;
  /** The explored Concept it starts from. */
  fromId: string;
  /** Who asked for it. */
  readerId: string | null;
  reader: string | null;
  reach: BridgeReach;
  createdAt: string;
  /** A stone of it, its Loose topic included, is explored or being written: it can't be swapped or removed now. */
  cemented?: boolean;
  /** Write the bridge is running for it, for whoever started it. */
  writing?: boolean;
  /** The explored Concept it ends on, for a Bridge between two Concepts. Null for one to a Loose topic, and once a
   * cemented one's far Concept is deleted. */
  toId?: string | null;
  /** The label of the Cross-link from its last stone to `toId`: its last Hop. */
  toLabel?: string | null;
  closingWikipediaLinked?: boolean | null;
  closingEvidence?: HopEvidence | null;
  /** The way the reader asked it to go, if they said. */
  why?: string | null;
  /** Total Concepts and other Bridges lost on removal or replacement, until cemented. */
  removesConcepts?: number | null;
  removesBridges?: number | null;
}

/** What the browser hears while a Bridge is being made. */
export type BridgeEvent =
  /** `spent`: what this try has cost so far, in US dollars, by the prices set. */
  | { type: "step"; text: string; spent?: number }
  /** The try spent its cap with no Bridge the map could take. One more try may spend up to `more`. */
  | { type: "capReached"; spent: number; more: number }
  | {
      type: "bridged";
      bridgeId: string;
      /** The new Concepts, from the stone after the start to the Loose topic, already saved. */
      concepts: ConceptView[];
      /** The Bridge it replaced, for Try another. */
      replaced?: string | null;
      /** All Concepts removed with the old Bridge, including other Bridges' stones. */
      deleted: string[];
      /** For a Bridge between two Concepts: the Cross-link from its last stone to where it ends, already saved. */
      closing?: CrossLink | null;
      closingWikipediaLinked?: boolean | null;
      closingEvidence?: HopEvidence | null;
    }
  | { type: "noBridge"; reason: string };

const loosePath = (journeyId: string) =>
  `/api/journeys/${encodeURIComponent(journeyId)}/loose-topics`;

/**
 * Puts a topic in the tray. The same name twice gives back the one already there. `entry` is the reply in the reader's
 * own Chat it is kept from, if it is.
 */
export const addLooseTopic = async (
  journeyId: string,
  name: string,
  why?: string,
  entry?: string,
): Promise<LooseTopicView> =>
  (
    await answer(loosePath(journeyId), {
      method: "POST",
      json: { name: name.trim(), why: why?.trim() || undefined, entry },
    })
  ).json();

/** Takes a Loose topic out of the tray, for good. Its maker or the journey's owner. */
export const deleteLooseTopic = async (journeyId: string, looseId: string) => {
  await answer(`${loosePath(journeyId)}/${encodeURIComponent(looseId)}`, {
    method: "DELETE",
  });
};

/**
 * Asks the model for a Bridge to a Loose topic, from an explored Concept or from where it picks, and hears its steps.
 * With `replacing`, the Bridge there now goes once the new one is saved. Throws as askAbout does.
 */
export async function* bridgeTo(
  journeyId: string,
  looseId: string,
  options: { reach: BridgeReach; from?: string; replacing?: string },
  signal: AbortSignal,
  /** One more try, after the first reached its cap: the same body, thinking harder. */
  more = false,
): AsyncGenerator<BridgeEvent> {
  const response = await answer(
    `${loosePath(journeyId)}/${encodeURIComponent(looseId)}/bridge${more ? "/more" : ""}`,
    { method: "POST", signal, json: options },
  );
  yield* eventsOf(response, signal) as AsyncGenerator<BridgeEvent>;
}

/**
 * Asks the model for a Bridge between two explored Concepts, by another way than the one the map shows, and hears its
 * steps as for a Bridge to a Loose topic. With `replacing`, a Bridge between the same two goes once the new one is saved.
 */
export async function* bridgeBetween(
  journeyId: string,
  options: {
    from: string;
    to: string;
    reach: BridgeReach;
    why?: string;
    replacing?: string;
  },
  signal: AbortSignal,
  /** One more try, after the first reached its cap. */
  more = false,
): AsyncGenerator<BridgeEvent> {
  const response = await answer(
    `/api/journeys/${encodeURIComponent(journeyId)}/bridges${more ? "/more" : ""}`,
    {
      method: "POST",
      signal,
      json: { ...options, why: options.why?.trim() || undefined },
    },
  );
  yield* eventsOf(response, signal) as AsyncGenerator<BridgeEvent>;
}

/** What a Bridge may cost, in US dollars: `low` is null where the model writing now has no price set. */
export interface BridgeCosts {
  low: number | null;
  cap: number;
  moreCap: number;
}

export const fetchBridgeCosts = async (
  journeyId: string,
): Promise<BridgeCosts> =>
  (
    await answer(`/api/journeys/${encodeURIComponent(journeyId)}/bridge-costs`)
  ).json();

/** What Write the bridge streams: each stone's `writing`, what exploring it streams, then its `written`. */
export type BridgeWriteEvent =
  | ConceptEvent
  | { type: "writing"; conceptId: string }
  | { type: "written"; conceptId: string };

/** Explores a Bridge's Unexplored stones in order, each once the one before is saved. Throws as askAbout does. */
export async function* writeTheBridge(
  journeyId: string,
  bridgeId: string,
  signal: AbortSignal,
): AsyncGenerator<BridgeWriteEvent> {
  const response = await answer(
    `/api/journeys/${encodeURIComponent(journeyId)}/bridges/${encodeURIComponent(bridgeId)}/write`,
    { method: "POST", signal },
  );
  yield* eventsOf(response, signal) as AsyncGenerator<BridgeWriteEvent>;
}

/** Removes a Bridge and everything grown from it, putting its Loose topic back in the tray. */
export const removeBridge = async (
  journeyId: string,
  bridgeId: string,
): Promise<ConceptDeletion> =>
  (
    await answer(
      `/api/journeys/${encodeURIComponent(journeyId)}/bridges/${encodeURIComponent(bridgeId)}`,
      { method: "DELETE" },
    )
  ).json();

/** Deletes a Concept and everything that grew from it, for good. Its owner only. */
export const deleteConcept = async (
  journeyId: string,
  conceptId: string,
): Promise<ConceptDeletion> =>
  (
    await answer(
      `/api/journeys/${encodeURIComponent(journeyId)}/concepts/${encodeURIComponent(conceptId)}`,
      { method: "DELETE" },
    )
  ).json();

/** What merging one Concept into another changed on the map. */
export interface ConceptMerge {
  /** The Concept that stayed, to open next. */
  conceptId: string;
  /** Every Concept that went: the merged one first, then Related Topics that both offered. */
  removed: string[];
  /** The explored Concepts it is joined to now and wasn't before. */
  joined: string[];
}

/** Merges one Concept into another, for good. Its owner only. Nothing is written, and the AI isn't asked. */
export const mergeConcepts = async (
  journeyId: string,
  keptId: string,
  mergedId: string,
): Promise<ConceptMerge> =>
  (
    await answer(
      `/api/journeys/${encodeURIComponent(journeyId)}/concepts/${encodeURIComponent(keptId)}/merge`,
      { method: "POST", json: { conceptId: mergedId } },
    )
  ).json();

/**
 * Asks for what a merge left to be written, telling the server which Concepts merging joined this one to. Refused where
 * other writing would be followed: that isn't what was asked for, which can then be asked for again.
 */
async function writeJoined(
  journeyId: string,
  conceptId: string,
  kind: "tieTogether" | "refresh",
  joined: string[],
  signal: AbortSignal,
): Promise<Response> {
  const response = await send(
    `/api/journeys/${journeyId}/concepts/${conceptId}/${kind}?joined=${joined.map(encodeURIComponent).join()}`,
    { method: "POST", signal },
  );
  if (response.status === 409) {
    const said: { message?: string } | null = await response
      .json()
      .catch(() => null);
    throw new ConceptError(
      said?.message ??
        "It can’t be written now. Something else may be being written for it.",
    );
  }
  return answered(response);
}

export const fetchSections = async (
  journeyId: string,
  conceptId: string,
): Promise<SectionView[]> =>
  (await call(`/${journeyId}/concepts/${conceptId}/sections`)).json();

export const saveLastRead = async (journeyId: string, conceptId: string) => {
  await call(`/${journeyId}/last-read`, { method: "PUT", json: { conceptId } });
};

/** Throws a ConceptError if generation fails, and a LostTouchError if the stream ends early. */
export async function* askAbout(
  journeyId: string,
  conceptId: string,
  kind: RequestKind,
  signal: AbortSignal,
  details?: Details,
): AsyncGenerator<ConceptEvent> {
  const response =
    kind === "tieTogether"
      ? await writeJoined(
          journeyId,
          conceptId,
          kind,
          details?.joined ?? [],
          signal,
        )
      : await call(`/${journeyId}/concepts/${conceptId}/${kind}`, {
          method: "POST",
          signal,
          json: details,
        });
  yield* eventsOf(response, signal) as AsyncGenerator<ConceptEvent>;
}

/**
 * Writes an explored Concept's text afresh, Section by Section, with the model chosen now. The text it had is kept as an
 * earlier Version. Throws as askAbout does, and then nothing has changed.
 */
export async function* writeAfresh(
  journeyId: string,
  conceptId: string,
  signal: AbortSignal,
  /** After a merge, the Concepts it joined this one to, none among them, for its texts to be made one. */
  joined?: string[],
): AsyncGenerator<RefreshEvent> {
  const response = joined
    ? await writeJoined(journeyId, conceptId, "refresh", joined, signal)
    : await call(`/${journeyId}/concepts/${conceptId}/refresh`, {
        method: "POST",
        signal,
      });
  yield* eventsOf(response, signal) as AsyncGenerator<RefreshEvent>;
}

/** Whether a PDF kept with the journey can be cited, and how much of it. */
export const fetchDocumentText = async (
  journeyId: string,
  assetId: string,
): Promise<{
  citable: boolean;
  pages: number;
  pagesRead: number;
  message: string | null;
}> => (await call(`/${journeyId}/assets/${assetId}/text`)).json();

/** Every Version of a Concept's text, newest first. */
export const fetchVersions = async (
  journeyId: string,
  conceptId: string,
): Promise<VersionView[]> =>
  (await call(`/${journeyId}/concepts/${conceptId}/versions`)).json();

/** Makes an earlier Version the Concept's text again, keeping the one it has now as another. */
export const restoreVersion = async (
  journeyId: string,
  conceptId: string,
  version: number,
): Promise<VersionView[]> =>
  (
    await call(
      `/${journeyId}/concepts/${conceptId}/versions/${version}/restore`,
      { method: "POST" },
    )
  ).json();

/** A topic named in an overview's facts. */
export interface OverviewTopic {
  id: string;
  name: string;
}

/** One page about a journey: how it began and was set up, facts, what its pictures are drawn from, and its costs. */
export interface JourneyOverview {
  timeZone: string;
  setup: {
    goal: string | null;
    sources: string[];
    startedAt: string;
    listed?: boolean;
    models: {
      provider: string | null;
      model: string;
      topics: number;
      sections: number;
    }[];
    writers: {
      app: boolean;
      people: { id: string; name: string; topics: number }[];
      agents: { name: string; topics: number; sections: number }[];
    };
    began: {
      way: "home" | "chat" | "topic" | "agent" | "import";
      from: "name" | "picture" | "item" | null;
      item: { sourceId: string; key: string; name: string } | null;
      link: JourneyLinkView | null;
      agent: string | null;
      importedAt: string | null;
      exportedAt: string | null;
      knowsWhereItCameFrom: boolean | null;
    };
  };
  facts: {
    lastReadAt: string | null;
    daysReadOn: number;
    explored: number;
    onMap: number;
    deepest: { topic: OverviewTopic; depth: number } | null;
    mostRelated: { topic: OverviewTopic; count: number } | null;
    crossLinks: number;
    bridges: number;
    journeysStarted: number;
    words: number;
    passages: number;
    highlights: number;
    questions: number;
    chats: number;
    mostRead: { topic: OverviewTopic; count: number } | null;
    readLongestAgo: { topic: OverviewTopic; at: string } | null;
  };
  shape: {
    concepts: {
      id: string;
      name: string;
      parent: string | null;
      depth: number;
      origin: string;
      explored: number | null;
      exploredAt: string | null;
      read: boolean;
      visits: number;
      highlights: number;
      questions: number;
    }[];
    crossLinks: { from: string; to: string }[];
    bridges: { from: string; to: string }[];
  };
  /** Each day read on, as yyyy-MM-dd in the reader's time zone, oldest first. */
  readDays: { day: string; visits: number }[];
  writtenFrom: {
    sources: { sourceId: string; passages: number }[];
    modelAlone: number;
    sections: number;
  };
  /** For the owner only. */
  costs: {
    total: CostView;
    kinds: { kind: RequestKind | null; cost: CostView }[];
    days: { day: string; cost: CostView }[];
  } | null;
}

/** The overview of a journey, with days counted in the reader's own time zone. */
export const fetchJourneyOverview = async (
  journeyId: string,
): Promise<JourneyOverview> =>
  (
    await answer(
      `/api/journeys/${journeyId}/overview?timeZone=${encodeURIComponent(Intl.DateTimeFormat().resolvedOptions().timeZone)}`,
    )
  ).json();

/** What the form for a journey started from a topic begins with. */
export interface TopicJourneySetup {
  /** The topic's name. */
  name: string;
  /** The first journey's Sources that the reader may use, in that journey's order. */
  sources: string[];
  /** The Source item the topic, or the nearest topic above it, is tied to, while it can be read. */
  item: { sourceId: string; itemKey: string; name: string } | null;
}

export const fetchTopicJourneySetup = async (
  journeyId: string,
  conceptId: string,
): Promise<TopicJourneySetup> =>
  (
    await answer(`/api/journeys/${journeyId}/concepts/${conceptId}/journey`)
  ).json();

/**
 * Starts a journey of the reader's own from a topic, written in the background. Each call makes a new one. With
 * knowsWhereItCameFrom, its Start is written knowing the topic. Answers the link the first journey now shows.
 */
export const startTopicJourney = async (
  journeyId: string,
  conceptId: string,
  start: {
    name: string;
    sources: string[];
    goal?: string;
    knowsWhereItCameFrom: boolean;
  },
): Promise<{ link: JourneyLinkView }> =>
  (
    await answer(`/api/journeys/${journeyId}/concepts/${conceptId}/journey`, {
      method: "POST",
      json: { ...start, goal: start.goal?.trim() || undefined },
    })
  ).json();

/** Where the reader's own Chat is: at a Concept, or about the whole journey when none is given. */
const chatPath = (journeyId: string, conceptId: string | null) =>
  conceptId === null
    ? `/${journeyId}/chat`
    : `/${journeyId}/concepts/${conceptId}/chat`;

/** The reader's own Chat at a Concept, or about the whole journey: empty until they say something there. */
export const fetchChat = async (
  journeyId: string,
  conceptId: string | null,
): Promise<ChatView> => (await call(chatPath(journeyId, conceptId))).json();

/** How many People other than the Owner have Chats in their journey, which go with it. Never what was said. */
export const fetchOthersChatting = async (journeyId: string): Promise<number> =>
  ((await (await call(`/${journeyId}/chats`)).json()) as { others: number })
    .others;

/** Turns drawing on Sources on or off for the reader's own Chat at a Concept: only later replies change. */
export const setChatSources = async (
  journeyId: string,
  conceptId: string | null,
  on: boolean,
) => {
  await call(`${chatPath(journeyId, conceptId)}/sources`, {
    method: "PUT",
    json: { on },
  });
};

/**
 * Puts words selected in a reply in the reader's own Chat on the map, as a topic under the explored Concept the AI says
 * they fit best. Needs what adding to the journey needs.
 */
export const addChatTopic = async (
  journeyId: string,
  conceptId: string | null,
  entry: string,
  words: string,
): Promise<ChatTopicView> =>
  (
    await call(`${chatPath(journeyId, conceptId)}/topic`, {
      method: "POST",
      json: { entry, words },
    })
  ).json();

/**
 * Adds a topic that a reply about the whole journey suggested to the map, or finds the one there by that name. No AI is
 * asked. Needs what adding to the journey needs.
 */
export const addSuggested = async (
  journeyId: string,
  entry: string,
  name: string,
): Promise<ChatTopicView> =>
  (
    await call(`${chatPath(journeyId, null)}/suggestion`, {
      method: "POST",
      json: { entry, name },
    })
  ).json();

/** Starts a journey of the reader's own from words in a reply in their Chat. Its Start is written in the background. */
export const startChatJourney = async (
  journeyId: string,
  conceptId: string | null,
  entry: string,
  words: string,
): Promise<ChatJourneyView> =>
  (
    await call(`${chatPath(journeyId, conceptId)}/journey`, {
      method: "POST",
      json: { entry, words },
    })
  ).json();

/**
 * Keeps a Diagram from a reply in the reader's own Chat as an Asset of the Concept the Chat is about, or of the journey's
 * Start, or finds the one it became before. Nothing else said goes with it. Needs what adding to the journey needs.
 */
export const keepChatDiagram = async (
  journeyId: string,
  conceptId: string | null,
  entry: string,
  diagram: { at: number; text: string },
): Promise<JourneyAsset> =>
  (
    await answer(`/api/journeys${chatPath(journeyId, conceptId)}/diagram`, {
      method: "POST",
      json: { entry, ...diagram },
    })
  ).json();

/** Adds a web page to a Concept, once the server can read it, or finds the one there. */
export const addPage = async (
  journeyId: string,
  conceptId: string,
  url: string,
): Promise<LinkedPage> =>
  (
    await answer(`/api/journeys/${journeyId}/concepts/${conceptId}/pages`, {
      method: "POST",
      json: { url },
    })
  ).json();

/** Takes a page away from a Concept. What was written from it stays. */
export const removePage = async (
  journeyId: string,
  conceptId: string,
  pageId: number,
) => {
  await answer(
    `/api/journeys/${journeyId}/concepts/${conceptId}/pages/${pageId}`,
    { method: "DELETE" },
  );
};

/** Deletes the reader's own Chat at a Concept, or about the whole journey, for good. */
export const clearChat = async (
  journeyId: string,
  conceptId: string | null,
) => {
  await call(chatPath(journeyId, conceptId), { method: "DELETE" });
};

/**
 * Says something in the reader's own Chat, and hears the reply as it is written. Both are kept only once the reply is
 * whole. Throws as askAbout does.
 */
export async function* chatAbout(
  journeyId: string,
  conceptId: string | null,
  message: string,
  signal: AbortSignal,
): AsyncGenerator<ChatEvent> {
  const response = await call(chatPath(journeyId, conceptId), {
    method: "POST",
    signal,
    json: { message },
  });
  yield* eventsOf(response, signal) as AsyncGenerator<ChatEvent>;
}

async function* eventsOf(
  response: Response,
  signal: AbortSignal,
): AsyncGenerator<ConceptEvent | RefreshEvent | ChatEvent | BridgeEvent> {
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
    if (event.type === "done") return;
    if (event.type === "error") {
      if (isDailyCap(event.code))
        throw capReached(
          event.code,
          event.resetsAt ? new Date(event.resetsAt) : resetAfter(null),
        );
      throw event.code === "outOfQuota"
        ? new OutOfQuotaError(event.message, event.provider ?? null)
        : new ConceptError(event.message);
    }
    yield event;
  }
  throw new LostTouchError("The connection dropped before this was finished.");
}

export async function* readLines(
  body: ReadableStream<Uint8Array>,
): AsyncGenerator<string> {
  const reader = body.getReader();
  const decoder = new TextDecoder();
  let pending = "";
  try {
    for (;;) {
      const { done, value } = await reader.read();
      pending += decoder.decode(value, { stream: !done });
      const lines = pending.split("\n");
      pending = lines.pop()!;
      for (const line of lines) if (line.trim()) yield line;
      if (done) break;
    }
    if (pending.trim()) yield pending;
  } finally {
    reader.releaseLock();
  }
}

export async function diagramPreview(
  text: string,
  signal: AbortSignal,
): Promise<string | null> {
  const response = await send("/api/diagrams", {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ text }),
    signal,
  });
  return response.ok ? response.json() : null;
}

export interface PersonOverviewView {
  timeZone: string;
  journeys: {
    id: string;
    name: string;
    subject: Subject | null;
    startedAt: string;
    began: "home" | "chat" | "topic" | "agent" | "import";
    sources: string[];
    archivedAt: string | null;
    sharing: "private" | "read" | "edit";
    listed?: boolean;
    explored: number;
    onMap: number;
    lastReadAt: string | null;
    cost: CostView;
    yourCost: CostView;
  }[];
  shared: {
    id: string;
    name: string;
    owner: { id: string; name: string };
    listed?: boolean;
    lastReadAt: string | null;
    yourCost: CostView;
  }[];
  spending: MyCostsView & {
    months: { month: string; cost: CostView }[];
    kinds: NonNullable<JourneyCostsView["kinds"]>;
    models: JourneyCostsView["models"];
    deletedJourneys: CostView;
    noJourney: CostView;
  };
  readDays: JourneyOverview["readDays"];
  totals: {
    journeys: number;
    archived: number;
    explored: number;
    sharedWithYou: number;
    daysReadOn: number;
  };
}

export const fetchPersonOverview = async (): Promise<PersonOverviewView> =>
  (
    await answer(
      `/api/me/overview?timeZone=${encodeURIComponent(Intl.DateTimeFormat().resolvedOptions().timeZone)}`,
    )
  ).json();

export interface AssetUse {
  id: string;
  name: string;
}
export interface DiagramOccurrence {
  sectionId: number;
  at: number;
  text: string;
}
/** A place, a point or an area on the earth, as a Map Asset keeps it. */
export interface PlaceMap {
  place?: string;
  latitude?: number;
  longitude?: number;
  zoom?: number;
  /** Google’s id for the exact place. */
  googlePlaceId?: string;
}
/** What a place would be kept as. */
export interface PlaceRead {
  map: PlaceMap;
  /** Opens it in Google Maps. */
  mapUrl: string;
  title: string;
}
export interface JourneyAsset {
  kind: "Image" | "Diagram" | "Document" | "Map";
  /** Supplied, copied from a Section, or kept from someone's own Chat. */
  origin: "Upload" | "Extraction" | "Chat";
  text?: string;
  derivation?: {
    conceptName: string;
    sectionId: number | null;
    version: number;
    agent: string | null;
    model: string;
    provider: string | null;
    writtenAt: string;
  };
  id: string;
  title: string;
  /** Its file. A Map has none. */
  url?: string;
  map?: PlaceMap;
  /** Opens a Map in Google Maps. */
  mapUrl?: string;

  /** Its image or PDF is gone from the server. The rest of it still works. */
  fileMissing?: boolean;
  /** The reader may give it another title. */
  mayRename?: boolean;
  reader?: string | null;
  agent?: string | null;
  concepts: AssetUse[];
}

export class AssetInUse extends Error {
  readonly concepts: AssetUse[];
  constructor(concepts: AssetUse[]) {
    super("This Asset is still linked.");
    this.concepts = concepts;
  }
}

/** What a place or a pasted Google Maps link would be kept as. Keeps nothing, and asks Google nothing. */
export async function readPlace(
  given: { link: string } | { map: PlaceMap },
): Promise<PlaceRead> {
  const response = await send("/api/maps", {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(given),
  });
  if (response.ok) return response.json();
  const problem = await response.json().catch(() => null);
  throw new ConceptError(
    problem?.message ?? "Couldn’t read this place. Please try again.",
  );
}

export function journeyAssets(journeyId: string, publicToken?: string) {
  const base = publicToken
    ? `/api/public/${encodeURIComponent(publicToken)}/assets`
    : `/api/journeys/${encodeURIComponent(journeyId)}/assets`;
  async function request<T>(suffix: string, init?: RequestInit): Promise<T> {
    const response = await send(base + suffix, init);
    if (response.status === 423) lockedOut.dispatchEvent(new Event("locked"));
    if (response.ok) return response.json();
    const problem = await response.json().catch(() => null);
    if (problem?.code === "diagramStale" || problem?.code === "sectionNotFound")
      throw new RefusedError(problem.message, problem.code);
    if (problem?.code === "assetInUse") throw new AssetInUse(problem.concepts);
    throw new ConceptError(
      problem?.message ??
        (response.status === 413
          ? "Choose a file no larger than 5 MB."
          : "Couldn’t access this Asset. Reopen Assets to try again."),
    );
  }
  return {
    addPlace: (map: PlaceMap, title: string, concept: string) =>
      request<JourneyAsset>("/maps", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ map, title, concepts: [concept] }),
      }),
    extract: (occurrence: DiagramOccurrence) =>
      request<JourneyAsset>("/diagrams", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify(occurrence),
      }),
    list: (signal: AbortSignal) => request<JourneyAsset[]>("", { signal }),
    add: (file: File, title: string, concept: string) => {
      const body = new FormData();
      body.append("file", file);
      body.append("title", title);
      body.append("concept", concept);
      return request<JourneyAsset>("", { method: "POST", body });
    },
    associate: (id: string, concept: string, link: boolean) =>
      request<JourneyAsset>(`/${id}/concepts/${concept}`, {
        method: link ? "PUT" : "DELETE",
      }),
    rename: (id: string, title: string) =>
      request<JourneyAsset>(`/${id}/title`, {
        method: "PUT",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ title }),
      }),
    remove: (id: string, uses?: number) =>
      request<unknown>(`/${id}${uses === undefined ? "" : `?uses=${uses}`}`, {
        method: "DELETE",
      }),
  };
}
