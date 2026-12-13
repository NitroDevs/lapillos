// Search results come from /api/search. They are Concepts, each opening its journey at that Concept.

const MATCH_START = "\u0002";
const MATCH_END = "\u0003";

export interface ExcerptPart {
  text: string;
  /** True for a word that matched the search. */
  match: boolean;
}

/** Splits an excerpt into plain text and matching words, which the server marks with control characters. */
export function excerptParts(excerpt: string): ExcerptPart[] {
  const parts: ExcerptPart[] = [];
  for (const piece of excerpt.split(MATCH_START)) {
    const [match, rest] = piece.includes(MATCH_END)
      ? piece.split(MATCH_END, 2)
      : [null, piece];
    if (match) parts.push({ text: match, match: true });
    if (rest) parts.push({ text: rest, match: false });
  }
  return parts;
}
