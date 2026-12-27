import assert from "node:assert/strict";
import { test } from "node:test";
import { fromMarkdown } from "mdast-util-from-markdown";
import { toHast } from "mdast-util-to-hast";
import { completedMermaid, mayHoldMermaid } from "./mermaidFence.ts";

/** The diagram text of each `pre` in some Markdown, as the Section's renderer would see it. */
function diagrams(markdown) {
  const found = [];
  const visit = (node) => {
    if (node.tagName === "pre") found.push(completedMermaid(markdown, node));
    node.children?.forEach(visit);
  };
  visit(toHast(fromMarkdown(markdown)));
  return found;
}

const flowchart = "flowchart LR\nA --> B";

test("Markdown that may hold a Mermaid fence is told from other Markdown", () => {
  for (const opener of [
    "```mermaid",
    "~~~mermaid",
    "```` mermaid",
    "> ```mermaid",
    "1. ~~~ mermaid title",
  ])
    assert.ok(mayHoldMermaid(`Text.\n\n${opener}\n${flowchart}`), opener);
  for (const text of [
    "A mermaid.",
    "```js\nmermaid\n```",
    "```mermaidish\n```",
    "Write ```mermaid to draw.",
  ])
    assert.ok(!mayHoldMermaid(text), text);
});

test("a closed Mermaid fence gives its diagram text", () => {
  assert.deepEqual(diagrams("```mermaid\nflowchart LR\nA --> B\n```"), [
    flowchart,
  ]);
  assert.deepEqual(diagrams("~~~~mermaid\nflowchart LR\nA --> B\n~~~~"), [
    flowchart,
  ]);
  assert.deepEqual(
    diagrams("```mermaid\r\nflowchart LR\r\nA --> B\r\n```\r\n"),
    ["flowchart LR\r\nA --> B"],
  );
  assert.deepEqual(diagrams("```mermaid\rflowchart LR\rA --> B\r```"), [
    "flowchart LR\rA --> B",
  ]);
});

test("CommonMark's info strings and closing fences are followed", () => {
  assert.deepEqual(diagrams("``` mermaid\nflowchart LR\nA --> B\n```"), [
    flowchart,
  ]);
  assert.deepEqual(
    diagrams("```mermaid\nflowchart LR\nA --> B\n`````\n\nAfter"),
    [flowchart],
  );
  assert.deepEqual(diagrams("  ```mermaid\n  flowchart LR\n  A --> B\n  ```"), [
    flowchart,
  ]);
});

test("fences inside lists and quotes lose their container's indentation", () => {
  assert.deepEqual(
    diagrams(
      "- Item\n\n  ```mermaid\n  flowchart LR\n  A --> B\n  ```\n- Next",
    ),
    [flowchart],
  );
  assert.deepEqual(diagrams("> ```mermaid\n> flowchart LR\n> A --> B\n> ```"), [
    flowchart,
  ]);
});

test("an unclosed fence stays source", () => {
  assert.deepEqual(diagrams("```mermaid\ntimeline\n235 : An event"), [null]);
  assert.deepEqual(diagrams("```mermaid\ntimeline\n235 : An event\n\n\n"), [
    null,
  ]);
  // Four spaces make a line of text, not a closing fence.
  assert.deepEqual(diagrams("```mermaid\nflowchart LR\nA --> B\n    ```"), [
    null,
  ]);
  assert.deepEqual(diagrams("```mermaid\nflowchart LR\nA --> B\n~~~"), [null]);
  assert.deepEqual(diagrams("````mermaid\nflowchart LR\nA --> B\n```"), [null]);
  assert.deepEqual(
    diagrams("- Item\n\n  ```mermaid\n  flowchart LR\n  A --> B\n- Next"),
    [null],
  );
});

test("other code is not a diagram", () => {
  assert.deepEqual(diagrams("```js\nconst a = 1;\n```"), [null]);
  assert.deepEqual(diagrams("    flowchart LR\n    A --> B"), [null]);
});
