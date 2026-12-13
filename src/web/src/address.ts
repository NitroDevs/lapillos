// Every Knowledge Journey has an address, optionally naming the Concept to open it at.

export const addressOf = (journeyId: string, conceptId?: string) =>
  `/journeys/${journeyId}${conceptId ? `?concept=${encodeURIComponent(conceptId)}` : ""}`;

/** The journey and Concept an address names. Both are null on the start page. */
export function placeIn(where: { pathname: string; search: string }) {
  const journeyId = /^\/journeys\/([\w-]+)$/.exec(where.pathname)?.[1] ?? null;
  const conceptId = journeyId
    ? new URLSearchParams(where.search).get("concept")
    : null;
  return { journeyId, conceptId };
}
