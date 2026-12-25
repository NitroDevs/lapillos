// Every Knowledge Journey has an address, optionally naming the Concept to open it at.

export const addressOf = (journeyId: string, conceptId?: string) =>
  `/journeys/${journeyId}${conceptId ? `?concept=${encodeURIComponent(conceptId)}` : ""}`;

/** Follows a link within the app, unless it is being opened in a new tab or window. */
export function follow(e: React.MouseEvent, open: () => void) {
  if (e.ctrlKey || e.metaKey || e.shiftKey) return;
  e.preventDefault();
  open();
}

/** The journey and Concept an address names. Both are null on the start page. */
export function placeIn(where: { pathname: string; search: string }) {
  const journeyId = /^\/journeys\/([\w-]+)$/.exec(where.pathname)?.[1] ?? null;
  const conceptId = journeyId
    ? new URLSearchParams(where.search).get("concept")
    : null;
  return { journeyId, conceptId };
}
