import assert from "node:assert/strict";
import { test } from "node:test";
import { check, citedIn, isItem, read, sample } from "./check.mjs";

const list = (name) => read(new URL(`${name}.json`, import.meta.url));
const at = (id, name, parentId, more = {}) => ({
  id, name, parentId, summary: "A line.", sections: [{ text: "Text [1].", passages: [{ number: 1, source: "wikipedia", title: "T", text: "x", link: "https://en.wikipedia.org/" }] }], ...more,
});
const small = {
  concept: "S", approach: "Sequence", limits: { maxConcepts: 4, maxDepth: 1, maxWidth: 3, maxCrossLinks: 2 }, ignore: [],
  items: [{ name: "One" }, { name: "Two" }, { name: "Three" }],
};
const link = (from, to) => ({ from, to, label: "leads to" });
const good = () => ({
  concepts: [at("s", "S", null), at("1", "One", "s"), at("2", "Two", "s"), at("3", "Three", "s")],
  crossLinks: [link("1", "2"), link("2", "3")],
});
const failing = (file, l = small, again) => check(file, l, again).filter((r) => !r.pass).map((r) => r.name);

test("a whole journey passes, and each fault fails its own check", () => {
  assert.deepEqual(failing(good(), small, good()), []);
  const broken = (change) => {
    const file = good();
    change(file);
    return failing(file);
  };
  assert.deepEqual(broken((f) => (f.concepts[3].name = "Four")), ["Coverage", "Sequence"]);
  assert.deepEqual(broken((f) => (f.concepts[3].otherNames = ["Two"])), ["Coverage"]);
  assert.deepEqual(broken((f) => f.concepts.push(at("4", "Four", "3"))), ["Limits"]);
  assert.deepEqual(broken((f) => (f.crossLinks[1] = link("3", "2"))), ["Sequence"]);
  assert.deepEqual(broken((f) => f.crossLinks.pop()), ["Sequence"]);
  assert.deepEqual(broken((f) => (f.concepts[1].summary = " ")), ["Writing"]);
  assert.deepEqual(broken((f) => (f.concepts[1].sections = [])), ["Writing"]);
  assert.deepEqual(broken((f) => (f.crossLinks[0] = link("s", "1"))), ["Sequence", "Cross-links"]);
  assert.deepEqual(broken((f) => (f.concepts[1].sections[0].text = "Text [2].")), ["Evidence"]);
  assert.deepEqual(broken((f) => (f.concepts[1].sections[0].passages[0].link = null)), ["Evidence"]);
  assert.deepEqual(broken((f) => (f.concepts[1].sections[0].sources = [{ sourceId: "wikipedia", use: "Unreachable" }])), ["Evidence"]);
  const less = good();
  less.concepts[2].summary = "Another.";
  assert.deepEqual(failing(good(), small, less), ["Export"]);
});

test("a repeated pair fails either way round", () => {
  const file = good();
  file.crossLinks.push(link("2", "1"));
  assert.deepEqual(failing(file, { ...small, limits: { ...small.limits, maxCrossLinks: 9 } }), ["Cross-links"]);
});

test("each list has what was agreed, and none of its items is taken for another", () => {
  const counts = { colonies: 13, elements: 118, presidency: 47, mathematics: 24 };
  for (const [name, count] of Object.entries(counts)) {
    const l = list(name);
    assert.equal(l.items.length, count);
    assert.ok(l.goal.length <= 300 && l.items.every((i) => i.name.length <= 60), name);
    for (const item of l.items)
      for (const n of [item.name, ...(item.also ?? [])])
        assert.deepEqual(l.items.filter((i) => isItem({ name: n }, i, l.ignore)), [item], n);
  }
  assert.deepEqual(list("elements").items.map((i) => i.number), Array.from({ length: 118 }, (_, i) => i + 1));
});

test("names a model is likely to give are known, and only those", () => {
  const known = (l, name) => list(l).items.filter((i) => isItem({ name }, i, list(l).ignore)).map((i) => i.name);
  assert.deepEqual(known("presidency", "Presidency of Grover Cleveland (1893–1897)"), ["Grover Cleveland, second presidency"]);
  assert.deepEqual(known("presidency", "Donald Trump's first presidency"), ["Donald Trump, first presidency"]);
  assert.deepEqual(known("presidency", "Grover Cleveland"), []);
  assert.deepEqual(known("presidency", "3. Thomas Jefferson"), ["Thomas Jefferson"]);
  assert.deepEqual(known("presidency", "24. Grover Cleveland"), ["Grover Cleveland, second presidency"]);
  assert.deepEqual(known("presidency", "45. Donald Trump"), ["Donald Trump, first presidency"]);
  assert.deepEqual(known("presidency", "John Adams’s presidency"), ["John Adams"]);
  assert.deepEqual(known("presidency", "Impeachment of Andrew Johnson"), []);
  assert.deepEqual(known("colonies", "Province of Massachusetts Bay"), ["Massachusetts"]);
  assert.deepEqual(known("elements", "Carbon group"), []);
  assert.deepEqual(known("elements", "Aluminum (Al)"), ["Aluminium"]);
});

test("a wrong atomic number is found", () => {
  const l = { ...small, approach: "Collection", items: [{ name: "One", number: 1 }, { name: "Two" }, { name: "Three" }] };
  const file = good();
  file.concepts[1].sections[0].text = "It has the atomic number 7.";
  assert.deepEqual(failing(file, l), ["Atomic numbers"]);
});

test("citations are read outside code and links", () => {
  assert.deepEqual([...citedIn("A [1][2, 3]. `x[4]` [5](https://example.org)")], [1, 2, 3]);
});

test("the sample is the same for any file of a list", () => {
  const l = list("elements");
  const picks = sample({ concepts: [], crossLinks: [] }, l).concepts;
  assert.equal(new Set(picks).size, 8);
  assert.deepEqual(sample(good(), l).concepts, picks);
});
