import { useSyncExternalStore } from "react";

/** Whose Daily cap was reached: the reader's own, or the one for everyone together. */
export type DailyCapCode = "personDailyCap" | "appDailyCap";

export interface DailyCapReached {
  code: DailyCapCode;
  /** When writing starts again. */
  resetsAt: Date;
}

export const isDailyCap = (code: unknown): code is DailyCapCode =>
  code === "personDailyCap" || code === "appDailyCap";

/** When a day's cap starts again: after what the server's Retry-After says, or else at the next midnight in UTC. */
export function resetAfter(retryAfter: string | null, now = new Date()): Date {
  const seconds = Number(retryAfter);
  if (retryAfter && seconds > 0) {
    // To the minute, as the seconds were rounded and the answer took a moment to arrive.
    const minute = 60_000;
    return new Date(
      Math.round((now.getTime() + seconds * 1000) / minute) * minute,
    );
  }
  return new Date(
    Date.UTC(now.getUTCFullYear(), now.getUTCMonth(), now.getUTCDate() + 1),
  );
}

/**
 * Whose cap was reached, and when writing starts again by the reader's own clock. That is always within a day, so the
 * time is enough, and what is said stays true past midnight and past the reset.
 */
export function dailyCapMessage({ code, resetsAt }: DailyCapReached): string {
  const time = resetsAt
    .toLocaleTimeString("en", {
      hour: "numeric",
      minute: "2-digit",
    })
    .replace(/\s/, "\u00a0");
  return code === "personDailyCap"
    ? `You've reached your daily cap for AI writing. You can write again at ${time}.`
    : `Everyone together has reached Lapillos's daily cap for AI writing. Writing starts again at ${time}.`;
}

let reached: DailyCapReached | null = null;
/** How many times the server was asked where the reader stands, and the latest of them whose answer is known. */
let asked = 0;
let answered = 0;
const listeners = new Set<() => void>();
let timer: ReturnType<typeof setTimeout> | undefined;

/** Tells the listeners, and again when writing starts, so that what they say of the cap goes by itself. */
function tell() {
  for (const heard of listeners) heard();
  clearTimeout(timer);
  if (current())
    timer = setTimeout(tell, reached!.resetsAt.getTime() - Date.now());
}

/** Keeps that a cap turned a request away. */
export function noteDailyCap(now: DailyCapReached) {
  // Any answer still on its way may be from before this.
  answered = asked;
  keep(now);
}

/**
 * Call before asking the server where the reader stands, and what it returns with the answer: the cap reached, or null
 * for none. An answer older than what is known by then, from a later one or from a request turned away, is left out.
 */
export function askingForDailyCap() {
  const mine = ++asked;
  return (now: DailyCapReached | null) => {
    if (mine <= answered) return;
    answered = mine;
    keep(now);
  };
}

function keep(now: DailyCapReached | null) {
  if (
    reached?.code === now?.code &&
    reached?.resetsAt.getTime() === now?.resetsAt.getTime()
  )
    return;
  reached = now;
  tell();
}

function subscribe(heard: () => void) {
  listeners.add(heard);
  return () => void listeners.delete(heard);
}

/** The cap that stops writing now, as {@link useDailyCap} gives it. */
export const current = () =>
  reached && reached.resetsAt.getTime() > Date.now() ? reached : null;

/** The Daily cap that stops writing now, as far as the server has said, or null while the reader may write. */
export const useDailyCap = () => useSyncExternalStore(subscribe, current);
