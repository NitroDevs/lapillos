// Citations in a Section's text: a Passage's number in square brackets, such as [2], straight after punctuation or a
// space. The server has already removed any number it did not issue. Only the Passages it sends can be opened.

import type { PassageView, SectionView } from './ai';

export type CitationPart = { text: string } | { number: number };

/** What a citation may follow: the end of a sentence or clause, a space, or another citation. As on the server. */
const CITATIONS = /(?<=^|[\s.,;:!?)"'”’*_\]])((?:\[\d{1,3}\])+)/g;

/** Splits text into plain text and the numbers it cites. */
export function citationParts(text: string): CitationPart[] {
  const parts: CitationPart[] = [];
  let at = 0;
  for (const m of text.matchAll(CITATIONS)) {
    if (m.index > at) parts.push({ text: text.slice(at, m.index) });
    for (const n of m[1].matchAll(/\d+/g)) parts.push({ number: Number(n[0]) });
    at = m.index + m[0].length;
  }
  if (at < text.length) parts.push({ text: text.slice(at) });
  return parts;
}

/** The link to a Passage's article, only if it leads where the server says Passages come from. */
export const safeLink = (url: string) => (/^https:\/\/en\.wikipedia\.org\/[^\s]*$/.test(url) ? url : null);

const MODEL_ONLY = 'Source: Model. Written by AI and not checked against references.';

/** The line under a Concept's text, saying what was really used across its Sections. */
export function sourceLabel(sections: SectionView[]): string {
  const articles = new Set(sections.flatMap((s) => s.passages.map((p: PassageView) => p.title)));
  const unreachable = sections.some((s) => s.wikipedia === 'Unreachable');
  if (articles.size > 0) {
    const label =
      `Sources: Wikipedia (${articles.size} ${articles.size === 1 ? 'article' : 'articles'}) and Model. ` +
      'Numbered sentences draw on Wikipedia. The rest is AI knowledge, not checked.';
    return unreachable ? `${label} Wikipedia couldn't be reached for part of it.` : label;
  }
  if (unreachable) return "Source: Model. Wikipedia couldn't be reached.";
  if (sections.some((s) => s.wikipedia === 'NothingSuitable')) {
    return 'Source: Model. Wikipedia had nothing suitable. Written by AI and not checked against references.';
  }
  return MODEL_ONLY;
}

interface MdNode {
  type: string;
  value?: string;
  children?: MdNode[];
  data?: Record<string, unknown>;
}

/**
 * A remark plugin that turns citations in the text into <sup data-cite="n"> elements. Code is left alone, because
 * code is not text in the markdown tree.
 */
export function remarkCitations() {
  return (tree: MdNode) => walk(tree);
}

function walk(node: MdNode) {
  if (!node.children) return;
  const children: MdNode[] = [];
  for (const child of node.children) {
    const last = children.at(-1);
    // Text the parser left in pieces, such as "[" "1" "]", is read as one.
    if (child.type === 'text' && last?.type === 'text') last.value += child.value!;
    else children.push(child.type === 'text' ? { ...child } : child);
  }
  node.children = children.flatMap((child) => {
    if (child.type !== 'text') {
      walk(child);
      return [child];
    }
    return citationParts(child.value!).map((part) =>
      'text' in part
        ? { type: 'text', value: part.text }
        : {
            type: 'citation',
            data: { hName: 'sup', hProperties: { dataCite: String(part.number) } },
            children: [{ type: 'text', value: String(part.number) }],
          },
    );
  });
}
