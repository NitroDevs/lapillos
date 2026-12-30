// Every Knowledge Journey has an address, optionally naming the Concept to open it at.

export const addressOf = (journeyId: string, conceptId?: string) =>
  `/journeys/${journeyId}${conceptId ? `?concept=${encodeURIComponent(conceptId)}` : ""}`;

/** The address of a journey's overview. */
export const overviewAddressOf = (journeyId: string) =>
  `/journeys/${journeyId}/overview`;

/** The journey whose overview an address names, or null. */
export const overviewIn = (where: { pathname: string }) =>
  /^\/journeys\/([\w-]+)\/overview$/.exec(where.pathname)?.[1] ?? null;

/** Follows a link within the app, unless it is being opened in a new tab or window. */
export function follow(e: React.MouseEvent, open: () => void) {
  if (e.ctrlKey || e.metaKey || e.shiftKey) return;
  e.preventDefault();
  open();
}

/** The app’s own pages, apart from the library and the journeys. */
const PAGES = [
  "you",
  "overview",
  "costs",
  "people",
  "settings",
  "models",
  "backup",
] as const;
export type PageName = (typeof PAGES)[number];

/** The page an address names, or null. */
export const pageIn = (where: { pathname: string }): PageName | null =>
  PAGES.find((p) => where.pathname === `/${p}`) ?? null;

/** The journey a page was opened from, and how far Back it is. Kept with the browser's history, so a reload keeps it. */
interface Came {
  from: string;
  steps: number;
}
export const cameFrom = () =>
  (history.state as { came?: Came } | null)?.came ?? null;

/** Goes to an address within the app, from the journey of that name, if from one. App hears of it as it does of Back. */
export function goTo(address: string, from?: string) {
  if (location.pathname + location.search === address) return;
  const before = cameFrom();
  const came: Came | undefined = from
    ? { from, steps: 1 }
    : before && pageIn({ pathname: address })
      ? { from: before.from, steps: before.steps + 1 }
      : undefined;
  history.pushState(came && { came }, "", address);
  dispatchEvent(new PopStateEvent("popstate"));
}

/** The address Back can't leave, while there is one. */
let held: string | null = null;

/** Keeps the reader on this page, whatever Back asks, until what it returns is called. */
export function holdPage() {
  held = location.href;
  return () => {
    held = null;
  };
}

/** Whether the reader is kept on this page. */
export const isHeld = () => held !== null;

/**
 * Whether the page is held, putting its address back. Whoever follows the address asks this first, as the window's
 * listeners run in the order they were added: one added by the page to be kept would run after the page had gone.
 */
export function staysHere() {
  if (held) history.pushState(null, "", held);
  return held !== null;
}

/** The journey and Concept an address names. Both are null on the start page. */
export function placeIn(where: { pathname: string; search: string }) {
  const journeyId = /^\/journeys\/([\w-]+)$/.exec(where.pathname)?.[1] ?? null;
  const conceptId = journeyId
    ? new URLSearchParams(where.search).get("concept")
    : null;
  return { journeyId, conceptId };
}
