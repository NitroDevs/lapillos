import assert from "node:assert/strict";
import { test } from "node:test";
import {
  citationParts,
  citedArticles,
  closestPart,
  linkOf,
  numberOffsets,
  openLabel,
  pageLink,
  readableUrl,
  remarkCitations,
  safeLink,
  sourceLabel,
  wordsFor,
  writtenLabel,
} from "./citations.ts";

test("a text says when it was written, and when it last gained some on a later day", () => {
  const at = (writtenAt) => ({
    text: "",
    writtenAt,
    wikipedia: "Off",
    passages: [],
  });
  assert.equal(writtenLabel([at(null)]), null);
  assert.equal(
    writtenLabel([
      at("2026-03-03T12:00:00Z"),
      at("2026-03-03T12:05:00Z"),
      at(null),
    ]),
    "Written on March 3, 2026.",
  );
  assert.equal(
    writtenLabel([at("2026-03-03T12:00:00Z"), at("2026-12-12T12:00:00Z")]),
    "Written on March 3, 2026, and last added to on December 12, 2026.",
  );
});

test("a text says which models wrote it, so the reader can tell whether to write it afresh", () => {
  const by = (model, provider, writtenAt = "2026-03-03T12:00:00Z") => ({
    text: "",
    writtenAt,
    wikipedia: "Off",
    passages: [],
    model,
    provider,
  });
  assert.equal(
    writtenLabel([by("gpt-6", "OpenAI"), by("gpt-6", "OpenAI")]),
    "Written on March 3, 2026 by OpenAI · gpt-6.",
  );
  assert.equal(
    writtenLabel([by("old-model", null)]),
    "Written on March 3, 2026 by old-model.",
  );
  assert.equal(
    writtenLabel([
      by("gpt-6", "OpenAI"),
      by("gemini-4", "Gemini", "2026-12-12T12:00:00Z"),
    ]),
    "Written on March 3, 2026, and last added to on December 12, 2026, by OpenAI · gpt-6 and Gemini · gemini-4.",
  );
});

test("citations split from the text after punctuation or a space", () => {
  assert.deepEqual(citationParts("Green.[1] Wet,[2][3] and cold [4]."), [
    { text: "Green." },
    { number: 1 },
    { text: " Wet," },
    { number: 2 },
    { number: 3 },
    { text: " and cold " },
    { number: 4 },
    { text: "." },
  ]);
  assert.deepEqual(citationParts("[1] at the start"), [
    { number: 1 },
    { text: " at the start" },
  ]);
});

test("brackets that are not citations stay text", () => {
  for (const text of ["arr[1]", "[1234]", "[a]", "[1, 2]", "Plain."]) {
    assert.deepEqual(citationParts(text), [{ text }]);
  }
});

test("the plugin makes citations elements, and leaves code alone", () => {
  const tree = {
    type: "root",
    children: [
      {
        type: "paragraph",
        children: [
          { type: "text", value: "Green.[" },
          { type: "text", value: "2]" },
        ],
      },
      { type: "code", value: "x = [1]" },
      { type: "paragraph", children: [{ type: "inlineCode", value: "[1]" }] },
    ],
  };
  remarkCitations()(tree);
  assert.deepEqual(tree.children[0].children, [
    { type: "text", value: "Green." },
    {
      type: "citation",
      data: { hName: "sup", hProperties: { dataCite: "2" } },
      children: [{ type: "text", value: "2" }],
    },
  ]);
  assert.deepEqual(tree.children[1], { type: "code", value: "x = [1]" });
  assert.deepEqual(tree.children[2].children, [
    { type: "inlineCode", value: "[1]" },
  ]);
});

test("only links to English Wikipedia are shown", () => {
  assert.equal(
    safeLink("https://en.wikipedia.org/w/index.php?oldid=12"),
    "https://en.wikipedia.org/w/index.php?oldid=12",
  );
  assert.equal(safeLink("https://en.wikipedia.org.example.com/wiki/X"), null);
  assert.equal(safeLink("http://en.wikipedia.org/wiki/X"), null);
  assert.equal(
    safeLink(
      "https://docs.kentico.com/documentation/business-users/content-hub.html",
    ),
    "https://docs.kentico.com/documentation/business-users/content-hub.html",
  );
  assert.equal(safeLink("https://docs.kentico.com.example.com/x"), null);
  assert.equal(
    safeLink("https://github.com/o/r/blob/abc/a.cs#L1-L9"),
    "https://github.com/o/r/blob/abc/a.cs#L1-L9",
  );
  assert.equal(safeLink("https://github.com.example.com/o/r"), null);
  assert.equal(safeLink("javascript:alert(1)"), null);
});

test("films with one name are listed apart, each named by the site it links to", () => {
  const film = (number, byline, articleUrl) => ({
    number,
    title: "Solaris",
    byline,
    text: `Year: ${byline}`,
    articleUrl,
    sourceId: "films-tv",
    presentation: "Record",
  });
  const wikidata = "https://www.wikidata.org/w/index.php?title=Q1&oldid=2";
  const tvmaze = "https://www.tvmaze.com/shows/82";
  const cited = citedArticles([
    {
      text: "",
      passages: [film(1, "1972", wikidata), film(2, "2002", tvmaze)],
    },
  ]);
  assert.deepEqual(
    cited.map((a) => a.url),
    [wikidata, tvmaze],
  );
  // Read again after an edit, it is still one record.
  const later = wikidata.replace("oldid=2", "oldid=3");
  const again = citedArticles([
    { text: "", passages: [film(1, "1972", wikidata)] },
    { text: "", passages: [film(1, "1972", later)] },
  ]);
  assert.equal(again.length, 1);
  assert.equal(openLabel("films-tv", wikidata), "Open on Wikidata");
  assert.equal(openLabel("films-tv", tvmaze), "Open on TVmaze");
  assert.equal(safeLink("https://www.tvmaze.com.example.com/shows/82"), null);
});

test("a citation from a PDF opens the file at its page", () => {
  const passage = {
    number: 1,
    title: "Field notes",
    heading: "Page 3",
    text: "Cooled in nine hours.",
    sourceId: "documents",
    assetId: "0193f6c2",
    page: 3,
  };
  assert.equal(
    linkOf(passage, "j1"),
    "/api/journeys/j1/assets/0193f6c2/file#page=3",
  );
  // On a public link, the app's own address would ask for a sign-in.
  assert.equal(
    linkOf(passage, "j1", "t1"),
    "/api/public/t1/assets/0193f6c2/file#page=3",
  );
  assert.equal(linkOf({ ...passage, assetId: undefined }, "j1"), null);
});

test("a page a reader gave may be on any site, but only over https and with nothing hidden in its address", () => {
  const page = "https://www.scriptype.com/2022/12/27/detective-retires/";
  assert.equal(pageLink(page), page);
  assert.equal(pageLink("http://example.com/"), null);
  assert.equal(pageLink("https://example.com@evil.test/"), null);
  assert.equal(pageLink("https://example.com:8443/"), null);
  assert.equal(pageLink("https://localhost/"), null);
  assert.equal(pageLink("javascript:alert(1)"), null);
  assert.equal(pageLink(null), null);
});

const passage = (title, number = 1) => ({
  number,
  title,
  heading: null,
  text: "t",
  articleUrl: "",
  revisionUrl: "",
  licence: "CC BY-SA 4.0",
});
const section = (wikipedia, passages = []) => ({
  text: "t",
  wikipedia,
  passages,
});

test("numbers run on from one Section to the next", () => {
  assert.deepEqual(
    numberOffsets([
      section("Cited", [passage("Leaf", 2), passage("Leaf", 5)]),
      section("Off"),
      section("Cited", [passage("Stem", 1)]),
    ]),
    [0, 5, 5],
  );
});

test("two pages with one title are two Sources, each with its own link", () => {
  const from = (articleUrl, number) => ({
    ...passage("example.com", number),
    sourceId: "pages",
    text: articleUrl,
    articleUrl,
  });
  const [a, b] = ["https://example.com/a", "https://example.com/b"];
  assert.deepEqual(
    citedArticles([section("Off", [from(a, 1), from(b, 2)])]).map((x) => x.url),
    [a, b],
  );
});

test("Sources are listed by article, and a Passage cited by two Sections once", () => {
  const from = (title, number, text) => ({
    ...passage(title, number),
    text,
    articleUrl: `https://en.wikipedia.org/wiki/${title}`,
  });
  const articles = citedArticles([
    section("Cited", [from("Leaf", 1, "a"), from("Stem", 2, "b")]),
    section("Cited", [from("Leaf", 1, "c"), from("Leaf", 2, "a")]),
  ]);
  assert.deepEqual(
    articles.map((a) => [
      a.title,
      a.url,
      a.passages.map((p) => [p.numbers, p.passage.text]),
    ]),
    [
      [
        "Leaf",
        "https://en.wikipedia.org/wiki/Leaf",
        [
          [[1, 4], "a"],
          [[3], "c"],
        ],
      ],
      ["Stem", "https://en.wikipedia.org/wiki/Stem", [[[2], "b"]]],
    ],
  );
  assert.equal(
    citedArticles([
      section("Cited", [
        { ...passage("Leaf"), articleUrl: "javascript:alert(1)" },
      ]),
    ])[0].url,
    null,
  );
});

test("a note shows the part of a Passage closest to the sentence citing it", () => {
  const festivals = `The calendar had many festivals${", and more".repeat(30)}.`;
  const text = `Priests read omens. Magistrates built temples to fulfil a vow. ${festivals}`;
  assert.deepEqual(
    closestPart(text, "A magistrate might vow to build a temple."),
    {
      text: "Magistrates built temples to fulfil a vow.",
      cutBefore: true,
      cutAfter: true,
    },
  );
  // Nothing in common: start from the beginning.
  assert.deepEqual(closestPart(text, "Zinc"), {
    text: "Priests read omens.",
    cutBefore: false,
    cutAfter: true,
  });
  // Short enough to show whole.
  assert.deepEqual(closestPart("Only this. And that.", "that"), {
    text: "Only this. And that.",
    cutBefore: false,
    cutAfter: false,
  });
});

test("addresses are readable, even when badly encoded", () => {
  assert.equal(
    readableUrl("https://en.wikipedia.org/wiki/Caf%C3%A9"),
    "en.wikipedia.org/wiki/Café",
  );
  assert.equal(
    readableUrl("https://en.wikipedia.org/wiki/%E0%A4"),
    "en.wikipedia.org/wiki/%E0%A4",
  );
});

test("the label says what was really used", () => {
  assert.equal(
    sourceLabel([section("Off")]),
    "Source: Model. Written by AI and not checked against references.",
  );
  assert.equal(
    sourceLabel([
      section("Cited", [passage("Leaf"), passage("Leaf", 2)]),
      section("Cited", [passage("Stem")]),
    ]),
    "Sources: Wikipedia (2 articles) and Model. Numbered sentences draw on Wikipedia. The rest is AI knowledge, not checked.",
  );
  assert.equal(
    sourceLabel([section("Cited", [passage("Leaf")]), section("Unreachable")]),
    "Sources: Wikipedia (1 article) and Model. Numbered sentences draw on Wikipedia. The rest is AI knowledge, not checked." +
      " Wikipedia couldn't be reached for part of it.",
  );
  assert.equal(
    sourceLabel([section("Unreachable")]),
    "Source: Model. Wikipedia couldn't be reached.",
  );
  assert.equal(
    sourceLabel([section("TooSlow"), section("TooSlow")]),
    "Source: Model. Wikipedia took too long to answer.",
  );
  assert.equal(
    sourceLabel([section("Limited")]),
    "Source: Model. Wikipedia asked the app to slow down.",
  );
  assert.equal(
    sourceLabel([section("NothingSuitable")]),
    "Source: Model. Wikipedia had nothing suitable. Written by AI and not checked against references.",
  );
  // Still being written.
  assert.equal(
    sourceLabel([section(null)]),
    "Source: Model. Written by AI and not checked against references.",
  );
});

const fromLibrary = (
  title,
  number = 1,
  reference = "Smith, 2024",
  citationKey = "smith2024",
) => ({
  number,
  source: "Zotero",
  title,
  heading: "Abstract",
  text: "t",
  articleUrl: null,
  revisionUrl: null,
  licence: null,
  reference,
  citationKey,
});
const both = (wikipedia, zotero, passages = []) => ({
  text: "t",
  wikipedia,
  zotero,
  passages,
});

test("references from the Zotero library are listed apart from articles, without links", () => {
  const articles = citedArticles([
    both("Cited", "Cited", [
      { ...passage("Leaf"), articleUrl: "https://en.wikipedia.org/wiki/Leaf" },
      fromLibrary("Leaf"),
      { ...fromLibrary("Leaf", 3), text: "u", heading: "Full text" },
      fromLibrary("Leaf", 4, "Lee, 2023", "lee2023"),
    ]),
  ]);
  assert.deepEqual(
    articles.map((a) => [
      a.source,
      a.title,
      a.url,
      a.reference,
      a.citationKey,
      a.passages.map((p) => p.numbers),
    ]),
    [
      [
        "Wikipedia",
        "Leaf",
        "https://en.wikipedia.org/wiki/Leaf",
        null,
        null,
        [[1]],
      ],
      ["Zotero", "Leaf", null, "Smith, 2024", "smith2024", [[1], [3]]],
      ["Zotero", "Leaf", null, "Lee, 2023", "lee2023", [[4]]],
    ],
  );
  assert.equal(safeLink(null), null);
});

test("a paper quoted before and after its journal was known is listed once", () => {
  const articles = citedArticles([
    both("Off", "Cited", [
      fromLibrary("Leaf", 1, "Smith, 2024", null),
      {
        ...fromLibrary("Leaf", 2, "Smith, 2024 · Journal of Botany", null),
        text: "u",
      },
      fromLibrary("Leaf", 3, "Lee, 2023 · Journal of Botany", null),
    ]),
  ]);
  assert.deepEqual(
    articles.map((a) => [a.reference, a.passages.map((p) => p.numbers)]),
    [
      ["Smith, 2024 · Journal of Botany", [[1], [2]]],
      ["Lee, 2023 · Journal of Botany", [[3]]],
    ],
  );
});

test("the label names the Zotero library, and why it gave nothing", () => {
  assert.equal(
    sourceLabel([
      both("Off", "Cited", [fromLibrary("A"), fromLibrary("A", 2)]),
    ]),
    "Sources: a Zotero library (1 reference) and Model. Numbered sentences draw on the Zotero library. The rest is AI knowledge, not checked.",
  );
  assert.equal(
    sourceLabel([
      both("Cited", "Cited", [
        passage("Leaf"),
        fromLibrary("A"),
        fromLibrary("B", 3, "Lee, 2023", "lee2023"),
      ]),
    ]),
    "Sources: Wikipedia (1 article), a Zotero library (2 references) and Model. " +
      "Numbered sentences draw on Wikipedia and the Zotero library. The rest is AI knowledge, not checked.",
  );
  assert.equal(
    sourceLabel([both("Cited", "Limited", [passage("Leaf")])]),
    "Sources: Wikipedia (1 article) and Model. Numbered sentences draw on Wikipedia. The rest is AI knowledge, not checked." +
      " The Zotero library asked the app to slow down for part of it.",
  );
  assert.equal(
    sourceLabel([both("Off", "Unreachable")]),
    "Source: Model. The Zotero library couldn't be reached.",
  );
  assert.equal(
    sourceLabel([both("Off", "NothingSuitable")]),
    "Source: Model. The Zotero library had nothing suitable. Written by AI and not checked against references.",
  );
  assert.equal(
    sourceLabel([both("NothingSuitable", "NothingSuitable")]),
    "Source: Model. Neither Wikipedia nor the Zotero library had anything suitable. Written by AI and not checked against references.",
  );
});

test("nothing said of a Source under the text takes the reader for its owner", () => {
  for (const id of ["zotero", "plex", "pages", "documents", "git"]) {
    const { name, subject, drawOn } = wordsFor(id);
    assert.doesNotMatch(`${name} ${subject} ${drawOn}`, /\byour?\b/i);
  }
  // Somebody who picks it to write from may be told that it is theirs.
  assert.equal(wordsFor("plex").yours, "your Plex library");
});

const fromKentico = (title, number = 1) => ({
  number,
  source: "KenticoDocs",
  sourceId: "kentico-docs",
  title,
  heading: null,
  text: "t",
  articleUrl: `https://docs.kentico.com/${title}.html`,
  revisionUrl: null,
  licence: null,
});
const using = (sources, passages = []) => ({
  text: "t",
  wikipedia: "Off",
  zotero: "Off",
  sources: sources.map(([sourceId, use]) => ({ sourceId, use })),
  passages,
});

test("the label names any other Source by its id, and why it gave nothing", () => {
  assert.equal(
    sourceLabel([
      using(
        [["kentico-docs", "Cited"]],
        [fromKentico("content-hub"), fromKentico("folders", 2)],
      ),
    ]),
    "Sources: Kentico documentation (2 pages) and Model. Numbered sentences draw on Kentico documentation. The rest is AI knowledge, not checked.",
  );
  assert.equal(
    sourceLabel([
      using(
        [
          ["wikipedia", "Cited"],
          ["kentico-docs", "TooSlow"],
        ],
        [passage("Leaf")],
      ),
    ]),
    "Sources: Wikipedia (1 article) and Model. Numbered sentences draw on Wikipedia. The rest is AI knowledge, not checked." +
      " Kentico documentation took too long to answer for part of it.",
  );
  assert.equal(
    sourceLabel([using([["kentico-docs", "NothingSuitable"]])]),
    "Source: Model. Kentico documentation had nothing suitable. Written by AI and not checked against references.",
  );
  const [article] = citedArticles([
    using([["kentico-docs", "Cited"]], [fromKentico("content-hub")]),
  ]);
  assert.equal(article.url, "https://docs.kentico.com/content-hub.html");
});

const fromRepository = (title, repository, number = 1) => ({
  number,
  source: "Git",
  sourceId: "git",
  title,
  heading: "Lines 1 to 9",
  text: "t",
  reference: `${repository} at abc1234`,
  articleUrl: `https://github.com/${repository}/blob/abc1234/${title}#L1-L9`,
  revisionUrl: null,
  licence: null,
});

test("the label counts files of code repositories, one path in two repositories as two", () => {
  assert.equal(
    sourceLabel([
      using(
        [["git", "Cited"]],
        [
          fromRepository("README.md", "o/a"),
          fromRepository("README.md", "o/b", 2),
          fromRepository("README.md", "o/a", 3),
        ],
      ),
    ]),
    "Sources: code repositories (2 files) and Model. Numbered sentences draw on code repositories. The rest is AI knowledge, not checked.",
  );
  const [article] = citedArticles([
    using([["git", "Cited"]], [fromRepository("src/A.cs", "o/a")]),
  ]);
  assert.equal(
    article.url,
    "https://github.com/o/a/blob/abc1234/src/A.cs#L1-L9",
  );
});
