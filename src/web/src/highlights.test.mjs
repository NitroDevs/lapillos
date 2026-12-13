import assert from "node:assert/strict";
import { test } from "node:test";
import { countCharacters, rehypeHighlights } from "./highlights.ts";

const text = (value) => ({ type: "text", value });
const element = (tagName, children, properties = {}) => ({
  type: "element",
  tagName,
  properties,
  children,
});
const topic = { id: "c2", name: "John Connally" };

/** The tree as text, with each mark in square brackets. */
const marked = (children, ...highlights) => {
  const tree = { type: "root", children };
  rehypeHighlights(highlights)(tree);
  const read = (n) =>
    n.type === "text"
      ? n.value
      : n.tagName === "mark"
        ? `[${n.children.map(read).join("")}]`
        : n.children.map(read).join("");
  return read(tree);
};

test("marks the words at their place, not the same words elsewhere", () => {
  const words = "The governor met the governor.";
  assert.equal(
    marked([element("p", [text(words)])], {
      words: "the governor",
      start: countCharacters("The governor met"),
      topic,
    }),
    "The governor met [the governor].",
  );
});

test("marks across formatting, paragraphs and citations, without marking a citation", () => {
  const tree = [
    element("p", [
      text("Seen by "),
      element("strong", [text("Texas")]),
      text(" governor."),
      element("sup", [text("12")], { dataCite: "12" }),
      text(" He lived."),
    ]),
    text("\n"),
    element("p", [text("Later he ran.")]),
  ];
  assert.equal(
    marked(tree, {
      words: "Texas governor. He lived. Later",
      start: countCharacters("Seen by"),
      topic,
    }),
    "Seen by [Texas] [governor.]12 [He lived.]\n[Later] he ran.",
  );
});

test("the earlier of two overlapping highlights wins, and none changes nothing", () => {
  const other = { id: "c3", name: "Other" };
  const paragraph = () => [element("p", [text("one two three four")])];
  assert.equal(
    marked(
      paragraph(),
      { words: "two three", start: 3, topic },
      { words: "three four", start: 6, topic: other },
    ),
    "one [two three] [four]",
  );
  assert.equal(marked(paragraph()), "one two three four");
});
