// Citations in a Section's text: a Passage's number in square brackets, such as [2], straight after punctuation or a
// space. The server has already removed any number it did not issue. Only the Passages it sends can be opened.

import type { PassageView, SectionView, WikipediaUse } from './ai';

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

/**
 * What to add to each Section's numbers, so that they run on through a Concept. The server numbers each Section's
 * Passages from 1, but a reader sees the Sections as one text with one list of Sources.
 */
export function numberOffsets(sections: SectionView[]): number[] {
  let used = 0;
  return sections.map((s) => {
    const offset = used;
    used += Math.max(0, ...s.passages.map((p) => p.number));
    return offset;
  });
}

/** An article, with the pieces of it that a Concept cites. */
export interface CitedArticle {
  title: string;
  url: string | null;
  passages: { numbers: number[]; passage: PassageView }[];
}

/** Everything a Concept cites, by article, in the order first cited. A Passage two Sections cite is listed once. */
export function citedArticles(sections: SectionView[]): CitedArticle[] {
  const offsets = numberOffsets(sections);
  const articles: CitedArticle[] = [];
  sections.forEach((section, i) => {
    for (const passage of section.passages) {
      let article = articles.find((a) => a.title === passage.title);
      if (!article) articles.push((article = { title: passage.title, url: safeLink(passage.articleUrl), passages: [] }));
      const known = article.passages.find((p) => p.passage.text === passage.text);
      if (known) known.numbers.push(offsets[i] + passage.number);
      else article.passages.push({ numbers: [offsets[i] + passage.number], passage });
    }
  });
  return articles;
}

/** A web address as a person would read it. */
export function readableUrl(url: string): string {
  const address = url.replace(/^https:\/\//, '');
  try {
    return decodeURI(address);
  } catch {
    return address;
  }
}

const sentencesOf = (text: string) =>
  Array.from(new Intl.Segmenter('en', { granularity: 'sentence' }).segment(text), (s) => s.segment.trim()).filter(Boolean);

/** Words that carry meaning, cut short so that "temple" meets "temples". */
const wordsOf = (text: string) =>
  new Set((text.toLowerCase().match(/[\p{L}\p{N}]+/gu) ?? []).filter((w) => w.length > 3 || /\d/.test(w)).map((w) => w.slice(0, 6)));

export const lastSentence = (text: string) => sentencesOf(text).at(-1) ?? '';

/** Long enough for two ordinary sentences, short enough to take in at a glance. */
const EXCERPT = 320;

/**
 * The sentences of a Passage that share most words with the sentence citing it. It is a guess at where to look, so
 * the whole Passage must stay within reach. A short Passage is given whole.
 */
export function closestPart(passage: string, citing: string): { text: string; cutBefore: boolean; cutAfter: boolean } {
  if (passage.length <= EXCERPT) return { text: passage, cutBefore: false, cutAfter: false };
  const sentences = sentencesOf(passage);
  const words = sentences.map(wordsOf);
  const wanted = wordsOf(citing);
  // A word found in every sentence says little about which one is meant.
  const weight = (word: string) => 1 / words.filter((w) => w.has(word)).length;
  const scores = words.map((w) => [...wanted].reduce((sum, word) => sum + (w.has(word) ? weight(word) : 0), 0));
  let from = scores.indexOf(Math.max(...scores));
  let to = from;
  const next = (scores[to + 1] ?? -1) >= (scores[from - 1] ?? -1) ? to + 1 : from - 1;
  if (scores[next] > 0 && sentences[from].length + sentences[next].length < EXCERPT) {
    from = Math.min(from, next);
    to = Math.max(to, next);
  }
  return { text: sentences.slice(from, to + 1).join(' '), cutBefore: from > 0, cutAfter: to < sentences.length - 1 };
}

const MODEL_ONLY = 'Source: Model. Written by AI and not checked against references.';

/** Why Wikipedia gave a Section nothing, when it should have. */
const FAILURES: Partial<Record<WikipediaUse, string>> = {
  Unreachable: "Wikipedia couldn't be reached",
  TooSlow: 'Wikipedia took too long to answer',
  Limited: 'Wikipedia asked the app to slow down',
};

/** The line under a Concept's text, saying what was really used across its Sections. */
export function sourceLabel(sections: SectionView[]): string {
  const articles = new Set(sections.flatMap((s) => s.passages.map((p: PassageView) => p.title)));
  const failures = [...new Set(sections.flatMap((s) => (s.wikipedia && FAILURES[s.wikipedia]) || []))];
  if (articles.size > 0) {
    const label =
      `Sources: Wikipedia (${articles.size} ${articles.size === 1 ? 'article' : 'articles'}) and Model. ` +
      'Numbered sentences draw on Wikipedia. The rest is AI knowledge, not checked.';
    return [label, ...failures.map((f) => `${f} for part of it.`)].join(' ');
  }
  if (failures.length) return ['Source: Model.', ...failures.map((f) => `${f}.`)].join(' ');
  if (sections.some((s) => s.wikipedia === 'NothingSuitable')) {
    return 'Source: Model. Wikipedia had nothing suitable. Written by AI and not checked against references.';
  }
  return MODEL_ONLY;
}

const dayOf = (date: string) =>
  new Date(date).toLocaleDateString('en', { day: 'numeric', month: 'long', year: 'numeric' });

/** When a Concept's text was written, and when it last gained some on a later day. Null while nothing is finished. */
export function writtenLabel(sections: SectionView[]): string | null {
  const days = sections.flatMap((s) => (s.writtenAt ? [dayOf(s.writtenAt)] : []));
  if (!days.length) return null;
  const last = days.at(-1)!;
  return last === days[0] ? `Written on ${last}.` : `Written on ${days[0]}, and last added to on ${last}.`;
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
