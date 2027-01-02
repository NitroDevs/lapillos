// Citations in a Section's text: a Passage's number in square brackets, such as [2], straight after punctuation or a
// space. The server has already removed any number it did not issue. Only the Passages it sends can be opened.

import type { PassageView, SectionView, Source, SourceUse } from "./ai";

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
export const safeLink = (url: string | null | undefined) =>
  url &&
  /^https:\/\/(en\.wikipedia\.org|docs\.kentico\.com|github\.com|app\.plex\.tv|www\.wikidata\.org|www\.tvmaze\.com)\/[^\s]*$/.test(
    url,
  )
    ? url
    : null;

/** The link to a page a reader gave, on any site, as the server checked it: https, with no user name or port. */
export const pageLink = (url: string | null | undefined) =>
  url && /^https:\/\/[^\s/@:?#]+\.[^\s/@:?#]+[/?][^\s]*$/.test(url)
    ? url
    : null;

/** The page of a PDF kept with a journey that a Passage is on. Null where the server doesn’t say which PDF. */
const pdfLink = (p: PassageView, journeyId: string, publicToken?: string) =>
  p.assetId
    ? `/api/${publicToken ? `public/${encodeURIComponent(publicToken)}` : `journeys/${encodeURIComponent(journeyId)}`}/assets/${encodeURIComponent(p.assetId)}/file${p.page ? `#page=${p.page}` : ""}`
    : null;

/** Where a Passage leads, if anywhere. One from a PDF needs the journey that keeps it, and the public link it is read at. */
export const linkOf = (
  p: PassageView,
  journeyId?: string,
  publicToken?: string,
) =>
  isFromPdf(p)
    ? journeyId
      ? pdfLink(p, journeyId, publicToken)
      : null
    : sourceIdOf(p) === "pages"
      ? pageLink(p.articleUrl)
      : (safeLink(p.revisionUrl) ?? safeLink(p.articleUrl));

export const isFromZotero = (passage: PassageView) =>
  passage.source === "Zotero";
/** From a PDF kept with the journey. */
export const isFromPdf = (passage: PassageView) =>
  passage.sourceId === "documents";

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

/** An article, or a reference in a Zotero library, with the pieces of it that a Concept cites. */
export interface CitedArticle {
  /** Tells apart two references with the same title. */
  key: string;
  source: Source;
  title: string;
  url: string | null;
  /** Who wrote a Zotero reference and when. */
  reference: string | null;
  citationKey: string | null;
  passages: { numbers: number[]; passage: PassageView }[];
}

/** A Wikidata record's address, whichever revision of it was read. */
const withoutRevision = (url: string) =>
  url.startsWith("https://www.wikidata.org/")
    ? url.replace(/&oldid=\d+/, "")
    : url;

/** Sources whose items are told apart by their address, as two films may share a name. */
const BY_ADDRESS = new Set(["pages", "films-tv"]);

const keyOf = (p: PassageView) =>
  isFromZotero(p)
    ? // Older quotes of a paper don't say where it was published, after the dot.
      `zotero ${p.citationKey ?? p.reference?.split(" · ")[0] ?? ""} ${p.title}`
    : p.assetId
      ? `documents ${p.assetId}`
      : BY_ADDRESS.has(sourceIdOf(p)) && p.articleUrl
        ? `${sourceIdOf(p)} ${withoutRevision(p.articleUrl)}`
        : `${sourceIdOf(p)} ${p.reference ?? ""} ${p.title}`;

/** Everything a Concept cites, by article, in the order first cited. A Passage two Sections cite is listed once. */
export function citedArticles(sections: SectionView[]): CitedArticle[] {
  const offsets = numberOffsets(sections);
  const articles: CitedArticle[] = [];
  sections.forEach((section, i) => {
    for (const passage of section.passages) {
      const key = keyOf(passage);
      let article = articles.find((a) => a.key === key);
      if (!article) {
        articles.push(
          (article = {
            key,
            source: passage.source ?? "Wikipedia",
            title: passage.title,
            url:
              sourceIdOf(passage) === "pages"
                ? pageLink(passage.articleUrl)
                : safeLink(passage.articleUrl),
            reference: passage.reference ?? null,
            citationKey: passage.citationKey ?? null,
            passages: [],
          }),
        );
      }
      // The newer quotes of a paper may say more of it.
      if (
        isFromZotero(passage) &&
        (passage.reference?.length ?? 0) > (article.reference?.length ?? 0)
      )
        article.reference = passage.reference ?? null;
      const known = article.passages.find(
        (p) => p.passage.text === passage.text,
      );
      if (known) known.numbers.push(offsets[i] + passage.number);
      else
        article.passages.push({
          numbers: [offsets[i] + passage.number],
          passage,
        });
    }
  });
  return articles;
}

/** A web address as a person would read it. */
export function readableUrl(url: string): string {
  const address = url.replace(/^https:\/\//, "");
  try {
    return decodeURI(address);
  } catch {
    return address;
  }
}

const sentencesOf = (text: string) =>
  Array.from(
    new Intl.Segmenter("en", { granularity: "sentence" }).segment(text),
    (s) => s.segment.trim(),
  ).filter(Boolean);

/** Words that carry meaning, cut short so that "temple" meets "temples". */
const wordsOf = (text: string) =>
  new Set(
    (text.toLowerCase().match(/[\p{L}\p{N}]+/gu) ?? [])
      .filter((w) => w.length > 3 || /\d/.test(w))
      .map((w) => w.slice(0, 6)),
  );

export const lastSentence = (text: string) => sentencesOf(text).at(-1) ?? "";

/** Long enough for two ordinary sentences, short enough to take in at a glance. */
const EXCERPT = 320;

/**
 * The sentences of a Passage that share most words with the sentence citing it. It is a guess at where to look, so
 * the whole Passage must stay within reach. A short Passage is given whole.
 */
export function closestPart(
  passage: string,
  citing: string,
): { text: string; cutBefore: boolean; cutAfter: boolean } {
  if (passage.length <= EXCERPT)
    return { text: passage, cutBefore: false, cutAfter: false };
  const sentences = sentencesOf(passage);
  const words = sentences.map(wordsOf);
  const wanted = wordsOf(citing);
  // A word found in every sentence says little about which one is meant.
  const weight = (word: string) => 1 / words.filter((w) => w.has(word)).length;
  const scores = words.map((w) =>
    [...wanted].reduce(
      (sum, word) => sum + (w.has(word) ? weight(word) : 0),
      0,
    ),
  );
  let from = scores.indexOf(Math.max(...scores));
  let to = from;
  const next =
    (scores[to + 1] ?? -1) >= (scores[from - 1] ?? -1) ? to + 1 : from - 1;
  if (
    scores[next] > 0 &&
    sentences[from].length + sentences[next].length < EXCERPT
  ) {
    from = Math.min(from, next);
    to = Math.max(to, next);
  }
  return {
    text: sentences.slice(from, to + 1).join(" "),
    cutBefore: from > 0,
    cutAfter: to < sentences.length - 1,
  };
}

const MODEL_ONLY =
  "Source: Model. Written by AI and not checked against references.";

/**
 * How the app names a Source: in a list, at the start of a sentence, in "draw on …", and what it gives. Anyone may read
 * these, on a public link too, so none of them says "your".
 */
interface SourceWords {
  name: string;
  /** What to call it to somebody who may write from it, where that differs. */
  yours?: string;
  subject: string;
  drawOn: string;
  one: string;
  many: string;
}
const SOURCE_WORDS: Record<string, SourceWords> = {
  wikipedia: {
    name: "Wikipedia",
    subject: "Wikipedia",
    drawOn: "Wikipedia",
    one: "article",
    many: "articles",
  },
  zotero: {
    name: "a Zotero library",
    yours: "your Zotero library",
    subject: "The Zotero library",
    drawOn: "the Zotero library",
    one: "reference",
    many: "references",
  },
  "kentico-docs": {
    name: "Kentico documentation",
    subject: "Kentico documentation",
    drawOn: "Kentico documentation",
    one: "page",
    many: "pages",
  },
  git: {
    name: "code repositories",
    subject: "Code repositories",
    drawOn: "code repositories",
    one: "file",
    many: "files",
  },
  websites: {
    name: "trusted websites",
    subject: "Trusted websites",
    drawOn: "trusted websites",
    one: "page",
    many: "pages",
  },
  mcp: {
    name: "trusted MCP servers",
    subject: "Trusted MCP servers",
    drawOn: "trusted MCP servers",
    one: "document",
    many: "documents",
  },
  pages: {
    name: "pages readers gave",
    subject: "The pages readers gave",
    drawOn: "pages readers gave",
    one: "page",
    many: "pages",
  },
  plex: {
    name: "a Plex library",
    yours: "your Plex library",
    subject: "The Plex library",
    drawOn: "the Plex library",
    one: "title",
    many: "titles",
  },
  documents: {
    name: "PDFs kept with this journey",
    subject: "PDFs kept with this journey",
    drawOn: "its PDFs",
    one: "PDF",
    many: "PDFs",
  },
  "films-tv": {
    name: "films and TV data",
    subject: "Films and TV data",
    drawOn: "films and TV data",
    one: "record",
    many: "records",
  },
};

/** What a link to a Passage or an item says, fixed for each Source or site, never the link itself. */
export const openLabel = (sourceId: string, url?: string | null) =>
  sourceId === "plex"
    ? "Open in Plex"
    : sourceId === "pages"
      ? "Open the page"
      : sourceId === "documents"
        ? "Open the PDF at this page"
        : sourceId === "films-tv"
          ? `Open on ${url?.startsWith("https://www.tvmaze.com/") ? "TVmaze" : "Wikidata"}`
          : `Open on ${wordsFor(sourceId).subject}`;

/** A Record's `Label: value` lines, as a small table, with its Summary apart, as ordinary text below. */
export function recordOf(text: string): {
  rows: [string, string][];
  summary: string | null;
} {
  const rows: [string, string][] = [];
  let summary: string | null = null;
  for (const line of text.split("\n")) {
    // The Summary comes last, and runs on to the end.
    if (summary !== null) {
      summary = `${summary}\n${line}`;
      continue;
    }
    const at = line.indexOf(": ");
    const label = at > 0 ? line.slice(0, at).trim() : "";
    const value = (at > 0 ? line.slice(at + 2) : line).trim();
    if (label === "Summary") summary = value;
    else if (value) rows.push([label, value]);
  }
  return { rows, summary: summary?.trim() || null };
}
export const wordsFor = (id: string): SourceWords =>
  SOURCE_WORDS[id] ?? {
    name: id,
    subject: id,
    drawOn: id,
    one: "item",
    many: "items",
  };

/** The id of the Source a Passage comes from, for journeys from before Sources had ids too. */
export const sourceIdOf = (p: PassageView) =>
  p.sourceId ?? (isFromZotero(p) ? "zotero" : "wikipedia");

/** What each Source gave a Section, from the list when the server sends one. */
const usesOf = (s: SectionView): [string, SourceUse | null | undefined][] =>
  s.sources
    ? s.sources.map((x) => [x.sourceId, x.use])
    : [
        ["wikipedia", s.wikipedia],
        ["zotero", s.zotero],
      ];

/** Why a Source gave a Section nothing, when it should have. */
export const failureOf = (
  id: string,
  use: SourceUse | null | undefined,
): string | null => {
  const { subject } = wordsFor(id);
  switch (use) {
    case "Unreachable":
      return `${subject} couldn't be reached`;
    case "TooSlow":
      return `${subject} took too long to answer`;
    case "Limited":
      return `${subject} asked the app to slow down`;
    default:
      return null;
  }
};

const counted = (n: number, one: string, many: string) =>
  `${n} ${n === 1 ? one : many}`;
const listed = (words: string[], and = "and") =>
  words.length < 2
    ? words.join("")
    : `${words.slice(0, -1).join(", ")} ${and} ${words.at(-1)}`;
/** Wikipedia first, then Zotero, then the rest as they come. */
const ORDER = ["wikipedia", "zotero"];
const inOrder = (ids: Iterable<string>) => {
  const all = [...new Set(ids)];
  return [
    ...ORDER.filter((id) => all.includes(id)),
    ...all.filter((id) => !ORDER.includes(id)),
  ];
};

/** The line under a Concept's text, saying what was really used across its Sections. */
export function sourceLabel(sections: SectionView[]): string {
  const cited = sections.flatMap((s) => s.passages);
  const items = new Map<string, Set<string>>();
  for (const p of cited) {
    const id = sourceIdOf(p);
    if (!items.has(id)) items.set(id, new Set());
    items.get(id)!.add(keyOf(p));
  }
  const failures = [
    ...new Set(
      sections.flatMap((s) =>
        usesOf(s).flatMap(([id, use]) => failureOf(id, use) ?? []),
      ),
    ),
  ];
  if (items.size > 0) {
    const ids = inOrder(items.keys());
    const used = ids.map((id) => {
      const w = wordsFor(id);
      return `${w.name} (${counted(items.get(id)!.size, w.one, w.many)})`;
    });
    const label =
      `Sources: ${used.join(", ")} and Model. ` +
      `Numbered sentences draw on ${listed(ids.map((id) => wordsFor(id).drawOn))}. The rest is AI knowledge, not checked.`;
    return [label, ...failures.map((f) => `${f} for part of it.`)].join(" ");
  }
  if (failures.length)
    return ["Source: Model.", ...failures.map((f) => `${f}.`)].join(" ");
  const empty = inOrder(
    sections.flatMap((s) =>
      usesOf(s)
        .filter(([, use]) => use === "NothingSuitable")
        .map(([id]) => id),
    ),
  );
  if (empty.length) {
    const nothing =
      empty.length === 1
        ? `${wordsFor(empty[0]).subject} had nothing suitable.`
        : empty.length === 2
          ? `Neither ${wordsFor(empty[0]).drawOn} nor ${wordsFor(empty[1]).drawOn} had anything suitable.`
          : `None of ${listed(empty.map((id) => wordsFor(id).drawOn))} had anything suitable.`;
    return `Source: Model. ${nothing} Written by AI and not checked against references.`;
  }
  return MODEL_ONLY;
}

export const dayOf = (date: string) =>
  new Date(date).toLocaleDateString("en", {
    day: "numeric",
    month: "long",
    year: "numeric",
  });

/** A model as the reader knows it: its provider, where that was recorded, and its name. */
export const writerLabel = (model: string, provider?: string | null) =>
  provider ? `${provider} · ${model}` : model;

/**
 * When a Concept's text was written, by which models, and when it last gained some on a later day. Null while nothing
 * is finished.
 */
export function writtenLabel(sections: SectionView[]): string | null {
  const done = sections.filter((s) => s.writtenAt);
  if (!done.length) return null;
  const days = done.map((s) => dayOf(s.writtenAt!));
  const last = days.at(-1)!;
  const when =
    last === days[0]
      ? `Written on ${days[0]}`
      : `Written on ${days[0]}, and last added to on ${last},`;
  // An agent is named by its token's name, with the model it said it was.
  const writers = [
    ...new Set(
      done.flatMap((s) =>
        s.agent
          ? [s.model ? `${s.agent.name} (${s.model})` : s.agent.name]
          : s.model
            ? [writerLabel(s.model, s.provider)]
            : [],
      ),
    ),
  ];
  if (!writers.length) return `${when.replace(/,$/, "")}.`;
  const by =
    writers.length === 1
      ? writers[0]
      : `${writers.slice(0, -1).join(", ")} and ${writers.at(-1)}`;
  return `${when} by ${by}.`;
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

/**
 * A remark plugin that makes the first mention of each topic a <button data-topic="id"> element, for the words given for
 * each. It goes after remarkCitations. Code is left alone, and so is a longer word that has the name in it.
 */
export function remarkTopics(topics: { words: string; id: string }[]) {
  const idOf = new Map(topics.map((t) => [t.words, t.id]));
  // The longest first, so that a name within another isn't taken for it.
  const words = [...idOf.keys()]
    .toSorted((a, b) => b.length - a.length)
    .map((w) => w.replace(/[.*+?^${}()|[\]\\]/g, "\\$&"));
  const names = new RegExp(
    `(?<![\\p{L}\\p{N}])(${words.join("|")})(?![\\p{L}\\p{N}+#])`,
    "u",
  );
  return (tree: MdNode) => {
    const left = new Set(idOf.keys());
    const link = (node: MdNode) => {
      node.children = node.children?.flatMap((child) => {
        if (child.type !== "text") {
          if (child.type !== "citation") link(child);
          return [child];
        }
        // Splitting on a group keeps what it matched, in every second place.
        return child.value!.split(names).map((value, i) =>
          i % 2 && left.delete(value)
            ? {
                type: "topic",
                data: {
                  hName: "button",
                  hProperties: { dataTopic: idOf.get(value) },
                },
                children: [{ type: "text", value }],
              }
            : { type: "text", value },
        );
      });
    };
    if (idOf.size) link(tree);
  };
}

function walk(node: MdNode) {
  if (!node.children) return;
  const children: MdNode[] = [];
  for (const child of node.children) {
    const last = children.at(-1);
    // Text the parser left in pieces, such as "[" "1" "]", is read as one.
    if (child.type === "text" && last?.type === "text")
      last.value += child.value!;
    else children.push(child.type === "text" ? { ...child } : child);
  }
  node.children = children.flatMap((child) => {
    if (child.type !== "text") {
      walk(child);
      return [child];
    }
    return citationParts(child.value!).map((part) =>
      "text" in part
        ? { type: "text", value: part.text }
        : {
            type: "citation",
            data: {
              hName: "sup",
              hProperties: { dataCite: String(part.number) },
            },
            children: [{ type: "text", value: String(part.number) }],
          },
    );
  });
}
