import type { DailyCapCode } from "./dailyCap";

/** What some calls to the AI cost. */
export interface CostView {
  /** In US dollars, an estimate from the server's price list. Leaves out calls to models with no price set. */
  cost: number;
  inputTokens: number;
  outputTokens: number;
  calls: number;
  /** Calls to models with no price set, whose cost isn't known. */
  unpriced: number;
}

export interface ModelCostView {
  provider: string;
  model: string;
  cost: CostView;
}

/** What a Knowledge Journey has cost so far, in all, Concept by Concept, and model by model. */
export interface JourneyCostsView {
  total: CostView;
  concepts: { conceptId: string; cost: CostView }[];
  models: ModelCostView[];
  /** By kind of request, the dearest first. A kind is null for calls recorded without one. */
  kinds?: { kind: RequestKind | null; cost: CostView }[];
}

export type RequestKind =
  | "explore"
  | "tellMeMore"
  | "moreTopics"
  | "question"
  | "ownTopic"
  | "highlight"
  | "refresh"
  | "picture"
  | "chat"
  | "chatTopic"
  | "bridge"
  | "tieTogether"
  | "relationships"
  | "dates";

/** What each kind of request is called in Costs. */
export const KIND_LABELS: Record<RequestKind, string> = {
  explore: "Explore",
  tellMeMore: "Tell me more",
  moreTopics: "More topics",
  question: "Questions",
  ownTopic: "Topics of their own",
  highlight: "Highlights",
  refresh: "Writing afresh",
  picture: "Pictures",
  chat: "Chat replies",
  chatTopic: "Topics named from a Chat",
  bridge: "Bridges",
  tieTogether: "Tying merged topics together",
  relationships: "Relationships across a map",
  dates: "Dates for the Timeline",
};

/** What one Person's own requests have cost, in every journey. */
export interface MyCostsView {
  total: CostView;
  /** Since the 1st of this month, in UTC, as providers bill. */
  thisMonth: CostView;
  /** Since midnight in `timeZone`: what a Daily cap counts. */
  today?: CostView;
  /** The IANA name of the time zone whose midnight today started at. UTC when missing. */
  timeZone?: string;
  /** What the reader may spend in a day. Null when the server has no Daily cap. */
  dailyCap?: {
    /** In US dollars. Null when only the whole app has a cap. */
    amount: number | null;
    /** The code that would refuse their next request, or null while they may write. */
    reached: DailyCapCode | null;
    resetsAt: string;
  } | null;
}

/** One Person's share of what the AI has cost the app, theirs to keep once removed. */
export interface PersonCostView {
  id: string;
  name: string;
  removed: boolean;
  total: CostView;
  thisMonth: CostView;
  today?: CostView;
}

/** What the AI has cost the whole app, deleted journeys and checks included. */
export interface SpendingView extends Omit<MyCostsView, "dailyCap"> {
  /** What everyone together, and each Person, may spend in a day. Null when the server has no Daily cap. */
  dailyCap?: {
    amount: number | null;
    perPerson: number | null;
    /** Whether the whole app has reached its cap. */
    reached: boolean;
    resetsAt: string;
  } | null;
  models: ModelCostView[];
  /** Each Person who has asked for anything, the dearest this month first. */
  people: PersonCostView[];
}

/** Dollars, to the cent, or to a hundredth of a cent while under a dollar, as most of it is. */
export function money(dollars: number): string {
  if (dollars === 0) return "$0";
  if (dollars < 1) return `$${dollars.toFixed(4)}`;
  return `$${dollars.toLocaleString("en", { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`;
}

/** An estimated cost, to the cent, as more would say more than is known. */
export const roughly = (dollars: number) =>
  dollars > 0 && dollars < 0.01 ? "less than $0.01" : `$${dollars.toFixed(2)}`;

/** What each call for dates takes beside the text it reads: its rules, and the whole map in outline. */
const outlineTokens = (calls: number, onMap: number) =>
  calls * (1020 + 63 * onMap);
const DATES_PER_CONCEPT = 130;
const DATES_PER_CALL = 350;

/**
 * About how many tokens finding a planned journey's dates takes, its start included in the Concepts. Measured with
 * gpt-6.2-sol on two journeys that cite Wikipedia: see issue 280. Each call gets its rules and the whole map in outline.
 */
export function datingTokens(concepts: number, detailed: boolean) {
  const calls = Math.ceil(concepts / 8) + 1;
  return {
    calls,
    input: (detailed ? 1600 : 1200) * concepts + outlineTokens(calls, concepts),
    output: DATES_PER_CONCEPT * concepts + calls * DATES_PER_CALL,
  };
}

/** The same for text that is there already, whose length is known, in a journey with so many Concepts on its map. */
export const readingTokens = (
  text: { concepts: number; calls: number; characters: number },
  onMap: number,
) => ({
  // Four characters to a token is the usual rule of thumb.
  input: text.characters / 4 + outlineTokens(text.calls, onMap),
  output: DATES_PER_CONCEPT * text.concepts + text.calls * DATES_PER_CALL,
});

/** A cost in dollars, or that its model has no price set, when no call it counts has one. */
export const priced = (cost: CostView) =>
  cost.calls > 0 && cost.unpriced === cost.calls
    ? "No price set"
    : money(cost.cost);

/** A count of tokens, short: 950, 12.3k, 4.5M. */
export function tokens(count: number): string {
  if (count < 1000) return String(count);
  if (count < 1_000_000) return `${+(count / 1000).toFixed(1)}k`;
  return `${+(count / 1_000_000).toFixed(1)}M`;
}

/** What a cost leaves out, if anything: calls to models with no price set. */
export const unpricedNote = (cost: CostView) =>
  cost.unpriced === 0
    ? null
    : `${cost.unpriced} ${cost.unpriced === 1 ? "call" : "calls"} to a model with no price set, not counted`;
